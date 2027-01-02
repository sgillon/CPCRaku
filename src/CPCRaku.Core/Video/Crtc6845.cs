namespace CPCRaku.Core.Video;

/// <summary>
/// The 6845 CRT controller, clocked once per character (1 µs). It produces the
/// memory address (MA) and raster address (RA) of each character, the display
/// enable, and the horizontal and vertical syncs.
/// </summary>
/// <remarks>
/// <para>One CRTC type for now: type 0 (HD6845S), following the Amstrad CPC
/// CRTC Compendium (Longshot, Logon System). Sync widths come from R3, with a
/// vertical width of 0 meaning 16 lines, and only R12 to R17 read back.</para>
/// <para>The counters compare for equality, as the chip does, so a register
/// moved below its counter makes the counter run on and wrap. What matters to
/// split screens ("ruptures") is when each comparison is made, as programs
/// time their register writes to the microsecond:</para>
/// <list type="bullet">
/// <item>Whether a character is the last of its line (C0 = R0) is settled as
/// the character starts. Writing R0 during it is too late.</item>
/// <item>Whether a line is the last of the frame (C9 = R9 and C4 = R4) is
/// settled while C0 is 0 or 1. Writing R4 or R9 later in the line changes
/// nothing; changing them at C0 = 1 so it no longer holds starts the vertical
/// adjust instead.</item>
/// <item>The vertical adjust follows a last line if R5 is above 0 by the end
/// of C0 = 2. In it C9 keeps counting (on type 0 it serves as the adjust
/// counter), and the frame ends after the line where C9 + 1 = R5.</item>
/// <item>VSYNC starts when C4 comes to equal R7: at a new row, or when R7 is
/// written with C4's value while C0 is 2 or more. It doesn't start again
/// while the two stay equal, nor during a VSYNC.</item>
/// </list>
/// <para>Per-type differences are on the roadmap's "Later" list.</para>
/// </remarks>
public sealed class Crtc6845
{
    /// <summary>The bits each register keeps (type 0).</summary>
    private static readonly byte[] WriteMasks =
        [0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x1F, 0x7F, 0x7F, 0xF3, 0x1F, 0x7F, 0x1F, 0x3F, 0xFF, 0x3F, 0xFF, 0x3F, 0xFF];

    private readonly byte[] _r = new byte[18];
    private int _selected;

    private int _hcc;            // C0: the character counter
    private int _vlc;            // C9: the line counter within a character row (and the adjust counter)
    private int _vcc;            // C4: the character row counter
    private bool _lineEnds;      // this character is the line's last (C0 was R0 as it started)
    private bool _lastLineAtStart, _lastLine;   // this line is the frame's last (C9 = R9 and C4 = R4)
    private bool _adjustChecked; // the R5 test of this line is done
    private bool _inAdjust;      // in the R5 vertical adjust lines at the end of the frame
    private bool _vsyncMatch;    // C4 = R7 when last compared
    private int _rowStart;       // MA at the start of the current character row
    private bool _hDisplay, _vDisplay;
    private int _hsyncCount, _vsyncCount;

    public Crtc6845() => Reset();

    /// <summary>Raised when HSYNC starts.</summary>
    public event Action? HsyncStarted;

    /// <summary>Raised when HSYNC ends (the gate array counts these for its interrupts).</summary>
    public event Action? HsyncEnded;

    /// <summary>Raised when VSYNC starts.</summary>
    public event Action? VsyncStarted;

    public int MemoryAddress { get; private set; }
    public int RasterAddress => _vlc;
    public bool DisplayEnabled => _hDisplay && _vDisplay;
    public bool Hsync { get; private set; }
    public bool Vsync { get; private set; }

    public int HorizontalCount => _hcc;
    public int RowCount => _vcc;
    public bool InAdjust => _inAdjust;
    public int SelectedRegister => _selected;

    public byte Register(int index) => _r[index];

    public void Reset()
    {
        Array.Clear(_r);
        _selected = 0;
        _hcc = _vlc = _vcc = _rowStart = 0;
        _lineEnds = _lastLineAtStart = _lastLine = _adjustChecked = _inAdjust = _vsyncMatch = false;
        _hDisplay = _vDisplay = true;
        _hsyncCount = _vsyncCount = 0;
        Hsync = Vsync = false;
        MemoryAddress = 0;
    }

    public void Select(byte value) => _selected = value & 0x1F;

    public void Write(byte value)
    {
        if (_selected >= WriteMasks.Length) return;
        _r[_selected] = (byte)(value & WriteMasks[_selected]);
        // R7 written with C4's value starts VSYNC mid-line, unless C0 is 0 or 1
        // (then it's blocked until C4 or R7 changes).
        if (_selected == 7) CompareVsync(blocked: _hcc < 2);
    }

    /// <summary>Type 0 reads back R12 to R17 only; the rest read as 0.</summary>
    public byte Read() => _selected is >= 12 and <= 17 ? _r[_selected] : (byte)0;

    private int HsyncWidth => _r[3] & 0x0F;
    private int VsyncWidth => (_r[3] >> 4) is 0 ? 16 : _r[3] >> 4;
    private bool AtFrameEnd => _vlc == _r[9] && _vcc == _r[4];

