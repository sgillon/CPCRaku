using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CPCRaku.Tests;

/// <summary>
/// Reads 8-bit RGB and RGBA PNGs (such as WinArcadia's screenshots) as 0xRRGGBB
/// pixels. Just enough for the screenshot tests: no palettes or interlacing.
/// </summary>
internal static class PngReader
{
    public static (int Width, int Height, uint[] Pixels) Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        int width = 0, height = 0, bytesPerPixel = 0;
        using var idat = new MemoryStream();

        for (int pos = 8; pos < data.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            string type = Encoding.ASCII.GetString(data, pos + 4, 4);
            var body = data.AsSpan(pos + 8, length);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(body);
                height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                if (body[8] != 8 || body[12] != 0) throw new NotSupportedException("Only 8-bit, non-interlaced PNGs.");
                bytesPerPixel = body[9] switch
                {
                    2 => 3,
                    6 => 4,
                    _ => throw new NotSupportedException($"PNG colour type {body[9]} isn't supported."),
                };
            }
            else if (type == "IDAT") idat.Write(body);
            pos += 12 + length;
        }

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        byte[] bytes = raw.ToArray();

        int stride = width * bytesPerPixel;
        var previous = new byte[stride];
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
        {
            int filter = bytes[y * (stride + 1)];
            var line = bytes.AsSpan(y * (stride + 1) + 1, stride);
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bytesPerPixel ? line[x - bytesPerPixel] : 0;
                int b = previous[x];
                int c = x >= bytesPerPixel ? previous[x - bytesPerPixel] : 0;
                line[x] = (byte)(line[x] + filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"Unknown PNG filter {filter}."),
                });
            }
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = (uint)(line[x * bytesPerPixel] << 16 | line[x * bytesPerPixel + 1] << 8 | line[x * bytesPerPixel + 2]);
            line.CopyTo(previous);
        }
        return (width, height, pixels);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
