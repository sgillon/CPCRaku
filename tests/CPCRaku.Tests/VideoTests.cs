using CPCRaku.Core.Video;

namespace CPCRaku.Tests;

public class VideoTests
{
    [Theory]
    [InlineData(0, 0xFF000000u)]   // black
    [InlineData(1, 0xFF000063u)]   // blue
    [InlineData(3, 0xFF630000u)]   // red
    [InlineData(9, 0xFF006100u)]   // green
    [InlineData(13, 0xFF636163u)]  // "white" (the half level of all three)
    [InlineData(15, 0xFFF76100u)]  // orange: red full, green half
    [InlineData(24, 0xFFF7F700u)]  // bright yellow
    [InlineData(26, 0xFFF7F7F7u)]  // bright white
    public void Firmware_colours_follow_the_three_level_rgb_scheme(int colour, uint argb)
    {
        Assert.Equal(argb, CpcPalette.Firmware[colour]);
    }

    [Fact]
    public void All_27_colours_are_distinct_and_named()
    {
        Assert.Equal(CpcPalette.Count, CpcPalette.Firmware.Distinct().Count());
        Assert.Equal(CpcPalette.Count, CpcPalette.Names.Length);
    }

    [Fact]
    public void Test_pattern_shows_every_colour_and_moves()
    {
        var first = new FrameBuffer(768, 576);
        var later = new FrameBuffer(768, 576);
        TestPattern.Draw(first, 0);
        TestPattern.Draw(later, 10);

        foreach (uint colour in CpcPalette.Firmware)
            Assert.Contains(colour, first.Pixels);
        Assert.NotEqual(first.Pixels, later.Pixels);
    }

    [Fact]
    public void FillRect_clips_to_the_frame()
    {
        var frame = new FrameBuffer(4, 4);
        frame.FillRect(-2, -2, 4, 4, 0xFFFFFFFF);

        Assert.Equal(4, frame.Pixels.Count(p => p == 0xFFFFFFFF));
        Assert.Equal(0xFFFFFFFF, frame.Pixels[0]);
        Assert.Equal(0u, frame.Pixels[2]);
    }
}
