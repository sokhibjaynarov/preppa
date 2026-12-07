using SkiaSharp;

namespace Oshpazim.Infrastructure.Images;

/// <summary>A tile of the collage canvas, in pixels.</summary>
public readonly record struct CollageTile(int X, int Y, int Width, int Height);

/// <summary>
/// One picture out of the dishes' photos for a menu post (SPEC "Menyu posti"): Telegram's sendPhoto carries a single
/// image, so a menu with two to four photographed dishes would otherwise show only the first one.
/// Layout: 2 side by side, 3 one large on the left and two stacked on the right, 4 a 2×2 grid. Photos are cover-cropped
/// (centered) into their tiles with a thin white gutter; the result is a JPEG, 1280 px wide.
/// </summary>
public static class PhotoCollage
{
    /// <summary>Most photos in one collage; later ones are left out.</summary>
    public const int MaxPhotos = 4;

    /// <summary>Canvas width in pixels.</summary>
    public const int Width = 1280;

    private const int Gutter = 6;
    private const int JpegQuality = 88;

    /// <summary>Canvas height for <paramref name="count"/> photos: 2 are side by side (square-ish tiles), 3 and 4 take two rows.</summary>
    public static int HeightFor(int count) => count <= 2 ? 640 : 960;

    /// <summary>Tile rectangles for <paramref name="count"/> photos (1 to <see cref="MaxPhotos"/>), in menu order; they never overlap and stay inside the canvas.</summary>
    public static IReadOnlyList<CollageTile> Layout(int count)
    {
        if (count is < 1 or > MaxPhotos)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, $"A collage holds 1 to {MaxPhotos} photos.");
        }

        var height = HeightFor(count);
        var half = (Width - Gutter) / 2;
        var right = Width - half;
        var halfHeight = (height - Gutter) / 2;
        var bottom = height - halfHeight;
        return count switch
        {
            1 => [new(0, 0, Width, height)],
            2 => [new(0, 0, half, height), new(right, 0, half, height)],
            3 => [new(0, 0, half, height), new(right, 0, half, halfHeight), new(right, bottom, half, halfHeight)],
            _ => [new(0, 0, half, halfHeight), new(right, 0, half, halfHeight), new(0, bottom, half, halfHeight), new(right, bottom, half, halfHeight)],
        };
    }

    /// <summary>
    /// The stored photos (our own WebP, 800 px at most) as one JPEG. A photo that cannot be decoded is skipped; with only
    /// one good photo left the result is that photo alone, as <see cref="ImageProcessor.ToJpeg"/> makes it.
    /// Throws <see cref="ImageRejectedException"/> when none can be decoded.
    /// </summary>
    public static byte[] ToJpeg(IReadOnlyList<byte[]> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var decoded = new List<SKBitmap>();
        byte[]? firstGood = null;
        try
        {
            foreach (var bytes in stored.Take(MaxPhotos))
            {
                var bitmap = TryDecode(bytes);
                if (bitmap is not null)
                {
                    firstGood ??= bytes;
                    decoded.Add(bitmap);
                }
            }

            return decoded.Count switch
            {
                0 => throw new ImageRejectedException(ImageRejection.NotAnImage),
                1 => ImageProcessor.ToJpeg(firstGood!),
                _ => Compose(decoded),
            };
        }
        finally
        {
            foreach (var bitmap in decoded)
            {
                bitmap.Dispose();
            }
        }
    }

    private static byte[] Compose(List<SKBitmap> photos)
    {
        var tiles = Layout(photos.Count);
        var height = HeightFor(photos.Count);
        using var canvasBitmap = new SKBitmap(new SKImageInfo(Width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, colorspace: null));
        using (var canvas = new SKCanvas(canvasBitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { IsAntialias = true };
            var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
            for (var i = 0; i < photos.Count; i++)
            {
                using var image = SKImage.FromBitmap(photos[i]);
                var tile = tiles[i];
                canvas.Save();
                var target = new SKRect(tile.X, tile.Y, tile.X + tile.Width, tile.Y + tile.Height);
                canvas.ClipRect(target);
                canvas.DrawImage(image, CoverSource(photos[i].Width, photos[i].Height, tile), target, sampling, paint);
                canvas.Restore();
            }
        }

        using var jpeg = canvasBitmap.PeekPixels().Encode(SKEncodedImageFormat.Jpeg, JpegQuality)
            ?? throw new InvalidOperationException("JPEG encoding failed.");
        return jpeg.ToArray();
    }

    /// <summary>The centered part of a <paramref name="width"/>×<paramref name="height"/> photo with the tile's proportions (cover crop).</summary>
    internal static SKRect CoverSource(int width, int height, CollageTile tile)
    {
        var tileRatio = (float)tile.Width / tile.Height;
        var photoRatio = (float)width / height;
        if (photoRatio > tileRatio)
        {
            var cropped = height * tileRatio;
            var left = (width - cropped) / 2;
            return new SKRect(left, 0, left + cropped, height);
        }

        var croppedHeight = width / tileRatio;
        var top = (height - croppedHeight) / 2;
        return new SKRect(0, top, width, top + croppedHeight);
    }

    private static SKBitmap? TryDecode(byte[]? stored)
    {
        if (stored is null || stored.Length == 0)
        {
            return null;
        }

        try
        {
            using var data = SKData.CreateCopy(stored);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > ImageProcessor.MaxPixelsFullDecode)
            {
                return null;
            }

            using var srgb = SKColorSpace.CreateSrgb();
            var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success)
            {
                return bitmap;
            }

            bitmap.Dispose();
            return null;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
