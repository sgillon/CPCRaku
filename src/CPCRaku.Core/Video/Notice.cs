namespace CPCRaku.Core.Video;

/// <summary>
/// A message for the player, drawn over the picture in a box along the
/// bottom, in the CPC's own font (see <see cref="CpcFont"/>).
/// </summary>
/// <remarks>
/// Characters are drawn as MODE 1 draws them: each font pixel is two picture
/// pixels wide and one high (the window doubles the rows), so 48 fit across.
/// </remarks>
public static class Notice
{
    /// <summary>Characters per line inside the box.</summary>
    public const int Columns = 44;

    private const int CharWidth = Screen.PixelsPerCharacter, CharHeight = CpcFont.Height;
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
    public static void Draw(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, string text) =>
        DrawBox(frame, lowerRom, Wrap(text), top: null);

    /// <summary>Draws the text in a box of the same kind in the middle of the frame (as "Paused" is), a line for each \n.</summary>
    public static void DrawCentred(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, string text)
    {
        var lines = text.Split('\n').ToList();
        DrawBox(frame, lowerRom, lines, top: (frame.Height - lines.Count * CharHeight) / 2 - Padding - Border);
    }

    /// <param name="top">The box's top row; null to sit it along the bottom.</param>
    private static void DrawBox(FrameBuffer frame, ReadOnlySpan<byte> lowerRom, List<string> lines, int? top)
    {
        int columns = lines.Max(l => l.Length);
        int width = columns * CharWidth + 2 * (Padding * 2 + Border);
        int height = lines.Count * CharHeight + 2 * (Padding + Border);
        int left = (frame.Width - width) / 2, y = top ?? frame.Height - BottomMargin - height;

        frame.FillRect(left, y, width, height, Edge);
        frame.FillRect(left + Border * 2, y + Border, width - Border * 4, height - Border * 2, Paper);
        int textLeft = left + Border * 2 + Padding * 2, textTop = y + Border + Padding;
        for (int row = 0; row < lines.Count; row++)
            CpcFont.Draw(frame, lowerRom, lines[row], textLeft, textTop + row * CharHeight, Ink, scale: 2);
    }
}
