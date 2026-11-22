namespace CPCRaku.Core.Video;

/// <summary>
/// A diagnostic picture for checking the front end before any emulation exists:
/// the CPC's 27 colours as three rows of nine bars (firmware colours 0 to 8,
/// 9 to 17 and 18 to 26, so each row has one green level), and a marker that
/// moves each frame, so a stalled or stuttering display is easy to spot.
/// </summary>
public static class TestPattern
{
    public const int Columns = 9, Rows = 3;
    public const int MarkerSize = 16;

    /// <summary>Draws the pattern for the given frame number.</summary>
    public static void Draw(FrameBuffer frame, long frameNumber)
    {
        int stripHeight = MarkerSize * 2;
        int barsHeight = frame.Height - stripHeight;
        for (int row = 0; row < Rows; row++)
        {
            int y = row * barsHeight / Rows;
            int height = (row + 1) * barsHeight / Rows - y;
            for (int column = 0; column < Columns; column++)
            {
                int x = column * frame.Width / Columns;
                int width = (column + 1) * frame.Width / Columns - x;
                frame.FillRect(x, y, width, height, CpcPalette.Firmware[row * Columns + column]);
            }
        }

        // A grey strip along the bottom with a marker sweeping across it.
        int stripY = frame.Height - stripHeight;
        frame.FillRect(0, stripY, frame.Width, stripHeight, CpcPalette.Firmware[13]);
        int travel = frame.Width - MarkerSize;
        int markerX = (int)(frameNumber * 4 % (travel * 2L));
        if (markerX > travel) markerX = travel * 2 - markerX; // bounce back
        frame.FillRect(markerX, stripY + MarkerSize / 2, MarkerSize, MarkerSize, CpcPalette.Firmware[26]);
    }
}
