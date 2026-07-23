using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Documents;
using Xunit;

namespace TeacherOS.UnitTests;

public class GotenbergDocumentPdfConverterTests
{
    private sealed class CapturingHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return response;
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static GotenbergDocumentPdfConverter Build(CapturingHandler handler, DocumentConversionOptions options) =>
        new(new StubFactory(new HttpClient(handler)), Options.Create(options),
            NullLogger<GotenbergDocumentPdfConverter>.Instance);

    [Fact]
    public async Task Convert_PostsMultipartToLibreOfficeRoute_AndReturnsPdf()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 fake");
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) });
        var converter = Build(handler, new DocumentConversionOptions
        {
            ServiceUrl = "https://goten.example.com/",
            ServiceUsername = "user",
            ServicePassword = "pass",
        });

        using var source = new MemoryStream(Encoding.ASCII.GetBytes("pptx-content"));
        await using var result = await converter.ConvertToPdfAsync(source, ".pptx");

        Assert.NotNull(result);
        Assert.Equal(pdf, ((MemoryStream)result!).ToArray());
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        // Trailing slash on ServiceUrl must not double up in the path.
        Assert.Equal("https://goten.example.com/forms/libreoffice/convert", handler.Request.RequestUri!.ToString());
        Assert.Equal("Basic", handler.Request.Headers.Authorization!.Scheme);
        Assert.Contains("name=files", handler.Body);
        Assert.Contains("input.pptx", handler.Body);
    }

    [Fact]
    public async Task Convert_ReturnsNull_OnServiceError()
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var converter = Build(handler, new DocumentConversionOptions { ServiceUrl = "https://goten.example.com" });

        using var source = new MemoryStream(Encoding.ASCII.GetBytes("docx"));
        var result = await converter.ConvertToPdfAsync(source, ".docx");

        Assert.Null(result);
    }

    [Fact]
    public async Task Convert_ReturnsNull_WhenOverSizeCap()
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });
        var converter = Build(handler, new DocumentConversionOptions { ServiceUrl = "https://goten.example.com", MaxSourceBytes = 4 });

        using var source = new MemoryStream(new byte[16]); // exceeds the 4-byte cap
        var result = await converter.ConvertToPdfAsync(source, ".pptx");

        Assert.Null(result);
        Assert.Null(handler.Request); // no request should have been sent
    }

    [Theory]
    [InlineData(".pptx", "https://x", true, true)]
    [InlineData(".pptx", null, true, false)]   // no service url -> not usable
    [InlineData(".pptx", "https://x", false, false)] // disabled
    [InlineData(".png", "https://x", true, false)]   // not a convertible type
    public void CanConvert_RespectsConfig(string ext, string? url, bool enabled, bool expected)
    {
        var converter = Build(
            new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)),
            new DocumentConversionOptions { ServiceUrl = url, Enabled = enabled });

        Assert.Equal(expected, converter.CanConvert(ext));
    }
}
