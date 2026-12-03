namespace Oshpazim.Infrastructure.Images;

public sealed class ImageStoreUnavailableException() : Exception("Image storage (R2) is not configured.");
