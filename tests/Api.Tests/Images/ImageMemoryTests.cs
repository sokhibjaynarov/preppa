using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Oshpazim.Api.Tests.Images;

/// <summary>
/// Converts a 48 MP phone-size photo in a separate API process (<c>check-images &lt;file&gt;</c>), which reports
/// how far its peak working set rose above the working set before the conversion. A separate process is needed:
/// Skia's pixel memory is native, and this test process's peak is shared with every other test.
/// </summary>
public sealed partial class ImageMemoryTests
{
    /// <summary>A full-size decode of 8000×6000 RGBA alone is 183 MiB.</summary>
    private const int MaxMegabytes = 64;

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "jpg")]
    [InlineData(SKEncodedImageFormat.Webp, "webp")]
    public async Task Converting48MpPhoto_DecodesAtReducedScale(SKEncodedImageFormat format, string extension)
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"oshpazim-48mp-{Guid.NewGuid():N}.{extension}");
        await File.WriteAllBytesAsync(path, Encode(8000, 6000, format), ct);
        try
        {
            var (exitCode, output) = await RunCheckImagesAsync(path, ct);

            Assert.True(exitCode == 0, output);
            var match = ReportPattern().Match(output);
            Assert.True(match.Success, output);
            Assert.Equal("8000x6000 -> 800x600", match.Groups["sizes"].Value);
            var megabytes = int.Parse(match.Groups["mb"].Value, CultureInfo.InvariantCulture);
            TestContext.Current.SendDiagnosticMessage($"{extension} 48 MP: peak memory +{megabytes} MB");
            Assert.InRange(megabytes, 0, MaxMegabytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Orange);
            using var paint = new SKPaint { Color = SKColors.SteelBlue };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 80);
        return data.ToArray();
    }

    private static async Task<(int ExitCode, string Output)> RunCheckImagesAsync(string path, CancellationToken ct)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("check-images");
        start.ArgumentList.Add(path);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(60), ct);
        return (process.ExitCode, await stdout + await stderr);
    }

    [GeneratedRegex(@"images ok: (?<sizes>\d+x\d+ -> \d+x\d+) webp, peak memory \+(?<mb>\d+) MB")]
    private static partial Regex ReportPattern();
}
