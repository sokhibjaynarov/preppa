using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Receipts;
using Oshpazim.Tests.Shared;
using SkiaSharp;
using static Oshpazim.Infrastructure.Tests.Images.TestImages;

namespace Oshpazim.Infrastructure.Tests.Receipts;

/// <summary>Step 16: an upload is re-encoded (WebP, at most 1600 px, no metadata), then encrypted, then stored.</summary>
public sealed class ReceiptFilesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryReceiptStore _store = new();
    private readonly ReceiptFiles _files;

    public ReceiptFilesTests() => _files = new ReceiptFiles(_store, ReceiptCipherTests.Cipher(ReceiptCipherTests.NewKey(), "k1"), new ImageGate());

    [Fact]
    public async Task Save_StoresOnlyCiphertext_AndReadReturnsTheCleanWebp()
    {
        var source = InsertSegments(Jpeg(3000, 2000), ExifSegment(orientation: 1), XmpSegment());
        Assert.True(Contains(source, MetadataMarker));

        var saved = await _files.SaveAsync(new MemoryStream(source), cookId: 42, Ct);

        Assert.StartsWith("42/", saved.ObjectKey);
        Assert.Equal("k1", saved.KeyId);
        var stored = _store.Objects[saved.ObjectKey];
        Assert.Equal(stored.Length, saved.SizeBytes);
        Assert.False(Contains(stored, "WEBP"));
        Assert.False(Contains(stored, MetadataMarker));

        var image = await _files.ReadAsync(saved.ObjectKey, Ct);
        Assert.NotNull(image);
        Assert.True(Contains(image, "WEBP"));
        Assert.False(Contains(image, MetadataMarker));
        Assert.False(Contains(image, "Exif"));
        using var bitmap = SKBitmap.Decode(image);
        Assert.Equal((1600, 1067), (bitmap.Width, bitmap.Height));
    }

    [Fact]
    public async Task Read_MissingObject_IsNull_TamperedObject_Throws()
    {
        Assert.Null(await _files.ReadAsync("42/none", Ct));

        var saved = await _files.SaveAsync(new MemoryStream(Jpeg(400, 300)), cookId: 42, Ct);
        var bytes = (byte[])_store.Objects[saved.ObjectKey].Clone();
        bytes[^5] ^= 0xFF;
        _store.Overwrite(saved.ObjectKey, bytes);

        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => _files.ReadAsync(saved.ObjectKey, Ct));
    }

    [Fact]
    public async Task NotAnImage_IsRejected_AndNothingIsStored()
    {
        await Assert.ThrowsAsync<ImageRejectedException>(() => _files.SaveAsync(new MemoryStream(Gif()), cookId: 42, Ct));
        await Assert.ThrowsAsync<ImageRejectedException>(() => _files.SaveAsync(new MemoryStream(new byte[ImageProcessor.MaxBytes + 1]), cookId: 42, Ct));

        Assert.Empty(_store.Objects);
    }

    [Fact]
    public async Task StoreDown_Throws503Kind()
    {
        _store.FailPuts();

        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => _files.SaveAsync(new MemoryStream(Jpeg(400, 300)), cookId: 42, Ct));
    }

    [Fact]
    public void ImageProcessor_ReceiptSide_Is1600()
    {
        var result = ImageProcessor.ToWebp(Jpeg(4000, 1000), ReceiptFiles.MaxSide);

        Assert.Equal((1600, 400), (result.Width, result.Height));
        Assert.Equal((800, 200), (ImageProcessor.ToWebp(Jpeg(4000, 1000)).Width, ImageProcessor.ToWebp(Jpeg(4000, 1000)).Height));
    }
}
