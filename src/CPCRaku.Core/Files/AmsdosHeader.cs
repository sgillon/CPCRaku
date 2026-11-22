namespace CPCRaku.Core.Files;

/// <summary>
/// The 128-byte header AMSDOS puts at the start of BASIC and binary files.
/// ASCII files have none.
/// </summary>
/// <remarks>See docs/developer/file-layer.md.</remarks>
public static class AmsdosHeader
{
    public const int Size = 128;

    /// <summary>How much of the header AMSDOS keeps in memory for an open file, and hands to the caller.</summary>
    public const int MemorySize = 0x45;

    public const byte TypeBasic = 0x00, TypeProtectedBasic = 0x01, TypeBinary = 0x02, TypeAscii = 0x16;

    // Offsets.
    public const int User = 0, Name = 1, Extension = 9, Type = 18, DataLength = 19, LoadAddress = 21,
        FirstBlock = 23, LogicalLength = 24, EntryAddress = 26, RealLength = 64, Checksum = 67;

    /// <summary>True if the bytes start with a header: the sum of bytes 0 to 66 is stored at 67.</summary>
    public static bool IsPresent(ReadOnlySpan<byte> file) =>
        file.Length >= Size && Sum(file) == (file[Checksum] | file[Checksum + 1] << 8);

    /// <summary>True for the ASCII type, which AMSDOS saves without a header.</summary>
    public static bool IsAscii(byte type) => ((type >> 1) & 7) == 3;

    public static int Word(ReadOnlySpan<byte> header, int offset) => header[offset] | header[offset + 1] << 8;

    /// <summary>The file's length in bytes, from the 24-bit field at 64.</summary>
    public static int Length(ReadOnlySpan<byte> header) =>
        header[RealLength] | header[RealLength + 1] << 8 | header[RealLength + 2] << 16;

    /// <summary>A header as AMSDOS writes it, checksum included.</summary>
    public static byte[] Create(int user, string name, string extension, byte type, int loadAddress, int length, int entryAddress)
    {
        var header = new byte[Size];
        header[User] = (byte)user;
        WriteName(header, name, extension);
        header[Type] = type;
        SetWord(header, DataLength, length);
        SetWord(header, LoadAddress, loadAddress);
        header[FirstBlock] = 0xFF;
        SetWord(header, LogicalLength, length);
        SetWord(header, EntryAddress, entryAddress);
        header[RealLength] = (byte)length;
        header[RealLength + 1] = (byte)(length >> 8);
        header[RealLength + 2] = (byte)(length >> 16);
        SetWord(header, Checksum, Sum(header));
        return header;
    }

    /// <summary>
    /// The header AMSDOS makes up for a file without one: the ASCII type, the
    /// buffer as the load address, and no length.
    /// </summary>
    public static byte[] Fake(int user, string name, string extension, int bufferAddress)
    {
        var header = new byte[Size];
        header[User] = (byte)user;
        WriteName(header, name, extension);
        header[Type] = TypeAscii;
        SetWord(header, LoadAddress, bufferAddress);
        header[FirstBlock] = 0xFF;
        return header;
    }

    private static void WriteName(byte[] header, string name, string extension)
    {
        for (int i = 0; i < 8; i++) header[Name + i] = (byte)(i < name.Length ? name[i] : ' ');
        for (int i = 0; i < 3; i++) header[Extension + i] = (byte)(i < extension.Length ? extension[i] : ' ');
    }

    private static void SetWord(byte[] header, int offset, int value)
    {
        header[offset] = (byte)value;
        header[offset + 1] = (byte)(value >> 8);
    }

    private static int Sum(ReadOnlySpan<byte> header)
    {
        int sum = 0;
        for (int i = 0; i < Checksum; i++) sum += header[i];
        return sum & 0xFFFF;
    }
}
