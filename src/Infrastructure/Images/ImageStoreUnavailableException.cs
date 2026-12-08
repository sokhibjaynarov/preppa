using Amazon.Runtime;

namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// The image store cannot be used: R2 is not configured (<see cref="IsNotConfigured"/>) or a call to it failed
/// (the cause is the inner exception). The API answers 503 <c>images_unavailable</c> either way.
/// </summary>
public sealed class ImageStoreUnavailableException : Exception
{
    public ImageStoreUnavailableException()
        : base("Image storage (R2) is not configured.")
    {
    }

    public ImageStoreUnavailableException(Exception inner)
        : base("Image storage (R2) is not reachable.", inner)
    {
    }

    /// <summary>True when R2 is not set up at all; false when a call to a configured R2 failed (try again later).</summary>
    public bool IsNotConfigured => InnerException is null;

    /// <summary>
    /// What went wrong, safe to log or tell the owner: the S3 error code (<c>AccessDenied</c>, <c>NoSuchBucket</c>), else
    /// the HTTP status, else the exception type. Never the message (it can carry the bucket or the key).
    /// </summary>
    public string Cause => InnerException switch
    {
        null => "NotConfigured",
        AmazonServiceException service => SafeCode(service.ErrorCode) ?? service.StatusCode.ToString(),
        var other => other.GetType().Name,
    };

    /// <summary>An S3 error code is a short word (<c>AccessDenied</c>); anything else is dropped.</summary>
    internal static string? SafeCode(string? code) =>
        code is { Length: > 0 and <= 64 } && code.All(char.IsAsciiLetterOrDigit) ? code : null;
}
