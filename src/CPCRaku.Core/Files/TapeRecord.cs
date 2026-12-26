using CPCRaku.Core.Media;

namespace CPCRaku.Core.Files;

/// <summary>
/// Records in the firmware's tape format, as CAS READ reads them: a sync
/// byte, then the data in 256-byte segments, each followed by its CRC, then
/// a trailer.
/// </summary>
/// <remarks>
/// A block counts as a firmware record by decoding, not by its length: the
/// Speedlock tapes' first blocks are a byte longer than standard, but their
/// segments' CRCs are good and the firmware reads them. See
/// docs/developer/tapes.md.
/// </remarks>
public static class TapeRecord
{
    /// <summary>The sync byte of a file's header records.</summary>
    public const byte HeaderSync = 0x2C;

    /// <summary>The sync byte of a file's data records.</summary>
    public const byte DataSync = 0x16;

    public const int SegmentSize = 256;
    private const int StoredSegmentSize = SegmentSize + 2;

    /// <summary>
    /// The first <paramref name="length"/> bytes of the record in the block,
    /// if it's a firmware record with this sync byte, long enough, with good
    /// CRCs; otherwise null.
    /// </summary>
    public static byte[]? Read(TapeBlock block, byte sync, int length)
    {
        if (block.Kind != TapeBlockKind.Data || block.Data.Length == 0 || block.Data[0] != sync) return null;
        if (!IsFirmwareSpeed(block)) return null;
        int segments = Math.Max(1, (length + SegmentSize - 1) / SegmentSize);
        if (block.Data.Length < 1 + segments * StoredSegmentSize) return null;

        var result = new byte[length];
        for (int s = 0; s < segments; s++)
        {
            var segment = block.Data.AsSpan(1 + s * StoredSegmentSize, SegmentSize);
            int stored = block.Data[1 + s * StoredSegmentSize + SegmentSize] << 8 | block.Data[2 + s * StoredSegmentSize + SegmentSize];
            if (Crc(segment) != stored) return null;
            int count = Math.Min(SegmentSize, length - s * SegmentSize);
            if (count > 0) segment[..count].CopyTo(result.AsSpan(s * SegmentSize));
        }
        return result;
    }

    /// <summary>The trailer the firmware writes after a record's last segment.</summary>
    private const int TrailerBytes = 4;

    /// <summary>
    /// A record as the firmware writes it, as a data block holds it: the sync
    /// byte, the data in 256-byte segments (the last padded with zeros), each
    /// followed by its CRC, then four &amp;FF bytes.
    /// </summary>
    public static byte[] Write(byte sync, ReadOnlySpan<byte> data)
    {
        int segments = Math.Max(1, (data.Length + SegmentSize - 1) / SegmentSize);
        var record = new byte[1 + segments * StoredSegmentSize + TrailerBytes];
        record[0] = sync;
        for (int s = 0; s < segments; s++)
        {
            var segment = record.AsSpan(1 + s * StoredSegmentSize, SegmentSize);
            int count = Math.Min(SegmentSize, data.Length - s * SegmentSize);
            if (count > 0) data.Slice(s * SegmentSize, count).CopyTo(segment);
            int crc = Crc(segment);
            record[1 + s * StoredSegmentSize + SegmentSize] = (byte)(crc >> 8);
            record[2 + s * StoredSegmentSize + SegmentSize] = (byte)crc;
        }
        record.AsSpan(record.Length - TrailerBytes).Fill(0xFF);
        return record;
    }

    /// <summary>The number of whole segments the block holds, if it's a firmware record with good CRCs.</summary>
    public static int Segments(TapeBlock block)
    {
        if (block.Kind != TapeBlockKind.Data || block.Data.Length == 0 || !IsFirmwareSpeed(block)) return 0;
        int segments = (block.Data.Length - 1) / StoredSegmentSize;
        for (int s = 0; s < segments; s++)
        {
            var segment = block.Data.AsSpan(1 + s * StoredSegmentSize, SegmentSize);
            int stored = block.Data[1 + s * StoredSegmentSize + SegmentSize] << 8 | block.Data[2 + s * StoredSegmentSize + SegmentSize];
            if (Crc(segment) != stored) return s;
        }
        return segments;
    }

    /// <summary>The firmware writes a one as a pulse twice as long as a zero's; it reads anything near that.</summary>
    private static bool IsFirmwareSpeed(TapeBlock block) =>
        block.ZeroPulse > 0 && block.OnePulse * 2 >= block.ZeroPulse * 3 && block.OnePulse * 2 <= block.ZeroPulse * 5;

    /// <summary>The firmware's CRC: CCITT (polynomial &amp;1021), starting at &amp;FFFF, stored inverted, high byte first.</summary>
    public static int Crc(ReadOnlySpan<byte> data)
    {
        int crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b << 8;
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : (crc << 1) & 0xFFFF;
        }
        return crc ^ 0xFFFF;
    }
}
