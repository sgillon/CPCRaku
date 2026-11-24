namespace CPCRaku.Core.Video;

/// <summary>
/// A message for the player, drawn over the picture in a box along the
/// bottom, in the CPC's own font (from the firmware ROM, at &amp;3800).
/// </summary>
/// <remarks>
/// Characters are drawn as MODE 1 draws them: each font pixel is two picture
/// pixels wide and one high (the window doubles the rows), so 48 fit across.
/// </remarks>
public static class Notice
{
    /// <summary>Characters per line inside the box.</summary>
    public const int Columns = 44;

    private const int FontAddress = 0x3800;
    private const int CharWidth = Screen.PixelsPerCharacter, CharHeight = 8;
    private const int Padding = 6, Border = 2, BottomMargin = 12;
    private const uint Paper = 0xFF000080, Ink = 0xFFFFFF00, Edge = 0xFFFFFFFF;

    /// <summary>Splits the text into lines of at most <paramref name="columns"/> characters, at spaces where it can.</summary>
    public static List<string> Wrap(string text, int columns = Columns)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string rest = word;
                while (rest.Length > columns)
                {
                    if (line.Length > 0) { lines.Add(line); line = ""; }
                    lines.Add(rest[..columns]);
                    rest = rest[columns..];
                }
                if (line.Length == 0) line = rest;
                else if (line.Length + 1 + rest.Length <= columns) line += " " + rest;
                else { lines.Add(line); line = rest; }
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>Draws the text, wrapped, in a box along the bottom of the frame.</summary>
    /// <param name="lowerRom">The firmware ROM, for its font.</param>
    public static void Draw(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, string text)
    {
        var lines = Wrap(text);
        int columns = lines.Max(l => l.Length);
        int width = columns * CharWidth + 2 * (Padding * 2 + Border);
        int height = lines.Count * CharHeight + 2 * (Padding + Border);
        int left = (frame.Width - width) / 2, top = frame.Height - BottomMargin - height;

        frame.FillRect(left, top, width, height, Edge);
        frame.FillRect(left + Border * 2, top + Border, width - Border * 4, height - Border * 2, Paper);
        int textLeft = left + Border * 2 + Padding * 2, textTop = top + Border + Padding;
        for (int row = 0; row < lines.Count; row++)
            for (int col = 0; col < lines[row].Length; col++)
                DrawChar(frame, lowerRom, lines[row][col], textLeft + col * CharWidth, textTop + row * CharHeight);
    }

    private static void DrawChar(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, char c, int x, int y)
    {
        int code = c is >= ' ' and <= '~' ? c : '?';
        for (int line = 0; line < CharHeight; line++)
        {
            int py = y + line;
            if (py < 0 || py >= frame.Height) continue;
            byte bits = lowerRom[FontAddress + code * 8 + line];
            for (int bit = 0; bit < 8; bit++)
            {
                if ((bits & 0x80 >> bit) == 0) continue;
                int px = x + bit * 2;
                if (px < 0 || px + 1 >= frame.Width) continue;
                frame.Pixels[py * frame.Width + px] = frame.Pixels[py * frame.Width + px + 1] = Ink;
            }
        }
    }
}
