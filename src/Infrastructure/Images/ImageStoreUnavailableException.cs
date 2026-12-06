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
}
