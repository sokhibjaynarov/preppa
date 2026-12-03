using Oshpazim.Infrastructure.Images;
using Oshpazim.Tests.Shared;
using SkiaSharp;
using static Oshpazim.Infrastructure.Tests.Images.TestImages;

namespace Oshpazim.Infrastructure.Tests.Images;

public sealed class ImageUploadsTests
{
    private readonly InMemoryImageStore _store = new();

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upload_StoresWebpUnderNewKeyInFolder()
    {
        var uploads = new ImageUploads(_store, new ImageGate());

        var key = await uploads.UploadAsync(new MemoryStream(Jpeg(1600, 1200)), "cooks/5/dishes", Ct);

        Assert.Matches("^cooks/5/dishes/[0-9a-f]{32}\\.webp$", key);
        var stored = Assert.Single(_store.Objects).Value;
        Assert.Equal(key, Assert.Single(_store.Objects).Key);
        Assert.Equal("image/webp", stored.ContentType);
        using var codec = SKCodec.Create(new MemoryStream(stored.Content));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal((800, 600), (codec.Info.Width, codec.Info.Height));
    }

    [Fact]
    public async Task Upload_TwiceInSameFolder_GivesDifferentKeys()
    {
        var uploads = new ImageUploads(_store, new ImageGate());

        var first = await uploads.UploadAsync(new MemoryStream(Jpeg(100, 100)), "cooks/5/photo", Ct);
        var second = await uploads.UploadAsync(new MemoryStream(Jpeg(100, 100)), "cooks/5/photo", Ct);

        Assert.NotEqual(first, second);
        Assert.Equal(2, _store.Objects.Count);
    }

    [Fact]
    public async Task Upload_LongerThan10MB_IsRejectedWithoutReadingItAll()
    {
        var uploads = new ImageUploads(_store, new ImageGate());
        var endless = new EndlessStream();

        var error = await Assert.ThrowsAsync<ImageRejectedException>(
            () => uploads.UploadAsync(endless, "cooks/5/dishes", Ct));

        Assert.Equal(ImageRejection.TooLarge, error.Reason);
        Assert.InRange(endless.BytesRead, ImageProcessor.MaxBytes + 1, ImageProcessor.MaxBytes + (128 * 1024));
        Assert.Empty(_store.Objects);
    }

    [Fact]
    public async Task Upload_Exactly10MBOfNonImage_IsRejectedAsNotAnImage()
    {
        var uploads = new ImageUploads(_store, new ImageGate());

        var error = await Assert.ThrowsAsync<ImageRejectedException>(
            () => uploads.UploadAsync(new MemoryStream(new byte[ImageProcessor.MaxBytes]), "cooks/5/dishes", Ct));

        Assert.Equal(ImageRejection.NotAnImage, error.Reason);
        Assert.Empty(_store.Objects);
    }

    /// <summary>A non-seekable stream that never ends (like an upload that keeps coming).</summary>
    private sealed class EndlessStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)0xAB, offset, count);
            BytesRead += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
