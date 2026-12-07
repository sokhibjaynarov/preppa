namespace Oshpazim.Infrastructure.Images;

/// <summary>Reads an upload (at most <see cref="ImageProcessor.MaxBytes"/>), converts it and stores it under a new key.</summary>
public sealed class ImageUploads(IImageStore store, ImageGate gate)
{
    /// <summary>
    /// Returns the new object key, <c>{folder}/{uuid}.webp</c>. Throws <see cref="ImageRejectedException"/>
    /// for an upload that is too large or not an accepted image; nothing is stored then.
    /// </summary>
    public async Task<string> UploadAsync(Stream content, string folder, CancellationToken cancellationToken)
    {
        var source = await ReadAtMostAsync(content, ImageProcessor.MaxBytes, cancellationToken);
        var image = await gate.RunAsync(() => ImageProcessor.ToWebp(source), cancellationToken);
        var key = $"{folder}/{Guid.CreateVersion7():N}.webp";
        await store.PutAsync(key, image.Content, ProcessedImage.ContentType, cancellationToken);
        return key;
    }

    /// <summary>Stops reading one byte past the limit, so an oversized upload is never buffered whole.</summary>
    internal static async Task<byte[]> ReadAtMostAsync(Stream content, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (buffer.Length <= limit)
        {
            var toRead = (int)Math.Min(chunk.Length, limit + 1 - buffer.Length);
            var read = await content.ReadAsync(chunk.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            buffer.Write(chunk, 0, read);
        }

        throw new ImageRejectedException(ImageRejection.TooLarge);
    }
}
