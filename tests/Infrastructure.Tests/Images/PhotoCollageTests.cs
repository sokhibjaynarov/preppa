using Oshpazim.Infrastructure.Images;
using SkiaSharp;

namespace Oshpazim.Infrastructure.Tests.Images;

/// <summary>The menu post collage (SPEC "Menyu posti"): tile layout and the rendered JPEG.</summary>
public sealed class PhotoCollageTests
{
    private static readonly SKColor Red = new(220, 30, 30);
    private static readonly SKColor Green = new(30, 180, 30);
    private static readonly SKColor Blue = new(30, 30, 220);
    private static readonly SKColor Yellow = new(230, 200, 20);

    /// <summary>A stored dish photo: one solid color as WebP, like the images in R2.</summary>
    private static byte[] Stored(SKColor color, int width = 800, int height = 600)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(color);
        using var data = bitmap.PeekPixels().Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, 90))!;
        return data.ToArray();
    }

    private static SKBitmap Decode(byte[] jpeg)
    {
        Assert.Equal([0xFF, 0xD8], jpeg[..2]);
        return SKBitmap.Decode(jpeg);
    }

    private static void AssertNear(SKColor expected, SKColor actual, int tolerance = 28) =>
        Assert.True(
            Math.Abs(expected.Red - actual.Red) <= tolerance && Math.Abs(expected.Green - actual.Green) <= tolerance && Math.Abs(expected.Blue - actual.Blue) <= tolerance,
            $"expected about {expected}, got {actual}");

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Layout_GivesOneTilePerPhoto_InsideTheCanvas_WithoutOverlap(int count)
    {
        var tiles = PhotoCollage.Layout(count);
        var height = PhotoCollage.HeightFor(count);

        Assert.Equal(count, tiles.Count);
        foreach (var tile in tiles)
        {
            Assert.True(tile.X >= 0 && tile.Y >= 0 && tile.Width > 0 && tile.Height > 0);
            Assert.True(tile.X + tile.Width <= PhotoCollage.Width && tile.Y + tile.Height <= height);
        }

        for (var i = 0; i < tiles.Count; i++)
        {
            for (var j = i + 1; j < tiles.Count; j++)
            {
                var (a, b) = (tiles[i], tiles[j]);
                var overlap = a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
                Assert.False(overlap, $"tiles {i} and {j} overlap");
            }
        }
    }

    [Fact]
    public void Layout_ThreePhotos_OneTallOnTheLeft_TwoStackedOnTheRight()
    {
        var tiles = PhotoCollage.Layout(3);

        Assert.Equal(PhotoCollage.HeightFor(3), tiles[0].Height);
        Assert.Equal(tiles[1].Width, tiles[2].Width);
        Assert.True(tiles[1].X > tiles[0].X && tiles[2].X == tiles[1].X && tiles[2].Y > tiles[1].Y);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Layout_OutsideOneToFour_Throws(int count) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PhotoCollage.Layout(count));

    [Fact]
    public void ToJpeg_TwoPhotos_SideBySide_InMenuOrder()
    {
        using var result = Decode(PhotoCollage.ToJpeg([Stored(Red), Stored(Blue)]));

        Assert.Equal((PhotoCollage.Width, PhotoCollage.HeightFor(2)), (result.Width, result.Height));
        AssertNear(Red, result.GetPixel(300, 320));
        AssertNear(Blue, result.GetPixel(980, 320));
        AssertNear(SKColors.White, result.GetPixel(PhotoCollage.Width / 2, 320), 12); // the gutter
    }

    [Fact]
    public void ToJpeg_FourPhotos_TwoByTwoGrid()
    {
        using var result = Decode(PhotoCollage.ToJpeg([Stored(Red), Stored(Green), Stored(Blue), Stored(Yellow)]));

        Assert.Equal((PhotoCollage.Width, PhotoCollage.HeightFor(4)), (result.Width, result.Height));
        AssertNear(Red, result.GetPixel(300, 200));
        AssertNear(Green, result.GetPixel(980, 200));
        AssertNear(Blue, result.GetPixel(300, 760));
        AssertNear(Yellow, result.GetPixel(980, 760));
    }

    [Fact]
    public void ToJpeg_MoreThanFour_UsesTheFirstFour()
    {
        using var result = Decode(PhotoCollage.ToJpeg([Stored(Red), Stored(Green), Stored(Blue), Stored(Yellow), Stored(SKColors.Black)]));

        Assert.Equal(PhotoCollage.HeightFor(4), result.Height);
        AssertNear(Yellow, result.GetPixel(980, 760));
    }

    [Fact]
    public void ToJpeg_OnePhoto_IsThatPhotoAlone_NotACollage()
    {
        using var result = Decode(PhotoCollage.ToJpeg([Stored(Red, 640, 480)]));

        Assert.Equal((640, 480), (result.Width, result.Height));
    }

    [Fact]
    public void ToJpeg_SkipsAPhotoThatCannotBeDecoded()
    {
        byte[] broken = [1, 2, 3, 4];

        using var two = Decode(PhotoCollage.ToJpeg([Stored(Red), broken, Stored(Blue)]));
        Assert.Equal(PhotoCollage.HeightFor(2), two.Height);
        AssertNear(Blue, two.GetPixel(980, 320));

        using var one = Decode(PhotoCollage.ToJpeg([broken, Stored(Green, 500, 400)]));
        Assert.Equal((500, 400), (one.Width, one.Height));
    }

    [Fact]
    public void ToJpeg_NoneDecodable_Throws() =>
        Assert.Throws<ImageRejectedException>(() => PhotoCollage.ToJpeg([[1, 2, 3], []]));

    [Fact]
    public void ToJpeg_CoverCropsAWidePhotoWithoutStretchingIt()
    {
        // 800×200: red left half, blue right half. In a 637×640 tile only the middle 200×200 shows: red | blue stay split at the center.
        using var wide = new SKBitmap(new SKImageInfo(800, 200, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(wide))
        {
            canvas.Clear(Red);
            using var paint = new SKPaint { Color = Blue };
            canvas.DrawRect(400, 0, 400, 200, paint);
        }

        using var webp = wide.PeekPixels().Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100))!;

        using var result = Decode(PhotoCollage.ToJpeg([webp.ToArray(), Stored(Green)]));

        AssertNear(Red, result.GetPixel(100, 320));
        AssertNear(Blue, result.GetPixel(540, 320));
    }

    [Fact]
    public void CoverSource_IsTheCenteredPartWithTheTilesProportions()
    {
        var tile = new CollageTile(0, 0, 600, 300); // 2:1

        var wide = PhotoCollage.CoverSource(1000, 200, tile); // 5:1: crop the sides
        Assert.Equal((300f, 0f, 700f, 200f), (wide.Left, wide.Top, wide.Right, wide.Bottom));

        var tall = PhotoCollage.CoverSource(400, 400, tile); // 1:1: crop top and bottom
        Assert.Equal((0f, 100f, 400f, 300f), (tall.Left, tall.Top, tall.Right, tall.Bottom));
    }
}
