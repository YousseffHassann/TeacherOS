using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Documents;

public sealed class DocumentConversionOptions
{
    public const string SectionName = "DocumentConversion";

    /// <summary>Turn Office→PDF conversion off entirely (e.g. environments without LibreOffice).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Base URL of an external Gotenberg conversion service (e.g. https://my-gotenberg.onrender.com).
    /// When set, conversion is done over HTTP instead of spawning local LibreOffice — the way to
    /// support Office→PDF from a host that can't run LibreOffice (e.g. shared IIS hosting).
    /// </summary>
    public string? ServiceUrl { get; set; }

    /// <summary>Optional HTTP Basic auth for the conversion service (leave blank if unprotected).</summary>
    public string? ServiceUsername { get; set; }
    public string? ServicePassword { get; set; }

    /// <summary>
    /// API key for CloudConvert (https://cloudconvert.com). When set, conversion goes through
    /// CloudConvert's hosted API — no server to run at all, so it works from shared hosting with
    /// only an outbound call. Takes precedence over <see cref="ServiceUrl"/> when both are set.
    /// </summary>
    public string? CloudConvertApiKey { get; set; }

    /// <summary>Path to the LibreOffice binary. Left as "soffice" it is resolved on PATH.</summary>
    public string SofficePath { get; set; } = "soffice";

    /// <summary>Hard cap on a single conversion; a slow/hung run is killed and treated as a failure.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Max LibreOffice conversions allowed to run at once. Each is a cold-start, memory-heavy
    /// process, so this bounds host CPU/RAM regardless of how many uploads arrive together.
    /// </summary>
    public int MaxConcurrentConversions { get; set; } = 2;

    /// <summary>
    /// How long an upload will wait for a conversion slot before giving up and storing the
    /// original only (viewer falls back). Caps queued request threads under a burst.
    /// </summary>
    public int QueueTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Documents larger than this are stored without a PDF preview — conversion of huge files
    /// is slow and memory-heavy. 0 disables the cap. Default 40 MB.
    /// </summary>
    public long MaxSourceBytes { get; set; } = 40L * 1024 * 1024;
}

/// <summary>
/// Converts Word/PowerPoint files to PDF by shelling out to headless LibreOffice
/// (<c>soffice --convert-to pdf</c>). LibreOffice shapes Arabic/RTL text correctly, so the
/// resulting PDF renders faithfully in the same pdf.js viewer used for native PDFs.
///
/// Requires LibreOffice on the host (there is no bundled binary). Every failure mode —
/// binary missing, bad file, timeout — is swallowed and returns null so an upload still
/// succeeds with only the original stored; the viewer then falls back gracefully.
///
/// SECURITY: this parses attacker-influenced Office files with LibreOffice, whose import
/// filters resolve external references (linked images/OLE), giving an SSRF/outbound-fetch
/// primitive, and are a recurring source of memory-safety CVEs. Uploads are staff-only, but
/// the host is multi-tenant, so the conversion process MUST be deployed with no network
/// egress and least privilege (network namespace / firewalled container / sandbox). This is
/// a deployment control — there is no portable CLI flag that fully closes it.
/// </summary>
public sealed class LibreOfficeDocumentPdfConverter(
    IOptions<DocumentConversionOptions> options,
    ILogger<LibreOfficeDocumentPdfConverter> logger) : IDocumentPdfConverter
{
    private static readonly HashSet<string> Convertible =
        new(StringComparer.OrdinalIgnoreCase) { ".doc", ".docx", ".ppt", ".pptx" };

    // Bounds how many soffice processes run at once (singleton, so process-global). Sized from
    // options at construction; concurrent uploads beyond the cap queue up to QueueTimeoutSeconds.
    private readonly SemaphoreSlim _gate = new(Math.Max(1, options.Value.MaxConcurrentConversions));

    private DocumentConversionOptions Options => options.Value;

    public bool CanConvert(string extension) =>
        Options.Enabled && !string.IsNullOrEmpty(extension) && Convertible.Contains(extension);

    public async Task<Stream?> ConvertToPdfAsync(Stream source, string extension, CancellationToken ct = default)
    {
        if (!CanConvert(extension))
            return null;

        // Skip conversion of oversized documents rather than tie up a soffice process (and a
        // request thread) for a long slow run; the viewer falls back to the original.
        if (source.CanSeek && Options.MaxSourceBytes > 0 && source.Length > Options.MaxSourceBytes)
        {
            logger.LogInformation("Skipping Office→PDF conversion: source {Size}B exceeds cap {Cap}B.", source.Length, Options.MaxSourceBytes);
            return null;
        }

        // Bound concurrent LibreOffice processes. If the converter is saturated for longer than
        // the queue timeout, fall back to storing the original rather than pile up request
        // threads and spawn unbounded memory-heavy processes under a burst of uploads.
        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(Math.Max(1, Options.QueueTimeoutSeconds)), ct))
        {
            logger.LogWarning("Office→PDF conversion skipped: converter busy (max {Max} concurrent).", Options.MaxConcurrentConversions);
            return null;
        }
        try
        {
            return await RunConversionAsync(source, extension, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Stream?> RunConversionAsync(Stream source, string extension, CancellationToken ct)
    {
        // Each conversion gets an isolated work dir AND a private LibreOffice user profile.
        // Without a per-run profile, concurrent soffice invocations attach to the first
        // running instance and the --convert-to silently no-ops — the classic headless bug.
        var workDir = Path.Combine(Path.GetTempPath(), $"teacheros-doc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        try
        {
            var inputPath = Path.Combine(workDir, $"input{extension.ToLowerInvariant()}");
            await using (var input = File.Create(inputPath))
                await source.CopyToAsync(input, ct);

            var profileUri = new Uri(Path.Combine(workDir, "profile")).AbsoluteUri;
            var psi = new ProcessStartInfo
            {
                FileName = Options.SofficePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--norestore");
            psi.ArgumentList.Add("--nolockcheck");
            psi.ArgumentList.Add($"-env:UserInstallation={profileUri}");
            psi.ArgumentList.Add("--convert-to");
            psi.ArgumentList.Add("pdf");
            psi.ArgumentList.Add("--outdir");
            psi.ArgumentList.Add(workDir);
            psi.ArgumentList.Add(inputPath);

            using var process = new Process { StartInfo = psi };
            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "LibreOffice could not be started (path '{Path}'); skipping PDF conversion.", Options.SofficePath);
                return null;
            }

            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, Options.TimeoutSeconds)));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                TryKill(process);
                logger.LogWarning("LibreOffice conversion timed out after {Seconds}s.", Options.TimeoutSeconds);
                return null;
            }

            if (process.ExitCode != 0)
            {
                logger.LogWarning("LibreOffice exited {Code}: {Error}", process.ExitCode, await stderrTask);
                return null;
            }
            await stdoutTask;

            var producedPdf = Path.Combine(workDir, "input.pdf");
            if (!File.Exists(producedPdf))
            {
                logger.LogWarning("LibreOffice reported success but produced no PDF: {Error}", await stderrTask);
                return null;
            }

            // Copy into memory so the temp dir can be cleaned up immediately; the caller
            // streams this into permanent storage.
            var result = new MemoryStream();
            await using (var pdf = File.OpenRead(producedPdf))
                await pdf.CopyToAsync(result, ct);
            result.Position = 0;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Office→PDF conversion failed for a '{Ext}' file.", extension);
            return null;
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { /* best effort */ }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch { /* temp dir; OS reclaims it */ }
    }
}
