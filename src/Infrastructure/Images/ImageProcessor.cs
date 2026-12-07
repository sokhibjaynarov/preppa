using SkiaSharp;

namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// Turns an uploaded photo into the stored form (SPEC "Rasmlar"): WebP, longest side at most 800 px,
/// EXIF orientation applied to the pixels, and no metadata at all (EXIF/GPS, XMP, IPTC, ICC).
/// Metadata never survives because only decoded pixels are re-encoded, in sRGB with no color profile.
/// </summary>
public static class ImageProcessor
{
    /// <summary>Largest accepted upload.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Largest accepted width × height of a baseline JPEG or a WebP, read from the header before any pixel is decoded.
    /// These decode natively at a reduced scale, so a 48–100 MP phone photo is never held at full size.
    /// </summary>
    public const long MaxPixelsScaledDecode = 100_000_000;

    /// <summary>
    /// Largest accepted width × height of an image decoded at full size: PNG (4 bytes a pixel) and progressive JPEG
    /// (libjpeg keeps every DCT coefficient, about 3–6 bytes a pixel, whatever the output scale).
    /// </summary>
    public const long MaxPixelsFullDecode = 40_000_000;

    /// <summary>Longest side of a stored image; smaller images keep their size.</summary>
    public const int MaxSide = 800;

    private const int WebpQuality = 80;

    private static readonly SKSamplingOptions Sampling = new(SKCubicResampler.Mitchell);

