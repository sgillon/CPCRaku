using CPCRaku.Core.Memory;

namespace CPCRaku.Core.Video;

/// <summary>
/// The monitor: follows the CRTC's syncs like a real one, and draws each
/// character the gate array puts out into the visible window of the frame.
/// </summary>
/// <remarks>
/// <para>The beam moves one character (1 µs, 16 pixels across) a tick. HSYNC
/// sends it back to the left and down a line; VSYNC sends it back to the top
/// and completes a frame. Without syncs (a program can stop them) it free-runs,
/// as a monitor would, so the picture never stops.</para>
/// <para>The frame is 48 characters by 270 lines, framed as WinAPE frames it:
/// the firmware's 40 × 25 screen with 4 characters of border each side, 41
/// lines above and 29 below. Pixels
/// are mode 2 pixels (16 to a character), and each line is one row. Shown as
/// it would look, each row is doubled (see <see cref="DisplayHeight"/>).</para>
/// </remarks>
public sealed class Screen
{
    public const int Columns = 48;
    public const int PixelsPerCharacter = 16;
    public const int Width = Columns * PixelsPerCharacter;    // 768
    public const int Height = 270;
    public const int DisplayHeight = Height * 2;              // 540, rows doubled

    /// <summary>
    /// Where the window starts, in characters after HSYNC starts and lines
    /// after VSYNC starts. With the firmware's CRTC settings (HSYNC at character
    /// 46 of 64, VSYNC at row 30 of 39) this matches WinAPE's picture of the
    /// 6128 boot screen line for line.
    /// </summary>
    private const int WindowLeft = 14, WindowTop = 31;

    /// <summary>A monitor gives up waiting for a sync after this long.</summary>
    private const int MaxLineLength = 80, MaxLines = 340;

    private const uint Blank = 0xFF000000;

    /// <summary>For each mode and screen byte, the pen of each of the byte's 8 mode 2 pixel positions.</summary>
    private static readonly byte[][] PenTables = BuildPenTables();

    private readonly CpcMemory _memory;
    private readonly GateArray _gateArray;
    private readonly Crtc6845 _crtc;
    private int _beamX, _beamY;

    public Screen(CpcMemory memory, GateArray gateArray, Crtc6845 crtc)
    {
        _memory = memory;
        _gateArray = gateArray;
        _crtc = crtc;
        crtc.HsyncStarted += OnHsync;
        crtc.VsyncStarted += OnVsync;
    }

    /// <summary>The picture, drawn as the beam goes.</summary>
    public FrameBuffer Frame { get; } = new(Width, Height);

    /// <summary>Counts completed frames (each VSYNC, or the monitor giving up waiting for one).</summary>
    public long FramesCompleted { get; private set; }

    /// <summary>Draws the current character, then moves the beam on.</summary>
    public void Tick()
    {
        int x = _beamX - WindowLeft, y = _beamY - WindowTop;
        if ((uint)x < Columns && (uint)y < Height) Draw(Frame.Pixels.AsSpan(y * Width + x * PixelsPerCharacter, PixelsPerCharacter));

        if (++_beamX >= MaxLineLength) NewLine();
    }

    private void Draw(Span<uint> pixels)
    {
        if (_crtc.Hsync || _crtc.Vsync)
        {
            pixels.Fill(Blank);
            return;
        }
        var inks = _gateArray.InkColours;
        if (!_crtc.DisplayEnabled)
        {
            pixels.Fill(inks[GateArray.BorderPen]);
            return;
        }

        // Screen address: MA13-12 pick the 16K bank, RA2-0 the line within the
        // character row, MA9-0 the character, and bit 0 which of its two bytes.
        int ma = _crtc.MemoryAddress;
        int address = (ma & 0x3000) << 2 | (_crtc.RasterAddress & 7) << 11 | (ma & 0x3FF) << 1;
        var pens = PenTables[_gateArray.Mode];
        int first = _memory.VideoRead(address) * 8, second = _memory.VideoRead(address | 1) * 8;
        for (int i = 0; i < 8; i++)
        {
            pixels[i] = inks[pens[first + i]];
            pixels[8 + i] = inks[pens[second + i]];
        }
    }

    private void OnHsync() => NewLine();

    private void NewLine()
    {
        _beamX = 0;
        if (++_beamY >= MaxLines) NewFrame();
    }

    private void OnVsync() => NewFrame();

    private void NewFrame()
    {
        _beamY = 0;
        FramesCompleted++;
    }

    /// <summary>Where the beam is, and the picture so far (parts of it may not be drawn again).</summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_beamX);
        w.Write(_beamY);
        w.Write(FramesCompleted);
        w.WriteAll(Frame.Pixels);
    }

    internal void LoadState(State.StateReader r)
    {
        _beamX = r.ReadInt(0, MaxLineLength);
        _beamY = r.ReadInt(0, MaxLines);
        FramesCompleted = r.ReadInt64();
        r.ReadAllInto(Frame.Pixels);
    }

    private static byte[][] BuildPenTables()
    {
        var tables = new byte[4][];
        for (int mode = 0; mode < 4; mode++)
        {
            var table = tables[mode] = new byte[256 * 8];
            for (int b = 0; b < 256; b++)
            {
                for (int position = 0; position < 8; position++)
                {
                    table[b * 8 + position] = mode switch
                    {
                        // Two pixels a byte, each 4 positions wide. Pixel 0's pen bits
                        // 0 to 3 are byte bits 7, 3, 5, 1; pixel 1's are 6, 2, 4, 0.
                        0 => Mode0Pen(b, position / 4),
                        // Four pixels, each 2 wide: pen bits 0 and 1 are byte bits 7-p and 3-p.
                        1 => (byte)(Bit(b, 7 - position / 2) | Bit(b, 3 - position / 2) << 1),
                        // Eight pixels, one bit each.
                        2 => (byte)Bit(b, 7 - position),
                        // Mode 3: mode 0's layout, but only pens 0 to 3.
                        _ => (byte)(Mode0Pen(b, position / 4) & 3),
                    };
                }
            }
        }
        return tables;
    }

    private static byte Mode0Pen(int b, int pixel) =>
        (byte)(Bit(b, 7 - pixel) | Bit(b, 3 - pixel) << 1 | Bit(b, 5 - pixel) << 2 | Bit(b, 1 - pixel) << 3);

    private static int Bit(int value, int bit) => (value >> bit) & 1;
}
