using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Win32.SafeHandles;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage.Terabox;

/// <summary>
/// Talks to TeraBox's web API as the signed-in account whose <c>ndus</c> cookie is configured.
/// The API is unofficial: the endpoints and parameters follow what TeraBox's own web page
/// sends, as also used by open-source drivers such as OpenList's. When TeraBox changes it,
/// this class is the only place to fix, and its errors name the setting to look at.
///
/// Upload: hash the file in 4 MB blocks, <c>/api/precreate</c>, send each block to the
/// upload server's <c>superfile2</c>, then <c>/api/create</c>. Playback: a download link
/// from <c>/api/download</c> (signed with the keys of <c>/api/home/info</c>), or from
/// <c>/api/filemetas</c> as a fallback, followed to the download server with the player's
/// <c>Range</c>. Delete: <c>/api/filemanager</c>.
/// </summary>
public sealed partial class TeraboxClient : ITeraboxClient
{
    public const string HttpClientName = "terabox";

    /// <summary>TeraBox's Windows app. The API and the download servers accept it.</summary>
    private const string UserAgent = "terabox;1.37.0.7;PC;PC-Windows;10.0.22631;WindowsTeraBox";
    private const string DefaultBaseUrl = "https://www.1024terabox.com";
    private const long BaseBlockSize = 4L << 20;      // 4 MB
    private const long BaseBlockSizeLimit = 4L << 30; // above 4 GB the blocks double
    private const int ParallelBlocks = 3;
    private const int BlockAttempts = 5;
    private const int MaxRedirects = 5;
    /// <summary>A download link serves every range request of a viewing session; TeraBox's
    /// links last hours, so 20 minutes stays well inside that.</summary>
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(20);

    private readonly IHttpClientFactory _http;
    private readonly ILogger<TeraboxClient> _logger;
    private readonly string _cookie;
    private readonly string _appId;
    private readonly Uri? _configuredBaseUrl;
    private readonly string[] _cookieDomains;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly ConcurrentDictionary<long, (Uri Link, DateTime ExpiresUtc)> _links = new();
    private volatile string _baseUrl;
    private volatile string _jsToken;
    /// <summary>TeraBox's region for this account; names the upload locator's host.</summary>
    private volatile string _region = "jp";

