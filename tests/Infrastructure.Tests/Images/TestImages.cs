using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Oshpazim.Infrastructure.Tests.Images;

/// <summary>Builds test images: Skia-encoded pixels plus hand-written JPEG metadata segments.</summary>
internal static class TestImages
{
    public static readonly SKColor Red = new(255, 0, 0);
    public static readonly SKColor Green = new(0, 255, 0);
    public static readonly SKColor Blue = new(0, 0, 255);
    public static readonly SKColor White = new(255, 255, 255);

    /// <summary>Text that only the metadata segments carry; it must not survive processing.</summary>
    public const string MetadataMarker = "oshpazim-private-marker";

    public static byte[] Jpeg(int width, int height, int quality = 95) =>
        Encode(Quadrants(width, height), SKEncodedImageFormat.Jpeg, quality);

    public static byte[] Png(int width, int height, SKColorSpace? colorSpace = null)
    {
        using var bitmap = Quadrants(width, height, colorSpace);
        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>Top half fully transparent, bottom half opaque red.</summary>
    public static byte[] PngWithAlpha(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = Red };
            canvas.DrawRect(0, height / 2f, width, height / 2f, paint);
        }

        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>A 1×1 GIF: a real image in a format the processor does not accept.</summary>
    public static byte[] Gif() =>
        Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

