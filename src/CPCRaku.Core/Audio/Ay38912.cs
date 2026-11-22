namespace CPCRaku.Core.Audio;

/// <summary>
/// The AY-3-8912 sound chip, reached through the PPI. For now only its
/// registers: enough for the keyboard, which is read through its I/O port
/// (register 14). Sound arrives in v0.2.
/// </summary>
public sealed class Ay38912
{
    /// <summary>The bits each register keeps.</summary>
    private static readonly byte[] Masks =
        [0xFF, 0x0F, 0xFF, 0x0F, 0xFF, 0x0F, 0x1F, 0xFF, 0x1F, 0x1F, 0x1F, 0xFF, 0xFF, 0x0F, 0xFF, 0xFF];

    private readonly byte[] _r = new byte[16];

    /// <summary>Reads the I/O port: the CPC wires it to the keyboard row the PPI has selected.</summary>
    public Func<byte> ReadPortA { get; set; } = () => 0xFF;

    public int SelectedRegister { get; private set; }

    public byte Register(int index) => _r[index];

    public void Reset()
    {
        Array.Clear(_r);
        SelectedRegister = 0;
    }

    public void Select(byte value)
    {
        // Register numbers above 15 deselect the chip; keep the last valid one.
        if (value < 16) SelectedRegister = value;
    }

    public void Write(byte value) => _r[SelectedRegister] = (byte)(value & Masks[SelectedRegister]);

    public byte Read() => SelectedRegister switch
    {
        // Register 7 bit 6 clear: port A is an input (as the firmware sets it).
        14 => (_r[7] & 0x40) == 0 ? ReadPortA() : _r[14],
        15 => (_r[7] & 0x80) == 0 ? (byte)0xFF : _r[15],
        _ => _r[SelectedRegister],
    };
}
