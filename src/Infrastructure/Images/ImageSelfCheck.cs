using System.Diagnostics;
using SkiaSharp;

namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// Converts a generated photo the way an upload is converted. The API image runs it at build time
/// (<c>dotnet Oshpazim.Api.dll check-images</c>), so an image whose native Skia library is missing never ships.
/// </summary>
public static class ImageSelfCheck
{
    /// <summary>APP1 Exif segment with only IFD0 Orientation = 6 (rotate 90° clockwise).</summary>
    private static readonly byte[] ExifOrientation6 =
    [
        0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
        (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
        0x00, 0x01, 0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
    ];

    /// <summary>
    /// Converts a file and reports how far the process's peak working set rose above its working set
    /// just before the conversion (native Skia memory included). Used by the memory test.
    /// </summary>
    public static string RunFile(string path)
    {
        var source = File.ReadAllBytes(path);
        SKSizeI size;
        using (var codec = SKCodec.Create(new MemoryStream(source)))
        {
            size = codec?.Info.Size ?? default;
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var before = process.WorkingSet64;

        var result = ImageProcessor.ToWebp(source);

        process.Refresh();
        var megabytes = Math.Max(0, process.PeakWorkingSet64 - before) / (1024 * 1024);
        return $"images ok: {size.Width}x{size.Height} -> {result.Width}x{result.Height} webp, peak memory +{megabytes} MB";
    }

    public static string Run()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1600, 1200, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Orange);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90)
            ?? throw new InvalidOperationException("JPEG encoding failed.");
        var encoded = jpeg.ToArray();
        byte[] source = [.. encoded.AsSpan(0, 2), .. ExifOrientation6, .. encoded.AsSpan(2)];

        var result = ImageProcessor.ToWebp(source);

        using var codec = SKCodec.Create(new MemoryStream(result.Content))
            ?? throw new InvalidOperationException("The converted image does not decode.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Webp
            || codec.Info.Width != result.Width || codec.Info.Height != result.Height)
        {
            throw new InvalidOperationException("The converted image is not the expected WebP.");
        }

        return $"images ok: 1600x1200 jpeg (exif orientation 6) -> {result.Width}x{result.Height} webp";
    }
}