    /// <summary>Quadrants: top-left red, top-right green, bottom-left blue, bottom-right white.</summary>
    public static SKBitmap Quadrants(int width, int height, SKColorSpace? colorSpace = null)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, colorSpace));
        using var canvas = new SKCanvas(bitmap);
        Fill(canvas, Red, 0, 0, width / 2f, height / 2f);
        Fill(canvas, Green, width / 2f, 0, width, height / 2f);
        Fill(canvas, Blue, 0, height / 2f, width / 2f, height);
        Fill(canvas, White, width / 2f, height / 2f, width, height);
        return bitmap;
    }

    /// <summary>Inserts whole JPEG segments (marker included) right after SOI.</summary>
    public static byte[] InsertSegments(byte[] jpeg, params byte[][] segments)
    {
        if (jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new ArgumentException("Not a JPEG.", nameof(jpeg));
        }

        return [.. jpeg.AsSpan(0, 2), .. segments.SelectMany(segment => segment), .. jpeg.AsSpan(2)];
    }

    /// <summary>APP1 Exif: IFD0 with Orientation and a GPS IFD (latitude N 41° 18').</summary>
    public static byte[] ExifSegment(ushort orientation)
    {
        var tiff = new byte[92];
        var s = tiff.AsSpan();
        "MM"u8.CopyTo(s);
        BinaryPrimitives.WriteUInt16BigEndian(s[2..], 42);
        BinaryPrimitives.WriteUInt32BigEndian(s[4..], 8);

        // IFD0 at 8: Orientation, GPSInfo pointer; next IFD = 0.
        BinaryPrimitives.WriteUInt16BigEndian(s[8..], 2);
        WriteEntry(s[10..], tag: 0x0112, type: 3, count: 1, value: (uint)orientation << 16);
        WriteEntry(s[22..], tag: 0x8825, type: 4, count: 1, value: 38);
        BinaryPrimitives.WriteUInt32BigEndian(s[34..], 0);

        // GPS IFD at 38: GPSLatitudeRef "N", GPSLatitude (3 rationals at 68); next IFD = 0.
        BinaryPrimitives.WriteUInt16BigEndian(s[38..], 2);
        WriteEntry(s[40..], tag: 0x0001, type: 2, count: 2, value: (uint)'N' << 24);
        WriteEntry(s[52..], tag: 0x0002, type: 5, count: 3, value: 68);
        BinaryPrimitives.WriteUInt32BigEndian(s[64..], 0);
        uint[] latitude = [41, 1, 18, 1, 0, 1];
        for (var i = 0; i < latitude.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(s[(68 + (i * 4))..], latitude[i]);
        }

        return Segment(0xE1, [.. "Exif\0\0"u8, .. tiff]);
    }

    public static byte[] XmpSegment() =>
        Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.ASCII.GetBytes(
            $"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            $"<rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\" dc:creator=\"{MetadataMarker}\"/>" +
            "</rdf:RDF></x:xmpmeta>")]);

    /// <summary>APP13 Photoshop IRB with one IPTC caption record.</summary>
    public static byte[] IptcSegment()
    {
        var caption = Encoding.ASCII.GetBytes(MetadataMarker);
        byte[] iptc = [0x1C, 0x02, 0x78, (byte)(caption.Length >> 8), (byte)caption.Length, .. caption];
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)iptc.Length);
        byte[] resource = [.. "8BIM"u8, 0x04, 0x04, 0x00, 0x00, .. size, .. iptc];
        if (resource.Length % 2 == 1)
        {
            resource = [.. resource, 0x00];
        }

        return Segment(0xED, [.. "Photoshop 3.0\0"u8, .. resource]);
    }

    /// <summary>Rewrites the frame size in the SOF header; the scan data stays the original size.</summary>
    public static byte[] WithFrameSize(byte[] jpeg, int width, int height)
    {
        var copy = (byte[])jpeg.Clone();
        for (var i = 2; i < copy.Length - 9; i++)
        {
            if (copy[i] == 0xFF && copy[i + 1] is 0xC0 or 0xC1 or 0xC2)
            {
                BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(i + 5), (ushort)height);
                BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(i + 7), (ushort)width);
                return copy;
            }
        }

        throw new ArgumentException("No SOF marker.", nameof(jpeg));
    }

    /// <summary>Rewrites the size in a PNG's IHDR chunk (and its CRC); the image data stays the original size.</summary>
    public static byte[] WithPngSize(byte[] png, int width, int height)
    {
        var copy = (byte[])png.Clone();
        Assert.Equal("IHDR", Encoding.ASCII.GetString(copy, 12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(20), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(29), Crc32(copy.AsSpan(12, 17)));
        return copy;
    }

    /// <summary>FourCCs of a WebP file's RIFF chunks, in order.</summary>
    public static List<string> WebpChunks(byte[] webp)
    {
        Assert.Equal("RIFF", Encoding.ASCII.GetString(webp, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(webp, 8, 4));
        var chunks = new List<string>();
        var offset = 12;
        while (offset + 8 <= webp.Length)
        {
            chunks.Add(Encoding.ASCII.GetString(webp, offset, 4));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(offset + 4));
            offset += 8 + (int)size + (int)(size % 2);
        }

        return chunks;
    }

    /// <summary>The nearest of the four quadrant colors (lossy encoding shifts colors slightly).</summary>
    public static SKColor NearestQuadrantColor(SKColor color) =>
        new[] { Red, Green, Blue, White }.MinBy(candidate =>
            Square(candidate.Red - color.Red) + Square(candidate.Green - color.Green) + Square(candidate.Blue - color.Blue));

    public static bool Contains(byte[] data, string ascii) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(ascii)) >= 0;

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static int Square(int value) => value * value;

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    private static void Fill(SKCanvas canvas, SKColor color, float left, float top, float right, float bottom)
    {
        using var paint = new SKPaint { Color = color };
        canvas.DrawRect(SKRect.Create(left, top, right - left, bottom - top), paint);
    }

    private static void WriteEntry(Span<byte> entry, ushort tag, ushort type, uint count, uint value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(entry, tag);
        BinaryPrimitives.WriteUInt16BigEndian(entry[2..], type);
        BinaryPrimitives.WriteUInt32BigEndian(entry[4..], count);
        BinaryPrimitives.WriteUInt32BigEndian(entry[8..], value);
    }

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        return [0xFF, marker, (byte)(length >> 8), (byte)length, .. payload];
    }
}
