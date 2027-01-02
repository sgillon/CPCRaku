using CPCRaku.Core.Audio;

namespace CPCRaku.Core.Io;

/// <summary>
/// The 8255 PPI, in mode 0 as the CPC uses it.
/// Port A is the AY-3-8912's data bus. Port B reads VSYNC, the
/// manufacturer and refresh links, and the cassette input. Port C selects the
/// keyboard row and drives the AY's bus control, the cassette motor and the
/// cassette output.
/// </summary>
public sealed class Ppi8255
{
    /// <summary>
    /// Port B's fixed bits: manufacturer links 1 to 3 all set (Amstrad), the
    /// 50 Hz link set, nothing on the expansion port, the printer not ready.
    /// </summary>
    private const byte PortBFixed = 0x7E;

    private readonly Ay38912 _ay;
    private readonly Func<bool> _vsync;
    private byte _control;
    private byte _portA, _portC;

    public Ppi8255(Ay38912 ay, Func<bool> vsync)
    {
        _ay = ay;
        _vsync = vsync;
        Reset();
    }

    /// <summary>The keyboard row selected by port C (0 to 15; rows 10 to 15 have no keys).</summary>
    public int KeyboardRow => _portC & 0x0F;

    public bool CassetteMotor => (_portC & 0x10) != 0;

    /// <summary>
    /// How many times the cassette output (port C bit 5) has changed: software
    /// writing to tape itself toggles it about two thousand times a second.
    /// </summary>
    public long CassetteOutChanges { get; private set; }

    /// <summary>The cassette input (port B bit 7). Tape arrives in v0.5.</summary>
    public bool CassetteIn { get; set; }

    private bool PortAInput => (_control & 0x10) != 0;

    /// <summary>The ports and control word in a line, for a state dump.</summary>
    internal string Describe() => $"port A {_portA:X2}, port C {_portC:X2}, control {_control:X2}";

    public void Reset()
    {
        _control = 0x9B;    // all ports inputs
        _portA = _portC = 0;
    }

    public byte Read(int port) => port switch
    {
        0 => PortAInput ? ReadAy() : _portA,
        1 => (byte)((CassetteIn ? 0x80 : 0) | PortBFixed | (_vsync() ? 1 : 0)),
        2 => _portC,
        _ => 0xFF,
    };

    public void Write(int port, byte value)
    {
        byte before = _portC;
        WritePort(port, value);
        if (((before ^ _portC) & 0x20) != 0) CassetteOutChanges++;
    }

    private void WritePort(int port, byte value)
    {
        switch (port)
        {
            case 0:
                _portA = value;
                DriveAy();
                break;
            case 2:
                _portC = value;
                DriveAy();
                break;
            case 3 when (value & 0x80) != 0:
                // Mode set: every output is cleared.
                _control = value;
                _portA = _portC = 0;
                DriveAy();
                break;
            case 3:
                // Bit set/reset on port C: bits 1 to 3 pick the bit, bit 0 the value.
                int bit = (value >> 1) & 7;
                _portC = (byte)((value & 1) != 0 ? _portC | 1 << bit : _portC & ~(1 << bit));
                DriveAy();
                break;
        }
    }

    internal void SaveState(State.StateWriter w)
    {
        w.Write(_control);
        w.Write(_portA);
        w.Write(_portC);
        w.Write(CassetteOutChanges);
        w.Write(CassetteIn);
    }

    /// <summary>Puts the ports back as they were, without driving the AY (its own state is loaded separately).</summary>
    internal void LoadState(State.StateReader r)
    {
        _control = r.ReadByte();
        _portA = r.ReadByte();
        _portC = r.ReadByte();
        CassetteOutChanges = r.ReadInt64();
        CassetteIn = r.ReadBoolean();
    }

    /// <summary>Port C bits 7 and 6 (BDIR, BC1): 00 inactive, 01 read, 10 write, 11 select a register.</summary>
    private void DriveAy()
    {
        switch (_portC >> 6)
        {
            case 2 when !PortAInput: _ay.Write(_portA); break;
            case 3 when !PortAInput: _ay.Select(_portA); break;
        }
    }

    private byte ReadAy() => _portC >> 6 == 1 ? _ay.Read() : (byte)0xFF;
}
