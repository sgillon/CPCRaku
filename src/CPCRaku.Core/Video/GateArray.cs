using CPCRaku.Core.Memory;

namespace CPCRaku.Core.Video;

/// <summary>
/// The gate array: the pens and their colours, the screen mode, the ROM
/// enables, and the 300 Hz interrupt. (The 6128's RAM configuration shares its
/// port, and is passed through to <see cref="CpcMemory"/>.)
/// </summary>
/// <remarks>
/// <para>The interrupt counter counts the ends of the CRTC's HSYNCs. At 52 it
/// goes back to 0 and raises the interrupt, which stays raised until the CPU
/// accepts it. Accepting it clears the counter's bit 5, so the next one is at
/// least 32 lines away.</para>
/// <para>Two HSYNCs after VSYNC starts, the counter is reset to 0, raising an
/// interrupt first if it had reached 32. That keeps the six interrupts in a
/// fixed place in each frame.</para>
/// </remarks>
public sealed class GateArray
{
    public const int BorderPen = 16;

    private readonly CpcMemory _memory;
    private readonly byte[] _inks = new byte[17];   // hardware colour numbers; 16 is the border
    private int _pen;
    private int _pendingMode;
    private int _vsyncDelay;

    public GateArray(CpcMemory memory)
    {
        _memory = memory;
        Reset();
    }

    /// <summary>The ARGB colour of each pen (16 is the border), kept up to date for drawing.</summary>
    public uint[] InkColours { get; } = new uint[17];

    /// <summary>The screen mode in use (0 to 3). A new mode takes effect at the next HSYNC.</summary>
    public int Mode { get; private set; }

    /// <summary>The interrupt counter (R52), 0 to 51.</summary>
    public int InterruptCounter { get; private set; }

    public bool InterruptPending { get; private set; }

    public byte Ink(int pen) => _inks[pen];

    public void Reset()
    {
        Array.Clear(_inks);
        for (int i = 0; i < InkColours.Length; i++) InkColours[i] = CpcPalette.Hardware[0];
        _pen = 0;
        Mode = _pendingMode = 0;
        InterruptCounter = 0;
        InterruptPending = false;
        _vsyncDelay = 0;
    }

    /// <summary>A write to the gate array's port (&amp;7Fxx). Bits 7 and 6 choose the function.</summary>
    public void Write(byte value)
    {
        switch (value >> 6)
        {
            case 0:
                _pen = (value & 0x10) != 0 ? BorderPen : value & 0x0F;
                break;
            case 1:
                _inks[_pen] = (byte)(value & 0x1F);
                InkColours[_pen] = CpcPalette.Hardware[value & 0x1F];
                break;
            case 2:
                _pendingMode = value & 3;
                _memory.SetRomEnables(lower: (value & 0x04) == 0, upper: (value & 0x08) == 0);
                if ((value & 0x10) != 0)
                {
                    InterruptCounter = 0;
                    InterruptPending = false;
                }
                break;
            case 3:
                _memory.SetRamConfiguration(value & 7);
                break;
        }
    }

    /// <summary>The CPU has accepted the interrupt.</summary>
    public void AcknowledgeInterrupt()
    {
        InterruptPending = false;
        InterruptCounter &= 0x1F;
    }

    public void OnHsyncStarted() => Mode = _pendingMode;

    public void OnHsyncEnded()
    {
        InterruptCounter++;
        if (_vsyncDelay > 0 && --_vsyncDelay == 0)
        {
            if (InterruptCounter >= 32) InterruptPending = true;
            InterruptCounter = 0;
        }
        if (InterruptCounter >= 52)
        {
            InterruptCounter = 0;
            InterruptPending = true;
        }
    }

    public void OnVsyncStarted() => _vsyncDelay = 2;

    internal void SaveState(State.StateWriter w)
    {
        w.WriteBlock(_inks);
        w.Write(_pen);
        w.Write(_pendingMode);
        w.Write(_vsyncDelay);
        w.Write(Mode);
        w.Write(InterruptCounter);
        w.Write(InterruptPending);
    }

    internal void LoadState(State.StateReader r)
    {
        r.ReadBlockInto(_inks);
        for (int pen = 0; pen < _inks.Length; pen++) InkColours[pen] = CpcPalette.Hardware[_inks[pen] & 0x1F];
        _pen = r.ReadInt(0, BorderPen);
        _pendingMode = r.ReadInt(0, 3);
        _vsyncDelay = r.ReadInt32();
        Mode = r.ReadInt(0, 3);
        InterruptCounter = r.ReadInt32();
        InterruptPending = r.ReadBoolean();
    }
}
