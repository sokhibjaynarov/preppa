using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Preppa.Infrastructure.Images;

namespace Preppa.Infrastructure.Backups;

/// <summary>
/// The off-site copy of a backup (owner 2026-12-16: the encrypted backup may be stored abroad). Tests replace it.
/// </summary>
public interface IBackupOffsiteStore
{
    /// <summary>
    /// Uploads one finished backup file under its own name. A failure is a <see cref="BackupFailedException"/> whose
    /// problem is safe for owners and logs.
    /// </summary>
    Task UploadAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// The private R2 backups bucket (<c>Backup:Offsite:Bucket</c>), with the photo store's credentials and S3 settings.
/// Objects are the age-encrypted dumps as they are on the server: only the owner's identity opens them. The bucket's
/// lifecycle rule removes old copies; this store never deletes.
/// </summary>
public sealed class R2BackupStore : IBackupOffsiteStore, IDisposable
{
    /// <summary>A dump grows with the database: a long attempt, unlike a phone's photo upload.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    internal const int MaxErrorRetry = 2;

    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly bool _disablePayloadSigning;

    public R2BackupStore(IOptions<R2Options> r2, IOptions<BackupOptions> backup)
        : this(r2.Value, backup.Value.Offsite.Bucket, R2ImageStore.CreateConfig(r2.Value, Timeout, MaxErrorRetry))
    {
    }

    /// <summary>For tests: another endpoint (a local fake over plain HTTP, where the SDK refuses unsigned payloads).</summary>
    internal R2BackupStore(R2Options r2, string bucket, AmazonS3Config config, bool disablePayloadSigning = true)
    {
        _bucket = bucket;
        _disablePayloadSigning = disablePayloadSigning;
        _client = new AmazonS3Client(new BasicAWSCredentials(r2.AccessKeyId, r2.SecretAccessKey), config);
    }

    public async Task UploadAsync(string path, CancellationToken cancellationToken)
    {
        var request = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = Path.GetFileName(path),
            FilePath = path,
            ContentType = "application/octet-stream",
            DisablePayloadSigning = _disablePayloadSigning,
            DisableDefaultChecksumValidation = true,

            // The file as it is (one signed or unsigned body), never aws-chunked framing around it.
            UseChunkEncoding = false,
        };
        try
        {
            // A backup file is never rewritten, so one already there is this one: a second run the same day keeps it
            // (under a bucket lock an overwrite would be refused).
            if (!await ExistsAsync(request.Key, cancellationToken))
            {
                await _client.PutObjectAsync(request, cancellationToken);
            }
        }
        catch (Exception error) when (IsStoreFailure(error, cancellationToken))
        {
            // The status and the S3 code only: never the bucket, the key or a credential.
            var problem = error is AmazonServiceException { StatusCode: > 0 } service
                ? $"{(int)service.StatusCode} {ImageStoreUnavailableException.SafeCode(service.ErrorCode) ?? service.StatusCode.ToString()}"
                : error.GetType().Name;
            throw new BackupFailedException("R2 upload failed: " + problem, error);
        }
    }

    private async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _client.GetObjectMetadataAsync(_bucket, key, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private static bool IsStoreFailure(Exception error, CancellationToken cancellationToken) => error switch
    {
        AmazonServiceException or AmazonClientException or HttpRequestException or TimeoutException => true,

        // The file itself: gone, or not readable by this user (one copied into the directory by hand).
        IOException or UnauthorizedAccessException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };

    public void Dispose() => _client.Dispose();
}

/// <summary>Used while <c>Backup:Offsite:Bucket</c> is empty; <see cref="DatabaseBackups"/> never calls it then.</summary>
internal sealed class NoBackupOffsiteStore : IBackupOffsiteStore
{
    public Task UploadAsync(string path, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Backup:Offsite:Bucket is not set.");
}
