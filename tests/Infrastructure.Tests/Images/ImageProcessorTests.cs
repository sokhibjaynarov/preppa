using Oshpazim.Infrastructure.Images;
using SkiaSharp;
using static Oshpazim.Infrastructure.Tests.Images.TestImages;

namespace Oshpazim.Infrastructure.Tests.Images;

public sealed class ImageProcessorTests
{
    /// <summary>The only RIFF chunks a WebP without metadata has (VP8X/ALPH for alpha).</summary>
    private static readonly string[] PixelChunks = ["VP8 ", "VP8L", "VP8X", "ALPH"];

    [Fact]
    public void ToWebp_WideJpeg_LongestSideBecomes800()
    {
        var result = ImageProcessor.ToWebp(Jpeg(2000, 1000));

        AssertWebp(result, 800, 400);
    }

    [Fact]
    public void ToWebp_TallPng_LongestSideBecomes800()
    {
        var result = ImageProcessor.ToWebp(Png(600, 1500));

        AssertWebp(result, 320, 800);
    }

    [Fact]
    public void ToWebp_SmallImage_IsNotUpscaled()
    {
        var result = ImageProcessor.ToWebp(Jpeg(300, 200));

        AssertWebp(result, 300, 200);
    }

    [Fact]
    public void ToWebp_JpegWithExifGpsXmpAndIptc_DropsAllMetadata()
    {
        var source = InsertSegments(Jpeg(1200, 900), ExifSegment(orientation: 1), XmpSegment(), IptcSegment());
        Assert.True(Contains(source, MetadataMarker)); // precondition: the marker is in the source

        var result = ImageProcessor.ToWebp(source);

        Assert.All(WebpChunks(result.Content), chunk => Assert.Contains(chunk, PixelChunks));
        Assert.False(Contains(result.Content, MetadataMarker));
        Assert.False(Contains(result.Content, "Exif"));
        Assert.False(Contains(result.Content, "ns.adobe.com"));
        Assert.False(Contains(result.Content, "8BIM"));
    }

    [Fact]
    public void ToWebp_PngWithIccProfile_DropsProfile()
    {
        using var displayP3 = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        var source = Png(400, 300, displayP3);
        Assert.True(Contains(source, "iCCP")); // precondition: the source carries a profile

        var result = ImageProcessor.ToWebp(source);

        Assert.All(WebpChunks(result.Content), chunk => Assert.Contains(chunk, PixelChunks));
        Assert.DoesNotContain("ICCP", WebpChunks(result.Content));
    }

    [Fact]
    public void ToWebp_PngWithAlpha_KeepsTransparency()
    {
        var result = ImageProcessor.ToWebp(PngWithAlpha(100, 100));

        using var decoded = SKBitmap.Decode(result.Content);
        Assert.True(decoded.GetPixel(50, 10).Alpha < 16);
        Assert.Equal(Red, NearestQuadrantColor(decoded.GetPixel(50, 90)));
    }

    /// <summary>
    /// Source quadrants: top-left red, top-right green, bottom-left blue, bottom-right white (40×20).
    /// The output shows the image as EXIF orientation says it must be displayed, and has no orientation left.
    /// </summary>
    [Theory]
    [InlineData(1, 40, 20, "red", "green")]
    [InlineData(2, 40, 20, "green", "red")]
    [InlineData(3, 40, 20, "white", "blue")]
    [InlineData(4, 40, 20, "blue", "white")]
    [InlineData(5, 20, 40, "red", "blue")]
    [InlineData(6, 20, 40, "blue", "red")]
    [InlineData(7, 20, 40, "white", "green")]
    [InlineData(8, 20, 40, "green", "white")]
    public void ToWebp_ExifOrientation_IsAppliedToPixels(
        ushort orientation, int width, int height, string topLeft, string topRight)
    {
        var source = InsertSegments(Jpeg(40, 20, quality: 100), ExifSegment(orientation));

        var result = ImageProcessor.ToWebp(source);

        Assert.Equal((width, height), (result.Width, result.Height));
        using var codec = SKCodec.Create(new MemoryStream(result.Content));
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
        using var decoded = SKBitmap.Decode(result.Content);
        Assert.Equal((width, height), (decoded.Width, decoded.Height));
        Assert.Equal(ColorNamed(topLeft), NearestQuadrantColor(decoded.GetPixel(width / 4, height / 4)));
        Assert.Equal(ColorNamed(topRight), NearestQuadrantColor(decoded.GetPixel(width * 3 / 4, height / 4)));
    }

    [Fact]
    public void ToWebp_NotAnImage_IsRejected()
    {
        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp("hello, not an image"u8.ToArray()));

