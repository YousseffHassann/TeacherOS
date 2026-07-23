using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Documents;

/// <summary>
/// Converts Word/PowerPoint to PDF through CloudConvert's hosted API
/// (https://cloudconvert.com). Needs no server of our own — just an outbound HTTPS call —
/// so it works from shared hosting that can't run LibreOffice. CloudConvert renders with a
/// full font set, so Arabic is shaped correctly.
///
/// The flow is: create a job (import→convert→export), upload the file to the URL the job
/// hands back, wait for it to finish, then download the resulting PDF. Same best-effort
/// contract as the other converters: any failure returns null and the upload still succeeds.
/// </summary>
public sealed class CloudConvertDocumentPdfConverter(
    IHttpClientFactory httpClientFactory,
    IOptions<DocumentConversionOptions> options,
    ILogger<CloudConvertDocumentPdfConverter> logger) : IDocumentPdfConverter
{
    private const string ApiBase = "https://api.cloudconvert.com/v2";
    private const string SyncBase = "https://sync.api.cloudconvert.com/v2";

    private static readonly HashSet<string> Convertible =
        new(StringComparer.OrdinalIgnoreCase) { ".doc", ".docx", ".ppt", ".pptx" };

    private DocumentConversionOptions Options => options.Value;

    public bool CanConvert(string extension) =>
        Options.Enabled
        && !string.IsNullOrWhiteSpace(Options.CloudConvertApiKey)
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
            var http = httpClientFactory.CreateClient(nameof(CloudConvertDocumentPdfConverter));
            http.Timeout = TimeSpan.FromSeconds(Math.Max(15, Options.TimeoutSeconds));
            var auth = new AuthenticationHeaderValue("Bearer", Options.CloudConvertApiKey);

            // 1. Create the job. CloudConvert auto-detects the input format from the upload,
            //    converts to pdf, and exposes a download URL.
            var jobPayload = new
            {
                tasks = new Dictionary<string, object>
                {
                    ["import-file"] = new { operation = "import/upload" },
                    ["convert-file"] = new { operation = "convert", input = "import-file", input_format = extension.TrimStart('.').ToLowerInvariant(), output_format = "pdf" },
                    ["export-file"] = new { operation = "export/url", input = "convert-file", inline = false },
                },
            };
            using var createReq = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/jobs") { Content = JsonContent.Create(jobPayload) };
            createReq.Headers.Authorization = auth;
            using var createResp = await http.SendAsync(createReq, ct);
            if (!createResp.IsSuccessStatusCode)
            {
                logger.LogWarning("CloudConvert job creation failed ({Status}).", (int)createResp.StatusCode);
                return null;
            }
            using var createDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync(ct));
            var jobId = createDoc.RootElement.GetProperty("data").GetProperty("id").GetString();
            var importTask = FindTask(createDoc.RootElement, "import-file");
            if (jobId is null || importTask is null)
                return null;

            // 2. Upload the file to the form the import task provides (S3-style: fields first, file last).
            var form = importTask.Value.GetProperty("result").GetProperty("form");
            var uploadUrl = form.GetProperty("url").GetString();
            using var upload = new MultipartFormDataContent();
            foreach (var param in form.GetProperty("parameters").EnumerateObject())
                upload.Add(new StringContent(param.Value.GetString() ?? ""), param.Name);
            upload.Add(new StreamContent(source), "file", $"input{extension.ToLowerInvariant()}");
            using var uploadResp = await http.PostAsync(uploadUrl, upload, ct);
            if (!uploadResp.IsSuccessStatusCode)
            {
                logger.LogWarning("CloudConvert upload failed ({Status}).", (int)uploadResp.StatusCode);
                return null;
            }

            // 3. Wait for completion. The sync endpoint blocks server-side until the job settles;
            //    a couple of calls cover a conversion that outruns a single wait window.
            string? fileUrl = null;
            for (var attempt = 0; attempt < 3 && fileUrl is null; attempt++)
            {
                using var waitReq = new HttpRequestMessage(HttpMethod.Get, $"{SyncBase}/jobs/{jobId}");
                waitReq.Headers.Authorization = auth;
                using var waitResp = await http.SendAsync(waitReq, ct);
                if (!waitResp.IsSuccessStatusCode)
                {
                    logger.LogWarning("CloudConvert job wait failed ({Status}).", (int)waitResp.StatusCode);
                    return null;
                }
                using var waitDoc = JsonDocument.Parse(await waitResp.Content.ReadAsStringAsync(ct));
                var status = waitDoc.RootElement.GetProperty("data").GetProperty("status").GetString();
                if (status == "error")
                {
                    logger.LogWarning("CloudConvert job errored.");
                    return null;
                }
                var exportTask = FindTask(waitDoc.RootElement, "export-file");
                if (exportTask?.GetProperty("status").GetString() == "finished"
                    && exportTask.Value.GetProperty("result").GetProperty("files")[0].TryGetProperty("url", out var url))
                    fileUrl = url.GetString();
            }
            if (fileUrl is null)
            {
                logger.LogWarning("CloudConvert did not produce a PDF in time.");
                return null;
            }

            // 4. Download the finished PDF (signed URL — no auth header).
            using var fileResp = await http.GetAsync(fileUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!fileResp.IsSuccessStatusCode)
                return null;
            var result = new MemoryStream();
            await fileResp.Content.CopyToAsync(result, ct);
            result.Position = 0;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Office→PDF conversion via CloudConvert failed for a '{Ext}' file.", extension);
            return null;
        }
    }

    /// <summary>Finds a job task by its name in a CloudConvert job response.</summary>
    private static JsonElement? FindTask(JsonElement root, string name)
    {
        foreach (var task in root.GetProperty("data").GetProperty("tasks").EnumerateArray())
            if (task.TryGetProperty("name", out var n) && n.GetString() == name)
                return task;
        return null;
    }
}
