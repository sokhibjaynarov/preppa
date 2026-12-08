using Amazon.S3;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Receipts;

/// <summary>
/// The private receipts bucket. Objects are already encrypted; nothing here is ever served by URL. A failure throws
/// <see cref="ImageStoreUnavailableException"/> (the API answers 503 <c>receipts_unavailable</c>).
/// </summary>
public interface IReceiptStore
{
    bool IsConfigured { get; }

    Task PutAsync(string key, byte[] content, CancellationToken cancellationToken);

    /// <summary>Null when there is no such object.</summary>
    Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Deleting a missing object succeeds (S3 semantics).</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>R2 through the photo store's S3 client, pointed at the receipts bucket, objects marked private and uncacheable.</summary>
public sealed class R2ReceiptStore : IReceiptStore, IDisposable
{
    private const string ContentType = "application/octet-stream";
    private const string CacheControl = "private, no-store";

    public const string Label = "receipts";

    /// <summary>
    /// A customer waits for the upload on a phone, behind Cloudflare's 100 s limit: 20 s per attempt and one retry keeps
    /// a hung R2 well under it (photos keep 30 s and two retries).
    /// </summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    internal const int MaxErrorRetry = 1;

    private readonly R2ImageStore _inner;

    public R2ReceiptStore(IOptions<R2Options> r2, IOptions<ReceiptOptions> receipts, ILogger<R2ImageStore>? logger = null)
        => _inner = new R2ImageStore(
            r2.Value, R2ImageStore.CreateConfig(r2.Value, Timeout, MaxErrorRetry), logger, bucket: receipts.Value.Bucket, cacheControl: CacheControl, label: Label);

    /// <summary>For tests: another endpoint.</summary>
    internal R2ReceiptStore(R2Options r2, string bucket, AmazonS3Config config, bool disablePayloadSigning = true, ILogger<R2ImageStore>? logger = null)
        => _inner = new R2ImageStore(r2, config, logger, disablePayloadSigning: disablePayloadSigning, bucket: bucket, cacheControl: CacheControl, label: Label);

    public bool IsConfigured => true;

    public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken) =>
        _inner.PutAsync(key, content, ContentType, cancellationToken);

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => _inner.GetAsync(key, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken) => _inner.DeleteAsync(key, cancellationToken);

    public void Dispose() => _inner.Dispose();
}

/// <summary>Receipts are not configured: every call fails as "not configured".</summary>
internal sealed class UnconfiguredReceiptStore : IReceiptStore
{
    public bool IsConfigured => false;

    public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken) => throw new ImageStoreUnavailableException();

    public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => throw new ImageStoreUnavailableException();

    public Task DeleteAsync(string key, CancellationToken cancellationToken) => throw new ImageStoreUnavailableException();
}
