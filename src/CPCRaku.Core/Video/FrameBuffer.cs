namespace CPCRaku.Core.Video;

/// <summary>
/// A frame of video as 32-bit pixels (0xAARRGGBB), row by row with no padding.
/// The core draws into this; the front end copies it to the screen.
/// </summary>
public sealed class FrameBuffer
{
    public FrameBuffer(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        Pixels = new uint[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Pixel data, <see cref="Width"/> × <see cref="Height"/>, top row first.</summary>
    public uint[] Pixels { get; }

    /// <summary>Bytes per row, as SDL and image writers expect it.</summary>
    public int Pitch => Width * sizeof(uint);

    public void Fill(uint argb) => Array.Fill(Pixels, argb);

    public void FillRect(int x, int y, int width, int height, uint argb)
    {
        int x0 = Math.Max(x, 0), y0 = Math.Max(y, 0);
        int x1 = Math.Min(x + width, Width), y1 = Math.Min(y + height, Height);
        for (int row = y0; row < y1; row++)
            Pixels.AsSpan(row * Width + x0, Math.Max(x1 - x0, 0)).Fill(argb);
    }
}
