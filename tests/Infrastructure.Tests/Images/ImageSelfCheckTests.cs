using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Infrastructure.Tests.Images;

public sealed class ImageSelfCheckTests
{
    [Fact]
    public void Run_ConvertsSampleAndReportsSize()
    {
        var report = ImageSelfCheck.Run();

        Assert.Equal("images ok: 1600x1200 jpeg (exif orientation 6) -> 600x800 webp", report);
    }
}
