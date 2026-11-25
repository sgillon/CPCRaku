namespace CPCRaku.Core.Video;

/// <summary>A light for the disk or the tape: what's in, and whether it's in use.</summary>
/// <param name="Label">What's in, such as "Disk 2/3".</param>
/// <param name="Lit">True while it's being read or written.</param>
/// <param name="Colour">The colour it lights up in.</param>
public readonly record struct ActivityLight(string Label, bool Lit, uint Colour);

/// <summary>
/// The small things drawn over the picture, in the border where they can be:
/// the disk and tape lights in the top right corner, and status lines in the
/// top left. Both are in the CPC's font at MODE 2 width, on a darkened patch.
/// </summary>
public static class Overlay
{
    public const uint DiskColour = 0xFF30E030, TapeColour = 0xFFFFB020;

    /// <summary>Characters in a status line; longer ones are cut short.</summary>
    public const int StatusColumns = 78;

    private const uint Text = 0xFFFFFFFF, Unlit = 0xFF505050;
    private const int Margin = 8, Top = 4, Pad = 2, Gap = 2, LedWidth = 10, LedHeight = 6;
    private const int RowHeight = CpcFont.Height + Pad * 2;

    /// <summary>Draws the lights, one under another, in the top right corner.</summary>
    public static void DrawLights(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, IReadOnlyList<ActivityLight> lights)
    {
        int y = Top;
        foreach (var light in lights)
        {
            int width = Pad * 2 + LedWidth + 6 + light.Label.Length * CpcFont.Width(1);
            int x = frame.Width - Margin - width;
            CpcFont.Shade(frame, x, y, width, RowHeight);
            frame.FillRect(x + Pad * 2, y + (RowHeight - LedHeight) / 2, LedWidth, LedHeight, light.Lit ? light.Colour : Unlit);
            CpcFont.Draw(frame, lowerRom, light.Label, x + Pad * 2 + LedWidth + 6, y + Pad, Text);
            y += RowHeight + Gap;
        }
    }

    /// <summary>Draws the lines, oldest first, in the top left corner.</summary>
    public static void DrawStatus(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, IReadOnlyList<string> lines)
    {
        int y = Top;
        foreach (var line in lines)
        {
            string text = line.Length <= StatusColumns ? line : line[..(StatusColumns - 3)] + "...";
            int width = Pad * 4 + text.Length * CpcFont.Width(1);
            CpcFont.Shade(frame, Margin, y, width, RowHeight);
            CpcFont.Draw(frame, lowerRom, text, Margin + Pad * 2, y + Pad, Text);
            y += RowHeight + Gap;
        }
    }
}
