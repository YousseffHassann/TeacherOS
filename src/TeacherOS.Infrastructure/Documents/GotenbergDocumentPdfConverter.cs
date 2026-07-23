using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Converts Word/PowerPoint to PDF by POSTing to an external Gotenberg service
/// (https://gotenberg.dev) instead of running LibreOffice locally. This is how a host that
/// can't run LibreOffice — e.g. shared IIS hosting — still gets Office→PDF: a small,
/// stateless Gotenberg container runs elsewhere (a free host works, since it holds no data)
/// and the app calls it over HTTP. Gotenberg wraps LibreOffice and shapes Arabic correctly.
///
/// Same resilience contract as the local converter: any failure returns null so the upload
/// still succeeds with only the original stored and the viewer falls back.
/// </summary>
public sealed class GotenbergDocumentPdfConverter(
    IHttpClientFactory httpClientFactory,
    IOptions<DocumentConversionOptions> options,
    ILogger<GotenbergDocumentPdfConverter> logger) : IDocumentPdfConverter
{
    private static readonly HashSet<string> Convertible =
        new(StringComparer.OrdinalIgnoreCase) { ".doc", ".docx", ".ppt", ".pptx" };

    private DocumentConversionOptions Options => options.Value;

    public bool CanConvert(string extension) =>
        Options.Enabled
        && !string.IsNullOrWhiteSpace(Options.ServiceUrl)
        && !string.IsNullOrEmpty(extension)
        && Convertible.Contains(extension);

    public async Task<Stream?> ConvertToPdfAsync(Stream source, string extension, CancellationToken ct = default)
    {
        if (!CanConvert(extension))
            return null;

        if (source.CanSeek && Options.MaxSourceBytes > 0 && source.Length > Options.MaxSourceBytes)
        {
            logger.LogInformation("Skipping Office→PDF conversion: source {Size}B exceeds cap {Cap}B.", source.Length, Options.MaxSourceBytes);
            return null;
        }

        try
        {
            var endpoint = $"{Options.ServiceUrl!.TrimEnd('/')}/forms/libreoffice/convert";
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);

            using var form = new MultipartFormDataContent();
            var fileContent = new StreamContent(source);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            // Gotenberg picks the input format from the filename extension.
            form.Add(fileContent, "files", $"input{extension.ToLowerInvariant()}");
            request.Content = form;

            if (!string.IsNullOrEmpty(Options.ServiceUsername))
            {
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Options.ServiceUsername}:{Options.ServicePassword}"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            }

            var client = httpClientFactory.CreateClient(nameof(GotenbergDocumentPdfConverter));
            client.Timeout = TimeSpan.FromSeconds(Math.Max(5, Options.TimeoutSeconds));

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Gotenberg conversion failed ({Status}) at {Endpoint}.", (int)response.StatusCode, endpoint);
                return null;
            }

            // Buffer to a seekable stream the caller can persist.
            var result = new MemoryStream();
            await response.Content.CopyToAsync(result, ct);
            result.Position = 0;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Office→PDF conversion via Gotenberg failed for a '{Ext}' file.", extension);
            return null;
        }
    }
}