    /// <summary>Moves on one character.</summary>
    public void Tick()
    {
        if (_lineEnds)
        {
            if (!_adjustChecked) CheckAdjust();   // a line too short to reach C0 = 3
            _hcc = 0;
            EndLine();
        }
        else
        {
            _hcc = (_hcc + 1) & 0xFF;
        }
        _lineEnds = _hcc == _r[0];

        // The tests made in the line's first characters, after any write in
        // the character before.
        switch (_hcc)
        {
            case 1:
                if (!_inAdjust) _lastLineAtStart = _lastLine = AtFrameEnd;
                break;
            case 2:
                if (!_inAdjust)
                {
                    bool atEnd = AtFrameEnd;
                    // Changed at C0 = 1 so the last line no longer holds: the
                    // line becomes the first adjust line.
                    if (_lastLineAtStart && !atEnd) StartAdjust();
                    else _lastLine = atEnd;
                }
                break;
            case 3:
                CheckAdjust();
                break;
        }

        MemoryAddress = (_rowStart + _hcc) & 0x3FFF;

        if (_hcc == 0) _hDisplay = true;
        if (_hcc == _r[1]) _hDisplay = false;

        if (Hsync && ++_hsyncCount >= HsyncWidth)
        {
            Hsync = false;
            HsyncEnded?.Invoke();
        }
        if (!Hsync && _hcc == _r[2] && HsyncWidth != 0)
        {
            Hsync = true;
            _hsyncCount = 0;
            HsyncStarted?.Invoke();
        }
    }

    /// <summary>The last line of the frame gets the adjust lines after it if R5 is above 0 by now.</summary>
    private void CheckAdjust()
    {
        _adjustChecked = true;
        if (_lastLine && !_inAdjust && _r[5] > 0) StartAdjust();
    }

    private void StartAdjust()
    {
        _inAdjust = true;
        _lastLine = false;
    }

    private void EndLine()
    {
        if (Vsync && ++_vsyncCount >= VsyncWidth) Vsync = false;

        int row = _vcc;
        bool newFrame = false;
        if (_inAdjust)
        {
            // C9 counts on through the adjust lines; only on the frame's
            // last line itself does it go back to 0, with C4 stepping past R4.
            if (AtFrameEnd)
            {
                _vlc = 0;
                _vcc = (_vcc + 1) & 0x7F;
                _rowStart = (_rowStart + _r[1]) & 0x3FFF;
            }
            else
            {
                if (_vlc == _r[9]) _rowStart = (_rowStart + _r[1]) & 0x3FFF;
                _vlc = (_vlc + 1) & 0x1F;
            }
            if (_vlc == _r[5]) newFrame = true;
        }
        else if (_lastLine)
        {
            newFrame = true;
        }
        else if (_vlc == _r[9])
        {
            _vlc = 0;
            _vcc = (_vcc + 1) & 0x7F;
            _rowStart = (_rowStart + _r[1]) & 0x3FFF;
        }
        else
        {
            _vlc = (_vlc + 1) & 0x1F;
        }

        if (newFrame) NewFrame();
        _lastLineAtStart = _lastLine = _adjustChecked = false;

        if (!newFrame && _vcc == row) return;
        if (_vcc == _r[6]) _vDisplay = false;
        CompareVsync(blocked: false);
    }

    private void NewFrame()
    {
        _inAdjust = false;
        _vlc = 0;
        _vcc = 0;
        _rowStart = (_r[12] << 8 | _r[13]) & 0x3FFF;
        _vDisplay = true;
    }

    /// <summary>The registers and the counters, so the picture carries on from the same place in the frame.</summary>
    internal void SaveState(State.StateWriter w)
    {
        w.WriteBlock(_r);
        w.Write(_selected);
        w.Write(_hcc);
        w.Write(_vlc);
        w.Write(_vcc);
        w.Write(_lineEnds);
        w.Write(_lastLineAtStart);
        w.Write(_lastLine);
        w.Write(_adjustChecked);
        w.Write(_inAdjust);
        w.Write(_vsyncMatch);
        w.Write(_rowStart);
        w.Write(_hDisplay);
        w.Write(_vDisplay);
        w.Write(_hsyncCount);
        w.Write(_vsyncCount);
        w.Write(MemoryAddress);
        w.Write(Hsync);
        w.Write(Vsync);
    }

    internal void LoadState(State.StateReader r)
    {
        r.ReadBlockInto(_r);
        _selected = r.ReadInt(0, 0x1F);
        _hcc = r.ReadInt(0, 0xFF);
        _vlc = r.ReadInt(0, 0x1F);
        _vcc = r.ReadInt(0, 0x7F);
        _lineEnds = r.ReadBoolean();
        _lastLineAtStart = r.ReadBoolean();
        _lastLine = r.ReadBoolean();
        _adjustChecked = r.ReadBoolean();
        _inAdjust = r.ReadBoolean();
        _vsyncMatch = r.ReadBoolean();
        _rowStart = r.ReadInt(0, 0x3FFF);
        _hDisplay = r.ReadBoolean();
        _vDisplay = r.ReadBoolean();
        _hsyncCount = r.ReadInt32();
        _vsyncCount = r.ReadInt32();
        MemoryAddress = r.ReadInt(0, 0x3FFF);
        Hsync = r.ReadBoolean();
        Vsync = r.ReadBoolean();
    }

    /// <summary>Starts VSYNC if C4 has just come to equal R7.</summary>
    private void CompareVsync(bool blocked)
    {
        bool match = _vcc == _r[7];
        if (match && !_vsyncMatch && !Vsync && !blocked)
        {
            Vsync = true;
            _vsyncCount = _hcc == 0 ? 0 : -1;   // started mid-line: its lines count from the next
            VsyncStarted?.Invoke();
        }
        _vsyncMatch = match;
    }
}
