namespace CPCRaku.Core.Files;

/// <summary>
/// The scrambling AMSDOS applies to protected files (an odd file type, such
/// as protected BASIC, type 1) on disk: each byte is XORed with two tables of
/// 13 and 11 bytes, restarting with every 128-byte record. XOR undoes itself,
/// so the same call scrambles and unscrambles.
/// </summary>
/// <remarks>
/// The tables are in the AMSDOS 0.5 ROM at &amp;128C and &amp;1281. They were
/// found by loading Pirates' protected PICK.BAS through the real AMSDOS and
/// comparing memory with the disk. Tape files aren't scrambled.
/// </remarks>
public static class AmsdosProtection
{
    private static ReadOnlySpan<byte> Table13 => [0xE2, 0x9D, 0xDB, 0x1A, 0x42, 0x29, 0x39, 0xC6, 0xB3, 0xC6, 0x90, 0x45, 0x8A];
    private static ReadOnlySpan<byte> Table11 => [0x49, 0xB1, 0x36, 0xF0, 0x2E, 0x1E, 0x06, 0x2A, 0x28, 0x19, 0xEA];

    /// <summary>True for the file types AMSDOS scrambles: bit 0 set.</summary>
    public static bool IsProtected(byte type) => (type & 1) != 0;

    /// <summary>Scrambles or unscrambles a file's data (the bytes after the header) in place.</summary>
    public static void Apply(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            int j = i & 127;
            data[i] ^= (byte)(Table13[j % 13] ^ Table11[j % 11]);
        }
    }
}