    public TeraboxClient(IHttpClientFactory http, IOptions<TeraboxOptions> options, ILogger<TeraboxClient> logger)
    {
        _http = http;
        _logger = logger;
        var o = options.Value;
        _cookie = BuildCookie(o.Ndus, o.BrowserId);
        _appId = string.IsNullOrWhiteSpace(o.AppId) ? "250528" : o.AppId.Trim();
        _jsToken = (o.JsToken ?? "").Trim();
        var baseUrl = string.IsNullOrWhiteSpace(o.BaseUrl) ? DefaultBaseUrl : o.BaseUrl.Trim().TrimEnd('/');
        _configuredBaseUrl = Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsed) ? parsed : null;
        _baseUrl = baseUrl;
        _cookieDomains = ["terabox.com", "1024terabox.com", RegistrableDomain(_configuredBaseUrl?.Host)];
    }

    /// <summary>Pause before a block is sent again (times the attempt number).</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    public bool IsConfigured => _cookie.Length > 0;

    private HttpClient Http => _http.CreateClient(HttpClientName);

    // ---- upload -------------------------------------------------------------------------

    public async Task<TeraboxUploadResult> UploadAsync(
        string localPath, string remoteDirectory, string remoteName, CancellationToken ct = default)
    {
        EnsureUsable();
        var directory = remoteDirectory.TrimEnd('/');
        var path = $"{directory}/{remoteName}";

        using var file = File.OpenHandle(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
        var size = RandomAccess.GetLength(file);
        if (size == 0) throw new InvalidOperationException("TeraBox cannot store an empty file.");
        var blockSize = BlockSizeFor(size);
        var hashes = await HashBlocksAsync(file, size, blockSize, ct);
        var blockList = JsonSerializer.Serialize(hashes);
        var sizeText = size.ToString(CultureInfo.InvariantCulture);
        var modified = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        var precreate = await CallAsync(HttpMethod.Post, "/api/precreate", "prepare the upload", null, new()
        {
            ["path"] = path,
            ["size"] = sizeText,
            ["autoinit"] = "1",
            ["target_path"] = directory,
            ["block_list"] = blockList,
            ["local_mtime"] = modified,
            ["file_limit_switch_v34"] = "true",
        }, ct);
        // 2: TeraBox already holds these bytes and made the file without an upload.
        if (Int(precreate, "return_type") == 2)
            return await FindAsync(Str(precreate, "path") ?? path, ct);
        var uploadId = Str(precreate, "uploadid")
            ?? throw new TeraboxException("TeraBox started no upload (no upload id in its answer).");

        var host = await LocateUploadHostAsync(ct);
        await Parallel.ForEachAsync(
            Enumerable.Range(0, hashes.Length),
            new ParallelOptions { MaxDegreeOfParallelism = ParallelBlocks, CancellationToken = ct },
            (index, token) => UploadBlockAsync(file, size, blockSize, index, hashes[index], host, path, uploadId, remoteName, token));

        var created = await CallAsync(HttpMethod.Post, "/api/create", "finish the upload",
            new() { ["isdir"] = "0", ["rtype"] = "1" },
            new()
            {
                ["path"] = path,
                ["size"] = sizeText,
                ["uploadid"] = uploadId,
                ["target_path"] = directory,
                ["block_list"] = blockList,
                ["local_mtime"] = modified,
            }, ct);
        var storedPath = Str(created, "path") ?? path;
        return Long(created, "fs_id") is > 0 and var fsId
            ? new TeraboxUploadResult(fsId, storedPath)
            : await FindAsync(storedPath, ct);
    }

    private async ValueTask UploadBlockAsync(
        SafeFileHandle file, long size, long blockSize, int index, string hash,
        string host, string path, string uploadId, string fileName, CancellationToken ct)
    {
        var length = BlockLength(size, blockSize, index);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            await ReadExactlyAtAsync(file, buffer.AsMemory(0, length), index * blockSize, ct);
            var url = ApiUrl($"https://{host}/rest/2.0/pcs/superfile2", _jsToken, new()
            {
                ["method"] = "upload",
                ["path"] = path,
                ["uploadid"] = uploadId,
                ["partseq"] = index.ToString(CultureInfo.InvariantCulture),
            });
            for (var attempt = 1; ; attempt++)
            {
                string? echoed = null;
                Exception? failure = null;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, url);
                    AddSessionHeaders(request);
                    var part = new ByteArrayContent(buffer, 0, length);
                    part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    request.Content = new MultipartFormDataContent { { part, "file", fileName } };
                    using var response = await Http.SendAsync(request, ct);
                    var text = await ReadTextAsync(response, ct);
                    // TeraBox answers a stored block with its MD5; anything else means resend it.
                    echoed = TryParse(text) is { } json ? Str(json, "md5") : null;
                    if (string.Equals(echoed, hash, StringComparison.OrdinalIgnoreCase)) return;
                }
                catch (HttpRequestException ex) { failure = ex; }
                catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { failure = ex; } // timed out

                if (attempt == BlockAttempts)
                    throw new TeraboxException(
                        $"TeraBox did not take block {index} of the upload after {BlockAttempts} attempts.", failure);
                _logger.LogWarning(failure,
                    "TeraBox block {Index} (attempt {Attempt}) came back as {Echoed} instead of {Hash}; sending it again.",
                    index, attempt, echoed ?? "an error", hash);
                await Task.Delay(RetryDelay * attempt, ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<string> LocateUploadHostAsync(CancellationToken ct)
    {
        var url = new Uri($"https://{_region}-data.terabox.com/rest/2.0/pcs/file?method=locateupload");
        using var response = await GetAsync(url, null, ct);
        var json = Parse(await ReadTextAsync(response, ct), "find its upload server");
        return Str(json, "host") is { Length: > 0 } host && HostPattern().IsMatch(host)
            ? host
            : throw new TeraboxException("TeraBox did not name an upload server.");
    }

    /// <summary>The fs_id and path of a file TeraBox already holds.</summary>
    private async Task<TeraboxUploadResult> FindAsync(string path, CancellationToken ct)
    {
        var json = await CallAsync(HttpMethod.Get, "/api/filemetas", "look up the uploaded file",
            new() { ["target"] = JsonSerializer.Serialize(new[] { path }) }, null, ct);
        return First(json, "info") is { } info && Long(info, "fs_id") is > 0 and var fsId
            ? new TeraboxUploadResult(fsId, Str(info, "path") ?? path)
            : throw new TeraboxException($"TeraBox has no file at {path} after the upload.");
    }

    // ---- playback -----------------------------------------------------------------------

    public async Task<ObjectRange> OpenRangeAsync(
        long fsId, string remotePath, long? start, long? end, CancellationToken ct = default)
    {
        EnsureUsable();
        for (var attempt = 0; ; attempt++)
        {
            var link = await GetDownloadLinkAsync(fsId, remotePath, refresh: attempt > 0, ct);
            var response = await GetAsync(link, request =>
            {
                if (start is not null) request.Headers.Range = new RangeHeaderValue(start, end);
            }, ct);

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent)
                return await ToRangeAsync(response, start, end, ct);
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                var from = start ?? 0;
                var total = response.Content.Headers.ContentRange?.Length ?? from;
                response.Dispose();
                return new ObjectRange(Stream.Null, from, from - 1, total); // start past the end
            }

            // The cached link may have expired: drop it and try once with a fresh one.
            var status = response.StatusCode;
            response.Dispose();
            _links.TryRemove(fsId, out _);
            if (attempt > 0)
                throw new HttpRequestException(
                    $"TeraBox's download server answered {(int)status} for {remotePath}.", null, status);
        }
    }

    private async Task<Uri> GetDownloadLinkAsync(long fsId, string remotePath, bool refresh, CancellationToken ct)
    {
        if (!refresh && _links.TryGetValue(fsId, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
            return cached.Link;

        Uri link;
        try
        {
            link = await SignedDownloadLinkAsync(fsId, ct);
        }
        catch (Exception ex) when (ex is TeraboxException or HttpRequestException)
        {
            _logger.LogWarning(ex, "TeraBox gave no signed download link for {FsId}; asking for its file link instead.", fsId);
            link = await FileLinkAsync(remotePath, ct);
        }
        _links[fsId] = (link, DateTime.UtcNow + LinkLifetime);
        return link;
    }

    /// <summary>The link the web page uses: <c>/api/download</c>, signed with the account's
    /// <c>/api/home/info</c> keys.</summary>
    private async Task<Uri> SignedDownloadLinkAsync(long fsId, CancellationToken ct)
    {
        var home = await CallAsync(HttpMethod.Get, "/api/home/info", "read its download keys", null, null, ct);
        var data = home.TryGetProperty("data", out var d) ? d : default;
        var download = await CallAsync(HttpMethod.Get, "/api/download", "make a download link", new()
        {
            ["type"] = "dlink",
            ["fidlist"] = $"[{fsId.ToString(CultureInfo.InvariantCulture)}]",
            ["sign"] = Sign(Str(data, "sign3") ?? "", Str(data, "sign1") ?? ""),
            ["vip"] = "2",
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        }, null, ct);
        return AbsoluteLink(First(download, "dlink") is { } entry ? Str(entry, "dlink") : null);
    }

    /// <summary>The link TeraBox gives media players, looked up by path.</summary>
    private async Task<Uri> FileLinkAsync(string remotePath, CancellationToken ct)
    {
        var metas = await CallAsync(HttpMethod.Get, "/api/filemetas", "make a download link", new()
        {
            ["target"] = JsonSerializer.Serialize(new[] { remotePath }),
            ["dlink"] = "1",
            ["origin"] = "dlna",
        }, null, ct);
        return AbsoluteLink(First(metas, "info") is { } info ? Str(info, "dlink") : null);
    }

    private static Uri AbsoluteLink(string? link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? uri
            : throw new TeraboxException("TeraBox returned no download link.");

    private static async Task<ObjectRange> ToRangeAsync(
        HttpResponseMessage response, long? start, long? end, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadAsStreamAsync(ct);
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                return response.Content.Headers.ContentRange is { From: { } from, To: { } to } range
                    ? new ObjectRange(new ResponseStream(response, body, to - from + 1), from, to, range.Length ?? to + 1)
                    : throw new HttpRequestException("TeraBox's download server sent a partial answer without its range.");
            }

            // The whole file came back (the server ignored Range): cut the range out here.
            var total = response.Content.Headers.ContentLength
                ?? throw new HttpRequestException("TeraBox's download server sent no length.");
            var first = start ?? 0;
            var last = Math.Min(end ?? total - 1, total - 1);
            if (first > last)
            {
                response.Dispose();
                return new ObjectRange(Stream.Null, first, first - 1, total);
            }
            await SkipAsync(body, first, ct);
            return new ObjectRange(new ResponseStream(response, body, last - first + 1), first, last, total);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    // ---- delete -------------------------------------------------------------------------

    public async Task DeleteAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureUsable();
        var json = await SendApiAsync(HttpMethod.Post, "/api/filemanager", "delete a file",
            new() { ["opera"] = "delete", ["onnest"] = "fail" },
            new() { ["async"] = "0", ["filelist"] = JsonSerializer.Serialize(new[] { remotePath }), ["ondup"] = "newcopy" },
            ct);
        var errno = Int(json, "errno");
        if (errno == 0) return;
        // -9: no such file. Deleting something already gone is not a failure.
        if (errno == -9 || (json.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Array
                            && info.GetArrayLength() > 0 && info.EnumerateArray().All(i => Int(i, "errno") == -9)))
        {
            _logger.LogInformation("TeraBox had no file at {Path} to delete.", remotePath);
            return;
        }
        throw new TeraboxException($"TeraBox could not delete {remotePath} (errno {errno}).");
    }

    // ---- the API call -------------------------------------------------------------------

    /// <summary>An API call whose errno must be 0.</summary>
    private async Task<JsonElement> CallAsync(
        HttpMethod method, string path, string operation,
        Dictionary<string, string>? query, Dictionary<string, string>? form, CancellationToken ct)
    {
        var json = await SendApiAsync(method, path, operation, query, form, ct);
        var errno = Int(json, "errno");
        return errno == 0 ? json : throw new TeraboxException($"TeraBox could not {operation} (errno {errno}).");
    }

    /// <summary>
    /// An API call with the session: renews the jsToken when TeraBox asks for it
    /// (errno 4000023 / 450016) and moves to the account's region when told to (errno -6
    /// with a <c>Url-Domain-Prefix</c> header), each once. Other errnos are the caller's.
    /// </summary>
    private async Task<JsonElement> SendApiAsync(
        HttpMethod method, string path, string operation,
        Dictionary<string, string>? query, Dictionary<string, string>? form, CancellationToken ct)
    {
        if (_jsToken.Length == 0) await RenewJsTokenAsync("", ct);
        var renewedToken = false;
        var movedRegion = false;
        while (true)
        {
            var token = _jsToken;
            var baseUrl = _baseUrl;
            using var request = new HttpRequestMessage(method, ApiUrl(baseUrl + path, token, query));
            AddSessionHeaders(request);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
            if (form is not null) request.Content = new FormUrlEncodedContent(form);

            using var response = await Http.SendAsync(request, ct);
            var text = await ReadTextAsync(response, ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"TeraBox could not {operation}: HTTP {(int)response.StatusCode}.", null, response.StatusCode);
            var json = Parse(text, operation);

            switch (Int(json, "errno"))
            {
                case 4000023 or 450016 when !renewedToken:
                    renewedToken = true;
                    await RenewJsTokenAsync(token, ct);
                    continue;
                case -6 when !movedRegion && RegionOf(response) is { } region && MoveToRegion(region, baseUrl):
                    movedRegion = true;
                    continue;
                case -6:
                    throw new TeraboxException(
                        $"TeraBox rejected the session (errno -6) when asked to {operation}. The ndus cookie has " +
                        "probably expired: sign in to TeraBox in a browser and set Terabox:Ndus again.");
                case 9000:
                    throw new TeraboxException(
                        $"TeraBox is not available in this server's region (errno 9000), so it could not {operation}.");
                default:
                    return json;
            }
        }
    }

    /// <summary>Reads the jsToken TeraBox's home page sets for its scripts. Concurrent callers
    /// that saw the same stale token share one read.</summary>
    private async Task RenewJsTokenAsync(string stale, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_jsToken != stale) return;
            using var response = await GetAsync(new Uri(_baseUrl + "/"), null, ct);
            var html = await ReadTextAsync(response, ct);
            var match = JsTokenPattern().Match(html);
            if (!match.Success)
                throw new TeraboxException(
                    "TeraBox's home page has no jsToken, which means it did not see a signed-in account. The " +
                    "ndus cookie has probably expired: sign in to TeraBox in a browser and set Terabox:Ndus again.");
            _jsToken = Uri.UnescapeDataString(match.Groups["token"].Value);
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string? RegionOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Url-Domain-Prefix", out var values)
        && values.FirstOrDefault() is { } prefix && RegionPattern().IsMatch(prefix)
            ? prefix.ToLowerInvariant()
            : null;

    private bool MoveToRegion(string region, string fromBaseUrl)
    {
        var target = $"https://{region}.terabox.com";
        if (string.Equals(target, fromBaseUrl, StringComparison.OrdinalIgnoreCase)) return false;
        _region = region;
        _baseUrl = target;
        _links.Clear();
        _logger.LogInformation("TeraBox moved this account to its {Region} region ({BaseUrl}).", region, target);
        return true;
    }

    /// <summary>
    /// A GET that follows redirects itself, so the session cookie goes to the first host
    /// (always one TeraBox named) and after that only to TeraBox's own domains, never to a
    /// download CDN elsewhere.
    /// </summary>
    private async Task<HttpResponseMessage> GetAsync(Uri url, Action<HttpRequestMessage>? decorate, CancellationToken ct)
    {
        for (var hop = 0; ; hop++)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            if (hop == 0 || IsTeraboxHost(url.Host)) request.Headers.TryAddWithoutValidation("Cookie", _cookie);
            decorate?.Invoke(request);
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is not { } location
                || hop == MaxRedirects)
                return response;
            response.Dispose();
            url = location.IsAbsoluteUri ? location : new Uri(url, location);
        }
    }

    private void AddSessionHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation("Cookie", _cookie);
        request.Headers.TryAddWithoutValidation("Referer", _baseUrl + "/");
    }

    private string ApiUrl(string address, string jsToken, Dictionary<string, string>? query)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("app_id", _appId), new("web", "1"), new("channel", "dubox"), new("clienttype", "0"),
            new("jsToken", jsToken),
        };
        if (query is not null) parameters.AddRange(query);
        var encoded = string.Join('&', parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return $"{address}{(address.Contains('?') ? '&' : '?')}{encoded}";
    }

    private bool IsTeraboxHost(string host) =>
        _cookieDomains.Any(domain => domain.Length > 0
            && (host.Equals(domain, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)));

    private void EnsureUsable()
    {
        if (!IsConfigured) throw new InvalidOperationException("Terabox:Ndus is not set.");
        if (_configuredBaseUrl is null) throw new InvalidOperationException("Terabox:BaseUrl is not an absolute URL.");
    }

    // ---- helpers ------------------------------------------------------------------------

    /// <summary>
    /// RC4 of <paramref name="data"/> under <paramref name="key"/>, in base64: how TeraBox's
    /// web page signs a download request (key = <c>sign3</c>, data = <c>sign1</c> of
    /// <c>/api/home/info</c>).
    /// </summary>
    public static string Sign(string key, string data)
    {
        var k = Encoding.UTF8.GetBytes(key);
        if (k.Length == 0) throw new TeraboxException("TeraBox gave no download signing key.");
        var input = Encoding.UTF8.GetBytes(data);
        var s = new byte[256];
        for (var i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + k[i % k.Length]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var output = new byte[input.Length];
        for (int n = 0, i = 0, j = 0; n < input.Length; n++)
        {
            i = (i + 1) & 255;
            j = (j + s[i]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
            output[n] = (byte)(input[n] ^ s[(s[i] + s[j]) & 255]);
        }
        return Convert.ToBase64String(output);
    }

    /// <summary>The Cookie header: <c>ndus</c> (and <c>browserid</c> when set), or the
    /// value as given when a whole Cookie header was pasted into Ndus.</summary>
    private static string BuildCookie(string? ndus, string? browserId)
    {
        var value = (ndus ?? "").Trim();
        if (value.Length == 0) return "";
        if (value.Contains("ndus=", StringComparison.OrdinalIgnoreCase)) return value;
        var cookie = "ndus=" + value;
        return string.IsNullOrWhiteSpace(browserId) ? cookie : $"{cookie}; browserid={browserId.Trim()}";
    }

    private static string RegistrableDomain(string? host)
    {
        if (string.IsNullOrEmpty(host)) return "";
        var labels = host.Split('.');
        return labels.Length <= 2 ? host : string.Join('.', labels[^2..]);
    }

    private static long BlockSizeFor(long size)
    {
        var blockSize = BaseBlockSize;
        for (var limit = BaseBlockSizeLimit; size > limit; limit <<= 1) blockSize <<= 1;
        return blockSize;
    }

    private static int BlockLength(long size, long blockSize, int index) =>
        (int)Math.Min(blockSize, size - index * blockSize);

    private static async Task<string[]> HashBlocksAsync(SafeFileHandle file, long size, long blockSize, CancellationToken ct)
    {
        var hashes = new string[(int)((size + blockSize - 1) / blockSize)];
        var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(blockSize, size));
        try
        {
            for (var index = 0; index < hashes.Length; index++)
            {
                var length = BlockLength(size, blockSize, index);
                await ReadExactlyAtAsync(file, buffer.AsMemory(0, length), index * blockSize, ct);
                hashes[index] = Convert.ToHexStringLower(MD5.HashData(buffer.AsSpan(0, length)));
            }
            return hashes;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task ReadExactlyAtAsync(SafeFileHandle file, Memory<byte> buffer, long offset, CancellationToken ct)
    {
        while (buffer.Length > 0)
        {
            var read = await RandomAccess.ReadAsync(file, buffer, offset, ct);
            if (read == 0) throw new EndOfStreamException("The upload file ended early.");
            buffer = buffer[read..];
            offset += read;
        }
    }

    private static async Task SkipAsync(Stream stream, long count, CancellationToken ct)
    {
        if (count == 0) return;
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            while (count > 0)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), ct);
                if (read == 0) throw new EndOfStreamException("TeraBox's download ended early.");
                count -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>A response body as UTF-8 text. TeraBox labels some answers
    /// <c>charset=utf8</c>, a name .NET does not accept, so the label is not trusted.</summary>
    private static async Task<string> ReadTextAsync(HttpResponseMessage response, CancellationToken ct) =>
        Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(ct));

    private static JsonElement Parse(string text, string operation) =>
        TryParse(text) ?? throw new TeraboxException(
            $"TeraBox did not answer with JSON when asked to {operation}; its web API may have changed.");

    private static JsonElement? TryParse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int Int(JsonElement json, string name) => (int)Long(json, name);

    private static long Long(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt64(out var number) => number,
                JsonValueKind.String when long.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var parsed) => parsed,
                _ => 0,
            }
            : 0;

    private static string? Str(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null,
            }
            : null;

    private static JsonElement? First(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0
            ? value[0]
            : null;

    /// <summary>The token in the home page's <c>fn("…")</c> call, URL-encoded or not.</summary>
    [GeneratedRegex("""fn(?:%28|\()(?:%22|")(?<token>[^%"\\\s]+)(?:%22|")(?:%29|\))""")]
    private static partial Regex JsTokenPattern();

    [GeneratedRegex("^[A-Za-z0-9-]{1,32}$")]
    private static partial Regex RegionPattern();

    [GeneratedRegex(@"^[A-Za-z0-9.-]+(:\d+)?$")]
    private static partial Regex HostPattern();

    /// <summary>The body of a download answer, cut to the range asked for. Closing it closes
    /// the answer, which frees the connection.</summary>
    private sealed class ResponseStream(HttpResponseMessage response, Stream inner, long length) : Stream
    {
        private long _remaining = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_remaining <= 0) return 0;
            var read = inner.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            _remaining -= read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_remaining <= 0) return 0;
            var read = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _remaining)], ct);
            _remaining -= read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>TeraBox refused or did not understand a call; the message says what to check.</summary>
public sealed class TeraboxException(string message, Exception? inner = null) : Exception(message, inner);
