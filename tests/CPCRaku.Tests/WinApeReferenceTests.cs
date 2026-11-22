using CPCRaku.Core;
using CPCRaku.Core.Video;
using Xunit.Abstractions;

namespace CPCRaku.Tests;

/// <summary>
/// Comparisons with WinAPE's screenshots in <c>_reference/screenshots</c>, which
/// stay out of git: where they aren't present (as on CI) these pass and say so.
/// WinAPE smooths its picture horizontally, so edges between colours can't be
/// compared pixel for pixel; flat areas and text positions can.
/// </summary>
public class WinApeReferenceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("palette-1.png", 0)]
    [InlineData("palette-2.png", 11)]
    public void Colour_chart_matches_WinAPE(string file, int firstColour)
    {
        if (RepoPaths.Reference("screenshots", file) is not string path)
        {
            output.WriteLine($"Skipped: _reference/screenshots/{file} isn't here.");
            return;
        }
        var (width, height, winApe) = PngReader.Read(path);
        Assert.Equal((Screen.Width, Screen.DisplayHeight), (width, height));
        var machine = TestMachines.BootAndType(CpcModel.Cpc6128, ScreenshotTests.ColourChart(firstColour), 250);

        // The middle of each band, clear of WinAPE's smoothing at the edges.
        for (int band = 0; band < 16; band++)
        {
            int line = 41 + band * 8 + 4;
            for (int x = 100; x < 700; x++)
            {
                uint expected = winApe[line * 2 * width + x];
                uint actual = machine.Picture.Pixels[line * width + x] & 0xFFFFFF;
                Assert.True(expected == actual,
                    $"Colour {firstColour + band} at ({x}, {line * 2}): WinAPE {expected:X6}, CPCRaku {actual:X6}.");
            }
        }
    }

    [Fact]
    public void Boot_screen_is_framed_as_WinAPE_frames_it()
    {
        if (RepoPaths.Reference("screenshots", "6128-boot-screen.png") is not string path)
        {
            output.WriteLine("Skipped: _reference/screenshots/6128-boot-screen.png isn't here.");
            return;
        }
        var (width, height, winApe) = PngReader.Read(path);
        Assert.Equal((Screen.Width, Screen.DisplayHeight), (width, height));
        var machine = TestMachines.Create().RunTo(TestMachines.BootFrames);
        var ours = new uint[width * height];
        for (int i = 0; i < ours.Length; i++) ours[i] = machine.Picture.Pixels[(i / width / 2) * width + i % width] & 0xFFFFFF;

        Assert.Equal(winApe[5 * width + 5], ours[5 * width + 5]);    // the border, clear of WinAPE's darker left column
        var (wLeft, wTop, wRight, wBottom) = BrightBox(winApe, width);
        var (left, top, right, bottom) = BrightBox(ours, width);
        Assert.Equal((wTop, wRight, wBottom), (top, right, bottom));
        Assert.InRange(left, wLeft - 2, wLeft);    // WinAPE's smoothing softens the first pixel of an edge
    }

    /// <summary>The box around the bright (yellow) pixels: the text.</summary>
    private static (int Left, int Top, int Right, int Bottom) BrightBox(uint[] pixels, int width)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if ((pixels[i] >> 16) < 0xC0 || ((pixels[i] >> 8) & 0xFF) < 0xC0) continue;
            int x = i % width, y = i / width;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        return (left, top, right, bottom);
    }
}