    /// <param name="maxSide">Longest side of the result; payment receipts keep more detail (1600 px) than photos.</param>
    public static ProcessedImage ToWebp(byte[] source, int maxSide = MaxSide)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaxBytes)
        {
            throw new ImageRejectedException(ImageRejection.TooLarge);
        }

        using var pixels = Decode(source, maxSide, out var origin);
        using var oriented = Orient(pixels, origin);
        using var encoded = oriented.PeekPixels().Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, WebpQuality))
            ?? throw new InvalidOperationException("WebP encoding failed.");
        return new ProcessedImage(encoded.ToArray(), oriented.Width, oriented.Height);
    }

    /// <summary>
    /// A stored image as JPEG for Telegram (sendPhoto takes JPEG/PNG, not WebP): same size, transparency flattened
    /// on white, quality 90. The input is our own WebP, already small and metadata-free.
    /// </summary>
    public static byte[] ToJpeg(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        using var data = SKData.CreateCopy(stored);
        using var codec = SKCodec.Create(data) ?? throw new ImageRejectedException(ImageRejection.NotAnImage);
        var info = codec.Info;
        if ((long)info.Width * info.Height > MaxPixelsFullDecode)
        {
            throw new ImageRejectedException(ImageRejection.TooManyPixels);
        }

        using var srgb = SKColorSpace.CreateSrgb();
        using var decoded = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            throw new ImageRejectedException(ImageRejection.NotAnImage);
        }

        using var flat = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, colorspace: null));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(decoded, 0, 0, SKSamplingOptions.Default);
        }

        using var jpeg = flat.PeekPixels().Encode(SKEncodedImageFormat.Jpeg, 90)
            ?? throw new InvalidOperationException("JPEG encoding failed.");
        return jpeg.ToArray();
    }

    /// <summary>
    /// Decodes into sRGB at no more than <see cref="MaxSide"/> on the longest side (before orientation).
    /// JPEG and WebP decode natively at a reduced scale, so a large photo never needs its full-size pixels.
    /// </summary>
    private static SKBitmap Decode(byte[] source, int maxSide, out SKEncodedOrigin origin)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data) ?? throw new ImageRejectedException(ImageRejection.NotAnImage);

        if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
        {
            throw new ImageRejectedException(ImageRejection.UnsupportedFormat);
        }

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new ImageRejectedException(ImageRejection.NotAnImage);
        }

        // PNG, and progressive JPEG (libjpeg buffers every coefficient whatever the scale), decode at full size.
        var fullDecode = codec.EncodedFormat == SKEncodedImageFormat.Png
            || (codec.EncodedFormat == SKEncodedImageFormat.Jpeg && IsProgressiveJpeg(source));
        var maxPixels = fullDecode ? MaxPixelsFullDecode : MaxPixelsScaledDecode;
        if ((long)info.Width * info.Height > maxPixels)
        {
            throw new ImageRejectedException(ImageRejection.TooManyPixels);
        }

        var target = FitInside(info.Width, info.Height, maxSide);
        var decodeSize = DecodeSize(codec, target);
        var alphaType = info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        using var srgb = SKColorSpace.CreateSrgb();
        var decoded = new SKBitmap(new SKImageInfo(decodeSize.Width, decodeSize.Height, SKColorType.Rgba8888, alphaType, srgb));
        try
        {
            // Anything but a complete decode (truncated or corrupt data) is rejected.
            if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            {
                throw new ImageRejectedException(ImageRejection.NotAnImage);
            }

            origin = codec.EncodedOrigin;
            if (decodeSize == target)
            {
                return decoded;
            }

            var resized = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, alphaType, srgb));
            if (!decoded.ScalePixels(resized, Sampling))
            {
                resized.Dispose();
                throw new InvalidOperationException("Image resize failed.");
            }

            decoded.Dispose();
            return resized;
        }
        catch
        {
            decoded.Dispose();
            throw;
        }
    }

    /// <summary>True when the JPEG's frame header is progressive (SOF2, SOF6, SOF10 or SOF14), read before decoding.</summary>
    internal static bool IsProgressiveJpeg(byte[] jpeg)
    {
        var i = 2;
        while (i + 4 <= jpeg.Length && jpeg[i] == 0xFF)
        {
            var marker = jpeg[i + 1];
            if (marker == 0xFF)
            {
                i++; // fill byte
                continue;
            }

            if (marker is 0xC2 or 0xC6 or 0xCA or 0xCE)
            {
                return true;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return false; // the first frame header decides
            }

            if (marker == 0xDA)
            {
                return false; // start of scan without a frame header: not a valid JPEG anyway
            }

            i += 2 + ((jpeg[i + 2] << 8) | jpeg[i + 3]);
        }

        return false;
    }

    /// <summary>The smallest size the codec decodes natively that is still at least <paramref name="target"/>.</summary>
    private static SKSizeI DecodeSize(SKCodec codec, SKSizeI target)
    {
        var full = codec.Info.Size;
        if (target == full)
        {
            return full;
        }

        var scaled = codec.GetScaledDimensions((float)target.Width / full.Width);
        return scaled.Width >= target.Width && scaled.Height >= target.Height && scaled.Width <= full.Width ? scaled : full;
    }

    private static SKSizeI FitInside(int width, int height, int maxSide)
    {
        var longest = Math.Max(width, height);
        if (longest <= maxSide)
        {
            return new SKSizeI(width, height);
        }

        var scale = (double)maxSide / longest;
        return new SKSizeI(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>
    /// Redraws the pixels as EXIF orientation says they must be displayed, into a bitmap with no color space
    /// (the pixels are already sRGB), so the encoder writes no ICC profile.
    /// </summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var (w, h) = (source.Width, source.Height);
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

        // x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY (source → output).
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        };

        var output = new SKBitmap(new SKImageInfo(
            swap ? h : w, swap ? w : h, SKColorType.Rgba8888, source.AlphaType, colorspace: null));
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(source, 0, 0, SKSamplingOptions.Default);
        canvas.Flush();
        return output;
    }
}

public sealed record ProcessedImage(byte[] Content, int Width, int Height)
{
    public const string ContentType = "image/webp";
}

public enum ImageRejection
{
    TooLarge,
    NotAnImage,
    UnsupportedFormat,
    TooManyPixels,
}

public sealed class ImageRejectedException(ImageRejection reason) : Exception($"Image rejected: {reason}.")
{
    public ImageRejection Reason { get; } = reason;
}
