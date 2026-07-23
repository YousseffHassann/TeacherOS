using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Documents;
using Xunit;

namespace TeacherOS.UnitTests;

public class CloudConvertDocumentPdfConverterTests
{
    private const string CreateJobJson = """
    { "data": { "id": "job-1", "status": "waiting", "tasks": [
      { "name": "import-file", "operation": "import/upload",
        "result": { "form": { "url": "https://upload.example/form", "parameters": { "key": "abc", "policy": "xyz" } } } },
      { "name": "convert-file", "operation": "convert" },
      { "name": "export-file", "operation": "export/url" } ] } }
    """;

    private const string FinishedJson = """
    { "data": { "id": "job-1", "status": "finished", "tasks": [
      { "name": "import-file", "status": "finished" },
      { "name": "export-file", "operation": "export/url", "status": "finished",
        "result": { "files": [ { "filename": "input.pdf", "url": "https://download.example/out.pdf" } ] } } ] } }
    """;

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 fake");

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> route) : HttpMessageHandler
    {
        public string? CreateJobBody { get; private set; }
        public AuthenticationHeaderValue? CreateJobAuth { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.ToString().EndsWith("/v2/jobs"))
            {
                CreateJobBody = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
                CreateJobAuth = request.Headers.Authorization;
            }
            return route(request);
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static CloudConvertDocumentPdfConverter Build(RoutingHandler handler, string? apiKey = "cc-key") =>
        new(new StubFactory(new HttpClient(handler)),
            Options.Create(new DocumentConversionOptions { CloudConvertApiKey = apiKey }),
            NullLogger<CloudConvertDocumentPdfConverter>.Instance);

    [Fact]
    public async Task Convert_HappyPath_UploadsWaitsDownloads_AndReturnsPdf()
    {
        var handler = new RoutingHandler(req =>
        {
            var uri = req.RequestUri!.ToString();
            if (uri.EndsWith("/v2/jobs") && req.Method == HttpMethod.Post) return Json(CreateJobJson);
            if (uri == "https://upload.example/form") return new HttpResponseMessage(HttpStatusCode.Created);
            if (uri.StartsWith("https://sync.api.cloudconvert.com")) return Json(FinishedJson);
            if (uri == "https://download.example/out.pdf")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Pdf) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var converter = Build(handler);
        using var source = new MemoryStream(Encoding.ASCII.GetBytes("pptx-bytes"));
        await using var result = await converter.ConvertToPdfAsync(source, ".pptx");

        Assert.NotNull(result);
        Assert.Equal(Pdf, ((MemoryStream)result!).ToArray());
        Assert.Equal("Bearer", handler.CreateJobAuth!.Scheme);
        Assert.Equal("cc-key", handler.CreateJobAuth.Parameter);
        Assert.Contains("\"output_format\":\"pdf\"", handler.CreateJobBody);
        Assert.Contains("\"input_format\":\"pptx\"", handler.CreateJobBody);
        Assert.Contains("import/upload", handler.CreateJobBody);
    }

    [Fact]
    public async Task Convert_ReturnsNull_WhenJobCreationRejected()
    {
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var converter = Build(handler);

        using var source = new MemoryStream(Encoding.ASCII.GetBytes("docx"));
        Assert.Null(await converter.ConvertToPdfAsync(source, ".docx"));
    }

    [Fact]
    public async Task Convert_ReturnsNull_WhenJobErrors()
    {
        const string erroredJson = """{ "data": { "id": "job-1", "status": "error", "tasks": [] } }""";
        var handler = new RoutingHandler(req =>
        {
            var uri = req.RequestUri!.ToString();
            if (uri.EndsWith("/v2/jobs")) return Json(CreateJobJson);
            if (uri == "https://upload.example/form") return new HttpResponseMessage(HttpStatusCode.Created);
            return Json(erroredJson); // sync wait reports error
        });
        var converter = Build(handler);

        using var source = new MemoryStream(Encoding.ASCII.GetBytes("pptx"));
        Assert.Null(await converter.ConvertToPdfAsync(source, ".pptx"));
    }

    [Theory]
    [InlineData(".pptx", "cc-key", true)]
    [InlineData(".pptx", null, false)]     // no api key
    [InlineData(".png", "cc-key", false)]  // not convertible
    public void CanConvert_RespectsConfig(string ext, string? apiKey, bool expected)
    {
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        Assert.Equal(expected, Build(handler, apiKey).CanConvert(ext));
    }
}
