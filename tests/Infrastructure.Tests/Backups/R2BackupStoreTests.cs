using Amazon.S3;
using Preppa.Infrastructure.Backups;
using Preppa.Infrastructure.Images;

namespace Preppa.Infrastructure.Tests.Backups;

/// <summary>
/// The off-site copy (owner 2026-12-16): each encrypted backup file goes, under its own name, to the private backups
/// bucket. A failure is a <see cref="BackupFailedException"/> whose problem (shown to owners and in logs) names the S3
/// status and code, never the bucket or a credential. No real R2: a local listener records the requests.
/// </summary>
public sealed class R2BackupStoreTests : IDisposable
{
    private const string Secret = "test-secret-access-key";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _directory = Directory.CreateTempSubdirectory("preppa-r2-backup-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Upload_PutsTheFileUnderItsName_InTheBackupsBucket()
    {
        using var endpoint = new RecordingS3Endpoint(200, headStatus: 404);
        using var store = StoreFor(endpoint.Url);
        byte[] content = [1, 2, 3, 4, 5];
        var path = Path.Combine(_directory, "preppa-nightly-2026-12-16.dump.age");
        await File.WriteAllBytesAsync(path, content, Ct);

        await store.UploadAsync(path, Ct);

        var request = Assert.Single(endpoint.Requests, request => request.Method == "PUT");
        Assert.Equal("/preppa-backups/preppa-nightly-2026-12-16.dump.age", request.Path);
        Assert.Equal("application/octet-stream", request.ContentType);
        Assert.Equal(content, request.Body);
    }

    /// <summary>
    /// A second nightly run the same day finds its file already uploaded and leaves it: under a bucket lock an overwrite
    /// would be refused and alert the owners for nothing.
    /// </summary>
    [Fact]
    public async Task AFileAlreadyInTheBucket_IsNotUploadedAgain()
    {
        using var endpoint = new RecordingS3Endpoint(200);
        using var store = StoreFor(endpoint.Url);
        var path = Path.Combine(_directory, "preppa-nightly-2026-12-16.dump.age");
        await File.WriteAllBytesAsync(path, [1], Ct);

        await store.UploadAsync(path, Ct);

        var request = Assert.Single(endpoint.Requests);
        Assert.Equal(("HEAD", "/preppa-backups/preppa-nightly-2026-12-16.dump.age"), (request.Method, request.Path));
    }

    [Fact]
    public async Task Forbidden_IsABackupFailure_NamingTheS3Code_NotTheBucketOrTheKey()
    {
        const string AccessDenied = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>AccessDenied</Code><Message>Access Denied</Message></Error>";
        using var endpoint = new RecordingS3Endpoint(403, AccessDenied, headStatus: 404);
        using var store = StoreFor(endpoint.Url);
        var path = Path.Combine(_directory, "preppa-nightly-2026-12-16.dump.age");
        await File.WriteAllBytesAsync(path, [1], Ct);

        var error = await Assert.ThrowsAsync<BackupFailedException>(() => store.UploadAsync(path, Ct));

        Assert.Contains("403", error.Problem, StringComparison.Ordinal);
        Assert.Contains("AccessDenied", error.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain("preppa-backups", error.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error.Problem, StringComparison.Ordinal);
    }

    /// <summary>A file the API's user may not read (one copied into the directory by hand). A directory is refused alike.</summary>
    [Fact]
    public async Task AFileThatCannotBeRead_IsABackupFailure()
    {
        using var endpoint = new RecordingS3Endpoint(200, headStatus: 404);
        using var store = StoreFor(endpoint.Url);
        var path = Directory.CreateDirectory(Path.Combine(_directory, "preppa-nightly-2026-12-16.dump.age")).FullName;

        var error = await Assert.ThrowsAsync<BackupFailedException>(() => store.UploadAsync(path, Ct));
        Assert.Equal("R2 upload failed: UnauthorizedAccessException", error.Problem);
    }

    [Fact]
    public async Task Unreachable_IsABackupFailure()
    {
        string url;
        using (var closed = new RecordingS3Endpoint(200))
        {
            url = closed.Url;
        }

        using var store = StoreFor(url);
        var path = Path.Combine(_directory, "preppa-nightly-2026-12-16.dump.age");
        await File.WriteAllBytesAsync(path, [1], Ct);

        var error = await Assert.ThrowsAsync<BackupFailedException>(() => store.UploadAsync(path, Ct));
        Assert.StartsWith("R2 upload failed", error.Problem, StringComparison.Ordinal);
    }

    private static R2BackupStore StoreFor(string url) =>
        new(
            new R2Options { AccessKeyId = "test", SecretAccessKey = Secret, Bucket = "preppa-photos" },
            "preppa-backups",
            new AmazonS3Config { ServiceURL = url, AuthenticationRegion = "auto", ForcePathStyle = true, MaxErrorRetry = 0, Timeout = TimeSpan.FromSeconds(10) },
            disablePayloadSigning: false);
}
