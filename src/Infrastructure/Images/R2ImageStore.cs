using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// Cloudflare R2 through the S3 API. Keys are never reused (a new image gets a new key),
/// so objects are cached as immutable.
/// </summary>
public sealed class R2ImageStore : IImageStore, IDisposable
{
    private const string PublicCacheControl = "public, max-age=31536000, immutable";

    private readonly string _cacheControl;
    private readonly string _label;

    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly bool _disablePayloadSigning;
    private readonly ILogger<R2ImageStore> _logger;

    public R2ImageStore(IOptions<R2Options> options, ILogger<R2ImageStore>? logger = null)
        : this(options.Value, CreateConfig(options.Value), logger)
    {
    }

    /// <summary>
    /// For tests: the same store against another endpoint (a local fake, plain HTTP, where the SDK refuses unsigned
    /// payloads) or with other retry/timeout settings.
    /// </summary>
    /// <param name="bucket">Another bucket with the same credentials (the private receipts bucket); null: <see cref="R2Options.Bucket"/>.</param>
    /// <param name="cacheControl">The objects' Cache-Control; null: public and immutable (photos).</param>
    /// <param name="label">Which store a failure log names (<c>images</c> or <c>receipts</c>); never the bucket's name.</param>
    internal R2ImageStore(
        R2Options settings,
        AmazonS3Config config,
        ILogger<R2ImageStore>? logger = null,
        bool disablePayloadSigning = true,
        string? bucket = null,
        string? cacheControl = null,
        string label = ImagesLabel)
    {
        _label = label;
        _disablePayloadSigning = disablePayloadSigning;
        _bucket = bucket ?? settings.Bucket;
        _cacheControl = cacheControl ?? PublicCacheControl;
        _logger = logger ?? NullLogger<R2ImageStore>.Instance;
        _client = new AmazonS3Client(new BasicAWSCredentials(settings.AccessKeyId, settings.SecretAccessKey), config);
    }

    public const string ImagesLabel = "images";

    /// <param name="timeout">Per attempt; null: 30 s.</param>
    /// <param name="maxErrorRetry">Retries after the first attempt; null: 2.</param>
    internal static AmazonS3Config CreateConfig(R2Options settings, TimeSpan? timeout = null, int? maxErrorRetry = null) => new()
    {
        ServiceURL = $"https://{settings.AccountId}.r2.cloudflarestorage.com",
        AuthenticationRegion = "auto",
        ForcePathStyle = true,

        // R2 does not accept the SDK's default streaming checksum trailers.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,

        // A silent or hung R2 fails in bounded time (the caller answers 503), not after minutes of SDK defaults.
        Timeout = timeout ?? TimeSpan.FromSeconds(30),
        MaxErrorRetry = maxErrorRetry ?? 2,
    };

    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        using var body = new MemoryStream(content, writable: false);
        var request = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = body,
            ContentType = contentType,
            DisablePayloadSigning = _disablePayloadSigning,
            DisableDefaultChecksumValidation = true,
        };
        request.Headers.CacheControl = _cacheControl;
        await GuardAsync("Put", () => _client.PutObjectAsync(request, cancellationToken), cancellationToken);
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        GuardAsync(
            "Get",
            async () =>
            {
                try
                {
                    using var response = await _client.GetObjectAsync(_bucket, key, cancellationToken);
                    using var buffer = new MemoryStream();
                    await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
                    return buffer.ToArray();
                }
                catch (AmazonS3Exception error) when (error.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
            },
            cancellationToken);

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await GuardAsync("Delete", () => _client.DeleteObjectAsync(_bucket, key, cancellationToken), cancellationToken);

    /// <summary>
    /// Runs one R2 call; a failure of R2 itself (an S3 error answer, no connection, a timeout that is not the caller's
    /// cancellation) becomes <see cref="ImageStoreUnavailableException"/>. Logged: the store's label, the operation, the
    /// exception type, the HTTP status and the S3 error code (<c>AccessDenied</c>, <c>NoSuchBucket</c>): never the key,
    /// the bucket, the URL or the message.
    /// </summary>
    private async Task<T> GuardAsync<T>(string operation, Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception error) when (IsStoreFailure(error, cancellationToken))
        {
            var service = error as AmazonServiceException;
            _logger.LogWarning(
                "R2 {Store} {Operation} failed ({ExceptionType}, HTTP status {StatusCode}, S3 code {ErrorCode}).",
                _label,
                operation,
                error.GetType().Name,
                service?.StatusCode.ToString() ?? "none",
                ImageStoreUnavailableException.SafeCode(service?.ErrorCode) ?? "none");
            throw new ImageStoreUnavailableException(error);
        }
    }

    private static bool IsStoreFailure(Exception error, CancellationToken cancellationToken) => error switch
    {
        AmazonServiceException or AmazonClientException or HttpRequestException or TimeoutException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };

    public void Dispose() => _client.Dispose();
}
