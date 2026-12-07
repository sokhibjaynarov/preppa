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
    internal R2ImageStore(
        R2Options settings,
        AmazonS3Config config,
        ILogger<R2ImageStore>? logger = null,
        bool disablePayloadSigning = true,
        string? bucket = null,
        string? cacheControl = null)
    {
        _disablePayloadSigning = disablePayloadSigning;
        _bucket = bucket ?? settings.Bucket;
        _cacheControl = cacheControl ?? PublicCacheControl;
        _logger = logger ?? NullLogger<R2ImageStore>.Instance;
        _client = new AmazonS3Client(new BasicAWSCredentials(settings.AccessKeyId, settings.SecretAccessKey), config);
    }

    internal static AmazonS3Config CreateConfig(R2Options settings) => new()
    {
        ServiceURL = $"https://{settings.AccountId}.r2.cloudflarestorage.com",
        AuthenticationRegion = "auto",
        ForcePathStyle = true,

        // R2 does not accept the SDK's default streaming checksum trailers.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,

        // A silent or hung R2 fails in bounded time (the caller answers 503), not after minutes of SDK defaults.
        Timeout = TimeSpan.FromSeconds(30),
        MaxErrorRetry = 2,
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
        await GuardAsync(() => _client.PutObjectAsync(request, cancellationToken), cancellationToken);
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) =>
        GuardAsync(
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
        await GuardAsync(() => _client.DeleteObjectAsync(_bucket, key, cancellationToken), cancellationToken);

    /// <summary>
    /// Runs one R2 call; a failure of R2 itself (an S3 error answer, no connection, a timeout that is not the caller's
    /// cancellation) becomes <see cref="ImageStoreUnavailableException"/>. Only the exception type and the HTTP
    /// status are logged: never the key, the URL or the message.
    /// </summary>
    private async Task<T> GuardAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception error) when (IsStoreFailure(error, cancellationToken))
        {
            _logger.LogWarning(
                "R2 call failed ({ExceptionType}, HTTP status {StatusCode}).",
                error.GetType().Name,
                (error as AmazonServiceException)?.StatusCode.ToString() ?? "none");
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