        Assert.Equal(ImageRejection.NotAnImage, error.Reason);
    }

    [Fact]
    public void ToWebp_EmptyFile_IsRejected()
    {
        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp([]));

        Assert.Equal(ImageRejection.NotAnImage, error.Reason);
    }

    [Fact]
    public void ToWebp_TruncatedJpeg_IsRejected()
    {
        var jpeg = Jpeg(1200, 900);

        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(jpeg[..(jpeg.Length / 2)]));

        Assert.Equal(ImageRejection.NotAnImage, error.Reason);
    }

    [Fact]
    public void ToWebp_Gif_IsRejectedAsUnsupported()
    {
        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(Gif()));

        Assert.Equal(ImageRejection.UnsupportedFormat, error.Reason);
    }

    [Fact]
    public void ToWebp_MoreThan10MB_IsRejected()
    {
        var source = new byte[(10 * 1024 * 1024) + 1];

        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(source));

        Assert.Equal(ImageRejection.TooLarge, error.Reason);
        Assert.Equal(10 * 1024 * 1024, ImageProcessor.MaxBytes);
    }

    [Fact]
    public void ToWebp_JpegHeaderAbove100Mp_IsRejectedBeforeDecoding()
    {
        // 12000×9000 = 108 MP in the header; the scan data is a tiny image, so decoding would fail differently.
        var source = WithFrameSize(Jpeg(64, 48), 12000, 9000);

        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(source));

        Assert.Equal(ImageRejection.TooManyPixels, error.Reason);
        Assert.Equal(100_000_000, ImageProcessor.MaxPixelsScaledDecode);
    }

    [Fact]
    public void ToWebp_JpegHeaderAt48Mp_PassesPixelCheck()
    {
        // Only the header says 48 MP (the scan data is 64×48); whatever the decoder makes of that,
        // the pixel cap must not reject it. A real 48 MP photo is converted in ImageMemoryTests.
        var source = WithFrameSize(Jpeg(64, 48), 8000, 6000);

        var error = Record.Exception(() => ImageProcessor.ToWebp(source));

        Assert.False(error is ImageRejectedException { Reason: ImageRejection.TooManyPixels });
    }

    /// <summary>
    /// libjpeg cannot decode a progressive JPEG at a reduced scale: it buffers every coefficient (measured +294 MB for
    /// 100 MP 4:2:0). So progressive JPEGs get the full-decode cap, like PNG.
    /// </summary>
    [Fact]
    public void ToWebp_ProgressiveJpegHeaderAbove40Mp_IsRejectedBeforeDecoding()
    {
        var source = WithFrameSize(Progressive(Jpeg(64, 48)), 8000, 6000);

        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(source));

        Assert.Equal(ImageRejection.TooManyPixels, error.Reason);
    }

    [Fact]
    public void ToWebp_ProgressiveJpegAt40Mp_PassesPixelCheck()
    {
        var source = WithFrameSize(Progressive(Jpeg(64, 48)), 8000, 5000);

        var error = Record.Exception(() => ImageProcessor.ToWebp(source));

        Assert.False(error is ImageRejectedException { Reason: ImageRejection.TooManyPixels });
    }

    /// <summary>Marks a baseline JPEG's frame as progressive (SOF0 → SOF2); its header still parses.</summary>
    private static byte[] Progressive(byte[] jpeg)
    {
        var copy = (byte[])jpeg.Clone();
        for (var i = 2; i < copy.Length - 1; i++)
        {
            if (copy[i] == 0xFF && copy[i + 1] == 0xC0)
            {
                copy[i + 1] = 0xC2;
                return copy;
            }
        }

        throw new ArgumentException("No SOF0 marker.", nameof(jpeg));
    }

    [Fact]
    public void ToWebp_PngHeaderAbove40Mp_IsRejectedBeforeDecoding()
    {
        // PNG has no reduced-scale decoding, so its cap stays at 40 MP (8000×6000 = 48 MP here).
        var source = WithPngSize(Png(64, 48), 8000, 6000);

        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToWebp(source));

        Assert.Equal(ImageRejection.TooManyPixels, error.Reason);
        Assert.Equal(40_000_000, ImageProcessor.MaxPixelsFullDecode);
    }

    [Fact]
    public void ToJpeg_ConvertsStoredWebpForTelegram_FlatteningTransparencyOnWhite()
    {
        var webp = ImageProcessor.ToWebp(PngWithAlpha(100, 100)).Content;

        var jpeg = ImageProcessor.ToJpeg(webp);

        using var codec = SKCodec.Create(new MemoryStream(jpeg));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal((100, 100), (codec.Info.Width, codec.Info.Height));
        using var decoded = SKBitmap.Decode(jpeg);
        Assert.Equal(White, NearestQuadrantColor(decoded.GetPixel(50, 10)));
        Assert.Equal(Red, NearestQuadrantColor(decoded.GetPixel(50, 90)));
    }

    [Fact]
    public void ToJpeg_NotAnImage_IsRejected()
    {
        var error = Assert.Throws<ImageRejectedException>(() => ImageProcessor.ToJpeg("nope"u8.ToArray()));

        Assert.Equal(ImageRejection.NotAnImage, error.Reason);
    }

    private static void AssertWebp(ProcessedImage result, int width, int height)
    {
        Assert.Equal("image/webp", ProcessedImage.ContentType);
        Assert.Equal((width, height), (result.Width, result.Height));
        using var codec = SKCodec.Create(new MemoryStream(result.Content));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal((width, height), (codec.Info.Width, codec.Info.Height));
    }

    private static SKColor ColorNamed(string name) => name switch
    {
        "red" => Red,
        "green" => Green,
        "blue" => Blue,
        "white" => White,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
