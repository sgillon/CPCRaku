using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CPCRaku.Core.Video;

/// <summary>Writes a <see cref="FrameBuffer"/> as a 24-bit PNG, with no dependencies beyond .NET.</summary>
public static class PngWriter
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <param name="scaleX">Repeat each pixel this many times across.</param>
    /// <param name="scaleY">Repeat each row this many times (2 shows a CPC frame as it looks).</param>
    public static void Write(string path, FrameBuffer frame, int scaleX = 1, int scaleY = 1)
    {
        using var stream = File.Create(path);
        Write(stream, frame, scaleX, scaleY);
    }

    public static void Write(Stream stream, FrameBuffer frame, int scaleX = 1, int scaleY = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scaleX, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(scaleY, 1);
        int width = frame.Width * scaleX, height = frame.Height * scaleY;

        stream.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;    // bits per channel
        header[9] = 2;    // colour type: RGB
        // compression, filter and interlace methods are all 0
        WriteChunk(stream, "IHDR", header);

        // Each row: filter type 0 (none), then RGB triples.
        var raw = new byte[height * (1 + width * 3)];
        int offset = 0;
        for (int y = 0; y < height; y++)
        {
            raw[offset++] = 0;
            var source = frame.Pixels.AsSpan((y / scaleY) * frame.Width, frame.Width);
            foreach (uint argb in source)
            {
                for (int i = 0; i < scaleX; i++)
                {
                    raw[offset++] = (byte)(argb >> 16);
                    raw[offset++] = (byte)(argb >> 8);
                    raw[offset++] = (byte)argb;
                }
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw);
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", []);
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);

        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        uint crc = Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        stream.Write(buffer);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
