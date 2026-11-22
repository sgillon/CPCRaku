namespace CPCRaku.Core.Video;

/// <summary>
/// The 6845 CRT controller, clocked once per character (1 µs). It produces the
/// memory address (MA) and raster address (RA) of each character, the display
/// enable, and the horizontal and vertical syncs.
/// </summary>
/// <remarks>
/// One CRTC type for now, modelled on type 0 (HD6845S): sync widths come from
/// R3, with a vertical width of 0 meaning 16 lines, and only R12 to R17 read
/// back. The counters compare for equality, as the chip does, so a register
/// moved below its counter makes the counter run on and wrap. Per-type
/// differences are on the roadmap's "Later" list.
/// </remarks>
public sealed class Crtc6845
{
    /// <summary>The bits each register keeps (type 0).</summary>
    private static readonly byte[] WriteMasks =
        [0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x1F, 0x7F, 0x7F, 0xF3, 0x1F, 0x7F, 0x1F, 0x3F, 0xFF, 0x3F, 0xFF, 0x3F, 0xFF];

    private readonly byte[] _r = new byte[18];
    private int _selected;

    private int _hcc;            // horizontal character counter
    private int _vlc;            // raster (line) counter within a character row
    private int _vcc;            // character row counter
    private bool _inAdjust;      // in the R5 vertical adjust lines at the end of the frame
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
    public int SelectedRegister => _selected;

    public byte Register(int index) => _r[index];

    public void Reset()
    {
        Array.Clear(_r);
        _selected = 0;
        _hcc = _vlc = _vcc = _rowStart = 0;
        _inAdjust = false;
        _hDisplay = _vDisplay = true;
        _hsyncCount = _vsyncCount = 0;
        Hsync = Vsync = false;
        MemoryAddress = 0;
    }

    public void Select(byte value) => _selected = value & 0x1F;

    public void Write(byte value)
    {
        if (_selected < WriteMasks.Length) _r[_selected] = (byte)(value & WriteMasks[_selected]);
    }

    /// <summary>Type 0 reads back R12 to R17 only; the rest read as 0.</summary>
    public byte Read() => _selected is >= 12 and <= 17 ? _r[_selected] : (byte)0;

    private int HsyncWidth => _r[3] & 0x0F;
    private int VsyncWidth => (_r[3] >> 4) is 0 ? 16 : _r[3] >> 4;

    /// <summary>Moves on one character.</summary>
    public void Tick()
    {
        if (_hcc == _r[0])
        {
            _hcc = 0;
            NewLine();
        }
        else
        {
            _hcc = (_hcc + 1) & 0xFF;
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

    private void NewLine()
    {
        if (Vsync && ++_vsyncCount >= VsyncWidth) Vsync = false;

        bool newRow = false;
        if (_inAdjust)
        {
            _vlc = (_vlc + 1) & 0x1F;
            if (_vlc >= _r[5]) NewFrame();
            else return;
            newRow = true;
        }
        else if (_vlc == _r[9])
        {
            _vlc = 0;
            _rowStart = (_rowStart + _r[1]) & 0x3FFF;
            if (_vcc == _r[4])
            {
                if (_r[5] == 0) NewFrame();
                else
                {
                    _inAdjust = true;
                    _vcc = (_vcc + 1) & 0x7F;
                }
            }
            else
            {
                _vcc = (_vcc + 1) & 0x7F;
            }
            newRow = true;
        }
        else
        {
            _vlc = (_vlc + 1) & 0x1F;
        }

        if (!newRow) return;
        if (_vcc == _r[6]) _vDisplay = false;
        if (_vcc == _r[7] && !Vsync)
        {
            Vsync = true;
            _vsyncCount = 0;
            VsyncStarted?.Invoke();
        }
    }

    private void NewFrame()
    {
        _inAdjust = false;
        _vlc = 0;
        _vcc = 0;
        _rowStart = (_r[12] << 8 | _r[13]) & 0x3FFF;
        _vDisplay = true;
    }
}
