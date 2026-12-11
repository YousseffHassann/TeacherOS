using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.Storage;

/// <summary>
/// The platform's own Cloudflare R2 bucket, used for uploaded lesson videos. One private
/// bucket serves every center. All four values empty = off: videos stay on local disk.
/// </summary>
public sealed class R2StorageOptions
{
    public const string SectionName = "Storage:R2";

    public string AccountId { get; set; } = "";
    /// <summary>Access Key ID of an R2 API token with "Object Read &amp; Write" on the bucket.</summary>
    public string AccessKeyId { get; set; } = "";
    public string SecretAccessKey { get; set; } = "";
    public string Bucket { get; set; } = "";
    /// <summary>
    /// Optional. Only for a bucket created in a jurisdiction (e.g.
    /// https://ACCOUNT_ID.eu.r2.cloudflarestorage.com); empty = the account's default endpoint.
    /// </summary>
    public string Endpoint { get; set; } = "";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(AccessKeyId)
        && !string.IsNullOrWhiteSpace(SecretAccessKey) && !string.IsNullOrWhiteSpace(Bucket);

    /// <summary>The required settings as configuration keys, for the half-configured startup check.</summary>
    public static readonly string[] Keys =
        [nameof(AccountId), nameof(AccessKeyId), nameof(SecretAccessKey), nameof(Bucket)];
}

/// <summary>
/// Cloudflare R2 through its S3-compatible API. Keys are random GUIDs — user input never
/// reaches them. The bucket stays private (no public domain, no r2.dev URL): reads happen
/// only through URLs signed here, which costs no API call however many students press play.
/// </summary>
public sealed class R2ObjectStorage : IObjectStorage, IDisposable
{
    // SigV4 query signatures cannot outlive a week.
    private static readonly TimeSpan MaxUrlLifetime = TimeSpan.FromDays(7);

    private readonly IOptions<R2StorageOptions> _options;
    private readonly Lazy<AmazonS3Client> _client;

    public R2ObjectStorage(IOptions<R2StorageOptions> options) : this(options, null) { }

    /// <summary>For tests: <paramref name="httpClientFactory"/> replaces the network.</summary>
    public R2ObjectStorage(IOptions<R2StorageOptions> options, HttpClientFactory? httpClientFactory)
    {
        _options = options;
        _client = new Lazy<AmazonS3Client>(() => CreateClient(options.Value, httpClientFactory));
    }

    private R2StorageOptions Options => _options.Value;

    public bool IsConfigured => Options.IsComplete;

    public async Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default)
    {
        var key = $"{category}/{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var request = new PutObjectRequest
        {
            BucketName = Options.Bucket,
            Key = key,
            InputStream = content,
            AutoCloseStream = false,
            ContentType = contentType,
            // A request body cannot be rewound to hash it first, and R2 does not accept the
            // SDK's chunk-signed streaming: send the bytes once, as they arrive, over TLS.
            DisablePayloadSigning = true,
            DisableDefaultChecksumValidation = true,
            UseChunkEncoding = false
        };
        request.Headers.ContentLength = length;

        await Client.PutObjectAsync(request, ct);
        return key;
    }

    public bool CanRead(string key) => IsConfigured;

    public Task DeleteAsync(string key, CancellationToken ct = default) =>
        Client.DeleteObjectAsync(Options.Bucket, key, ct);

    public async Task<ObjectRange> OpenRangeAsync(string key, long? start, long? end, CancellationToken ct = default)
    {
        var request = new GetObjectRequest { BucketName = Options.Bucket, Key = key };
        if (start is not null)
            request.ByteRange = new ByteRange(end is null ? $"bytes={start}-" : $"bytes={start}-{end}");
        var response = await Client.GetObjectAsync(request, ct);

        // "bytes 100-199/1000" on a ranged answer; a whole-object answer has none.
        var (from, to, total) = (0L, response.ContentLength - 1, response.ContentLength);
        if (response.ContentRange is { } contentRange
            && System.Text.RegularExpressions.Regex.Match(contentRange, @"^bytes (\d+)-(\d+)/(\d+)$") is { Success: true } m)
            (from, to, total) = (long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value));
        return new ObjectRange(response.ResponseStream, from, to, total);
    }

    public string? CreateReadUrl(string key, TimeSpan lifetime)
    {
        if (lifetime > MaxUrlLifetime) lifetime = MaxUrlLifetime;
        return Client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = Options.Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime)
        });
    }

    private AmazonS3Client Client => IsConfigured
        ? _client.Value
        : throw new InvalidOperationException("Storage:R2 is not configured.");

    private static AmazonS3Client CreateClient(R2StorageOptions o, HttpClientFactory? httpClientFactory)
    {
        var endpoint = string.IsNullOrWhiteSpace(o.Endpoint)
            ? $"https://{o.AccountId.Trim()}.r2.cloudflarestorage.com"
            : o.Endpoint.Trim();
        var config = new AmazonS3Config
        {
            ServiceURL = endpoint,
            AuthenticationRegion = "auto",
            ForcePathStyle = true,
            // R2 rejects the CRC checksums newer SDKs attach to every request by default.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            // A 3 GB video over a slow line takes far longer than the default request
            // timeout; the upload ends with the caller's cancellation token instead.
            Timeout = Timeout.InfiniteTimeSpan
        };
        if (httpClientFactory is not null) config.HttpClientFactory = httpClientFactory;
        return new AmazonS3Client(
            new BasicAWSCredentials(o.AccessKeyId.Trim(), o.SecretAccessKey.Trim()), config);
    }

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
