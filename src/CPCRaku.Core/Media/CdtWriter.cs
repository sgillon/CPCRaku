namespace CPCRaku.Core.Media;

/// <summary>
/// Writes CDT tape images of firmware records, as a CPC saving at its normal
/// speed (1000 baud) would record them, so other emulators can load them too.
/// </summary>
/// <remarks>
/// Each record is a TZX "turbo speed data" block (&amp;11): a pilot tone of
/// 4096 one-bit pulses, a zero bit as the sync, then the record's bytes (sync
/// byte first). A one bit is two pulses of about 667 microseconds, a zero
/// two of half that, as the firmware writes them. See docs/developer/tapes.md.
/// </remarks>
public static class CdtWriter
{
    /// <summary>A zero bit's pulse at 1000 baud, in T-states at 3.5 MHz (333 microseconds).</summary>
    public const int ZeroPulse = 1167;

    /// <summary>A one bit's pulse: twice a zero's.</summary>
    public const int OnePulse = 2 * ZeroPulse;

    /// <summary>The pilot tone's pulses: 2048 one bits.</summary>
    public const int PilotPulses = 4096;

    private const byte TurboDataBlock = 0x11;
    private static readonly byte[] Header = [.. "ZXTape!\x1A"u8, 1, 20];

    /// <summary>A CDT image of the records, in order, each followed by its pause.</summary>
    /// <param name="records">Each record as a data block holds it (see <see cref="Files.TapeRecord.Write"/>), and the silence after it in milliseconds.</param>
    public static byte[] Build(IEnumerable<(byte[] Record, int PauseMs)> records)
    {
        using var image = new MemoryStream();
        image.Write(Header);
        foreach (var (record, pauseMs) in records)
        {
            image.WriteByte(TurboDataBlock);
            WriteU16(image, OnePulse);       // pilot pulse
            WriteU16(image, ZeroPulse);      // sync pulses: a zero bit
            WriteU16(image, ZeroPulse);
            WriteU16(image, ZeroPulse);
            WriteU16(image, OnePulse);
            WriteU16(image, PilotPulses);
            image.WriteByte(8);              // bits used in the last byte
            WriteU16(image, pauseMs);
            image.WriteByte((byte)record.Length);
            image.WriteByte((byte)(record.Length >> 8));
            image.WriteByte((byte)(record.Length >> 16));
            image.Write(record);
        }
        return image.ToArray();
    }

    /// <summary>
    /// A CDT image of one block as the Spectrum ROM's SA-BYTES saves it: the
    /// flag byte, the data, and a checksum (all of them XORed), in a TZX
    /// "standard speed data" block (&amp;10), at the Spectrum's own timing.
    /// </summary>
    public static byte[] BuildSpectrum(byte flag, ReadOnlySpan<byte> data)
    {
        using var image = new MemoryStream();
        image.Write(Header);
        image.WriteByte(StandardDataBlock);
        WriteU16(image, SpectrumPause);
        WriteU16(image, data.Length + 2);
        image.WriteByte(flag);
        byte check = flag;
        foreach (byte b in data) check ^= b;
        image.Write(data);
        image.WriteByte(check);
        return image.ToArray();
    }

    private const byte StandardDataBlock = 0x10;
    private const int SpectrumPause = 1000;

    private static void WriteU16(Stream stream, int value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
    }
}
