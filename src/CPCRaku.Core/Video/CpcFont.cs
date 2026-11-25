namespace CPCRaku.Core.Video;

/// <summary>
/// Text in the CPC's own font (from the firmware ROM, at &amp;3800), drawn
/// over a picture for messages to the player.
/// </summary>
/// <remarks>
/// The picture's rows are doubled in the window, so a font pixel one picture
/// pixel wide looks as MODE 2 text does (80 columns), and two wide as MODE 1
/// (40 columns).
/// </remarks>
public static class CpcFont
{
    private const int FontAddress = 0x3800;

    /// <summary>Rows in a character.</summary>
    public const int Height = 8;

    /// <summary>The width of a character, in picture pixels, at a font pixel <paramref name="scale"/> wide.</summary>
    public static int Width(int scale) => 8 * scale;

    /// <summary>Draws the text from (x, y), each font pixel <paramref name="scale"/> pixels wide; characters outside the font show as '?'.</summary>
    public static void Draw(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, string text, int x, int y, uint ink, int scale = 1)
    {
        for (int i = 0; i < text.Length; i++)
            DrawChar(frame, lowerRom, text[i], x + i * Width(scale), y, ink, scale);
    }

    private static void DrawChar(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, char c, int x, int y, uint ink, int scale)
    {
        int code = c is >= ' ' and <= '~' ? c : '?';
        for (int line = 0; line < Height; line++)
        {
            int py = y + line;
            if (py < 0 || py >= frame.Height) continue;
            byte bits = lowerRom[FontAddress + code * 8 + line];
            for (int bit = 0; bit < 8; bit++)
            {
                if ((bits & 0x80 >> bit) == 0) continue;
                for (int dx = 0; dx < scale; dx++)
                {
                    int px = x + bit * scale + dx;
                    if (px >= 0 && px < frame.Width) frame.Pixels[py * frame.Width + px] = ink;
                }
            }
        }
    }

    /// <summary>Darkens a rectangle, so text over it can be read whatever the picture: <paramref name="amount"/> of 256.</summary>
    public static void Shade(FrameBuffer frame, int x, int y, int width, int height, int amount = 160)
    {
        int keep = 256 - amount;
        for (int row = Math.Max(y, 0); row < Math.Min(y + height, frame.Height); row++)
            for (int col = Math.Max(x, 0); col < Math.Min(x + width, frame.Width); col++)
            {
                ref uint p = ref frame.Pixels[row * frame.Width + col];
                uint r = (p >> 16 & 0xFF) * (uint)keep >> 8, g = (p >> 8 & 0xFF) * (uint)keep >> 8, b = (p & 0xFF) * (uint)keep >> 8;
                p = 0xFF000000 | r << 16 | g << 8 | b;
            }
    }
}
