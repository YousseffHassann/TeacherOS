using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Infrastructure.Storage.Terabox;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>
/// The TeraBox web protocol against a scripted server: what each call sends, and how block
/// retries, jsToken renewal, region moves and expired sessions are handled. Whether TeraBox
/// itself still answers this way can only be checked with a real account.
/// </summary>
public sealed class TeraboxClientTests : IDisposable
{
    private const int Block = 4 << 20;
    private const string Cookie = "ndus=N1; browserid=B1";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"teacheros-terabox-client-{Guid.NewGuid():N}");
    private readonly List<Received> _requests = [];
    private Func<Received, HttpResponseMessage> _route = _ => NotFound();

    public TeraboxClientTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Sign_IsRc4OfTheDataUnderTheKey_InBase64() =>
        // The published RC4 test vector: key "Key", plaintext "Plaintext" -> BBF316E8D940AF0AD3.
        Assert.Equal(
            Convert.ToBase64String(Convert.FromHexString("BBF316E8D940AF0AD3")),
            TeraboxClient.Sign("Key", "Plaintext"));

    [Fact]
    public void IsConfigured_OnlyWithTheSessionCookie()
    {
        Assert.False(Client(ndus: " ").IsConfigured);
        Assert.True(Client().IsConfigured);
    }

    [Fact]
    public async Task Upload_SendsEveryBlock_ResendsOneTeraBoxGotWrong_AndCreatesTheFileFromTheirHashes()
    {
        var bytes = new byte[Block + 1000];
        Random.Shared.NextBytes(bytes);
        var local = Path.Combine(_dir, "video.mp4");
        await File.WriteAllBytesAsync(local, bytes);
        var hashes = new[] { Md5(bytes[..Block]), Md5(bytes[Block..]) };
        var wrongEchoes = 1;
        _route = r => r.Uri.AbsolutePath switch
        {
            "/rest/2.0/pcs/file" => Json(new { host = "c-jp.terabox.com" }),
            "/api/precreate" => Json(new { errno = 0, uploadid = "UP1", return_type = 1, block_list = new[] { 0, 1 } }),
            "/rest/2.0/pcs/superfile2" => LabelledUtf8(
                Json(new { md5 = Interlocked.Decrement(ref wrongEchoes) >= 0 ? "00000000" : Md5(r.File!) })),
            "/api/create" => Json(new { errno = 0, fs_id = 777, path = "/TeacherOS/lessons/video.mp4" }),
            _ => NotFound(),
        };

        var result = await Client().UploadAsync(local, "/TeacherOS/lessons", "video.mp4");

        Assert.Equal(new TeraboxUploadResult(777, "/TeacherOS/lessons/video.mp4"), result);
        var precreate = Assert.Single(_requests, r => r.Uri.AbsolutePath == "/api/precreate");
        Assert.Equal("/TeacherOS/lessons/video.mp4", precreate.Form["path"]);
        Assert.Equal("/TeacherOS/lessons", precreate.Form["target_path"]);
        Assert.Equal(bytes.Length.ToString(), precreate.Form["size"]);
        Assert.Equal(JsonSerializer.Serialize(hashes), precreate.Form["block_list"]);

        var blocks = _requests.Where(r => r.Uri.AbsolutePath == "/rest/2.0/pcs/superfile2").ToList();
        Assert.Equal(3, blocks.Count); // two blocks, one of them sent twice
        Assert.Equal(new[] { "0", "1" }, blocks.Select(b => Query(b, "partseq")!).Distinct().Order());
        Assert.All(blocks, b =>
        {
            Assert.Equal("c-jp.terabox.com", b.Uri.Host);
            Assert.Equal("UP1", Query(b, "uploadid"));
            Assert.Equal(Query(b, "partseq") == "0" ? bytes[..Block] : bytes[Block..], b.File);
        });

        var create = Assert.Single(_requests, r => r.Uri.AbsolutePath == "/api/create");
        Assert.Equal("UP1", create.Form["uploadid"]);
        Assert.Equal(JsonSerializer.Serialize(hashes), create.Form["block_list"]);
        Assert.All(_requests, r => Assert.Equal(Cookie, r.Cookie));
        Assert.All(_requests.Where(r => r.Uri.AbsolutePath.StartsWith("/api/")), r =>
        {
            Assert.Equal("T1", Query(r, "jsToken"));
            Assert.Equal("250528", Query(r, "app_id"));
        });
    }

    [Fact]
    public async Task OpenRange_FollowsASignedLink_RelaysTheRange_AndReusesTheLink()
    {
        var video = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        _route = r => (r.Uri.Host, r.Uri.AbsolutePath) switch
        {
            (_, "/api/home/info") => Json(new { errno = 0, data = new { sign1 = "Plaintext", sign3 = "Key", timestamp = 1 } }),
            (_, "/api/download") => Json(new { errno = 0, dlink = new[] { new { dlink = "https://d.terabox.com/file/abc" } } }),
            ("d.terabox.com", _) => Redirect("https://cdn.example.net/video.mp4"),
            ("cdn.example.net", _) => Partial(video, r.Range!),
            _ => NotFound(),
        };
        var client = Client();

        await using (var range = await client.OpenRangeAsync(777, "/TeacherOS/lessons/video.mp4", 10, 19))
        {
            Assert.Equal((10L, 19L, 100L), (range.Start, range.End, range.TotalLength));
            Assert.Equal(video[10..20], await ReadAllAsync(range.Content));
        }
        await using (var rest = await client.OpenRangeAsync(777, "/TeacherOS/lessons/video.mp4", 90, null))
        {
            Assert.Equal((90L, 99L, 100L), (rest.Start, rest.End, rest.TotalLength));
            Assert.Equal(video[90..], await ReadAllAsync(rest.Content));
        }

        var download = Assert.Single(_requests, r => r.Uri.AbsolutePath == "/api/download"); // link reused
        Assert.Equal("[777]", Query(download, "fidlist"));
        Assert.Equal(TeraboxClient.Sign("Key", "Plaintext"), Query(download, "sign"));
        var toLink = _requests.Where(r => r.Uri.Host == "d.terabox.com").ToList();
        var toCdn = _requests.Where(r => r.Uri.Host == "cdn.example.net").ToList();
        Assert.Equal(2, toLink.Count);
        Assert.Equal(2, toCdn.Count);
        Assert.All(toLink, r => Assert.Equal(Cookie, r.Cookie));
        Assert.All(toCdn, r => Assert.Null(r.Cookie)); // the session never leaves TeraBox's domains
    }

    [Fact]
    public async Task OpenRange_FallsBackToTheFileLink_AndCutsTheRangeItself_WhenTheServerSendsTheWholeFile()
    {
        var video = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        _route = r => (r.Uri.Host, r.Uri.AbsolutePath) switch
        {
            (_, "/api/home/info") => Json(new { errno = 0, data = new { sign1 = "a", sign3 = "b" } }),
            (_, "/api/download") => Json(new { errno = 2 }),
            (_, "/api/filemetas") => Json(new { errno = 0, info = new[] { new { dlink = "https://d.terabox.com/file/meta" } } }),
            ("d.terabox.com", _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(video) },
            _ => NotFound(),
        };

        await using var range = await Client().OpenRangeAsync(777, "/TeacherOS/lessons/video.mp4", 10, 19);

        Assert.Equal((10L, 19L, 100L), (range.Start, range.End, range.TotalLength));
        Assert.Equal(video[10..20], await ReadAllAsync(range.Content));
        var metas = Assert.Single(_requests, r => r.Uri.AbsolutePath == "/api/filemetas");
        Assert.Equal("""["/TeacherOS/lessons/video.mp4"]""", Query(metas, "target"));
    }

    [Fact]
    public async Task Delete_RenewsAnExpiredJsTokenFromTheHomePage_AndTriesAgain()
    {
        _route = r => r.Uri.AbsolutePath switch
        {
            "/api/filemanager" when Query(r, "jsToken") == "T1" => Json(new { errno = 4000023 }),
            "/api/filemanager" => Json(new { errno = 0 }),
            "/" => Redirect("/main"),
            "/main" => Html("""<script>var templateData = {"jsToken":"function%20fn%28a%29%7Bwindow.jsToken%20%3D%20a%7D%3Bfn%28%22T2%22%29"};</script>"""),
            _ => NotFound(),
        };

        await Client().DeleteAsync("/TeacherOS/lessons/video.mp4");

        var deletes = _requests.Where(r => r.Uri.AbsolutePath == "/api/filemanager").ToList();
        Assert.Equal(new[] { "T1", "T2" }, deletes.Select(r => Query(r, "jsToken")));
        Assert.Equal("delete", Query(deletes[1], "opera"));
        Assert.Equal("""["/TeacherOS/lessons/video.mp4"]""", deletes[1].Form["filelist"]);
    }

    [Fact]
    public async Task Delete_MovesToTheAccountsRegion_WhenTeraBoxNamesOne()
    {
        _route = r => r.Uri.Host switch
        {
            "www.1024terabox.com" => Json(new { errno = -6 }, ("Url-Domain-Prefix", "dm")),
            "dm.terabox.com" => Json(new { errno = 0 }),
            _ => NotFound(),
        };

        await Client().DeleteAsync("/TeacherOS/lessons/video.mp4");

        Assert.Equal(new[] { "www.1024terabox.com", "dm.terabox.com" }, _requests.Select(r => r.Uri.Host));
    }

    [Fact]
    public async Task AnExpiredSession_SaysWhichSettingToRenew()
    {
        _route = _ => Json(new { errno = -6 });

        var error = await Assert.ThrowsAsync<TeraboxException>(() => Client().DeleteAsync("/TeacherOS/lessons/video.mp4"));

        Assert.Contains("Terabox:Ndus", error.Message);
    }

    private TeraboxClient Client(string ndus = "N1") => new(
        new StubFactory(new Handler(this)),
        Options.Create(new TeraboxOptions { Ndus = ndus, BrowserId = "B1", JsToken = "T1" }),
        NullLogger<TeraboxClient>.Instance) { RetryDelay = TimeSpan.Zero };

    private static string? Query(Received request, string name) => HttpUtility.ParseQueryString(request.Uri.Query)[name];

    private static string Md5(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static HttpResponseMessage NotFound() => new(HttpStatusCode.NotFound);

    private static HttpResponseMessage Json(object body, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }

    /// <summary>The real upload server labels its answers "charset=utf8", a name .NET's
    /// ReadAsStringAsync rejects.</summary>
    private static HttpResponseMessage LabelledUtf8(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf8");
        return response;
    }

    private static HttpResponseMessage Html(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static HttpResponseMessage Partial(byte[] data, RangeHeaderValue range)
    {
        var item = range.Ranges.Single();
        var from = item.From!.Value;
        var to = Math.Min(item.To ?? data.Length - 1, data.Length - 1);
        var content = new ByteArrayContent(data[(int)from..(int)(to + 1)]);
        content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }

    private sealed record Received(
        HttpMethod Method, Uri Uri, string? Cookie, RangeHeaderValue? Range, Dictionary<string, string> Form, byte[]? File);

    /// <summary>Records each request (its form fields or uploaded block) and answers it
    /// through the test's route.</summary>
    private sealed class Handler(TeraboxClientTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = new Dictionary<string, string>();
            byte[]? file = null;
            if (request.Content is MultipartFormDataContent multipart)
                file = await multipart.Single().ReadAsByteArrayAsync(ct);
            else if (request.Content is not null)
            {
                var fields = HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(ct));
                foreach (var key in fields.AllKeys) form[key!] = fields[key]!;
            }
            var cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : null;
            var received = new Received(request.Method, request.RequestUri!, cookie, request.Headers.Range, form, file);
            lock (test._requests) test._requests.Add(received);
            var response = test._route(received);
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
