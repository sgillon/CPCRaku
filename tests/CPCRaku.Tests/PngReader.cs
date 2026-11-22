using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CPCRaku.Tests;

/// <summary>
/// Reads 8-bit PNGs as 0xRRGGBB pixels: RGB, RGBA and palette images, plain or
/// interlaced (WinAPE saves interlaced palette images). Just enough for the
/// screenshot tests.
/// </summary>
internal static class PngReader
{
    private static readonly (int X, int Y, int Dx, int Dy)[] Adam7 =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    public static (int Width, int Height, uint[] Pixels) Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        int width = 0, height = 0, bytesPerPixel = 0, colourType = 0;
        bool interlaced = false;
        uint[] palette = [];
        using var idat = new MemoryStream();

        for (int pos = 8; pos < data.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            string type = Encoding.ASCII.GetString(data, pos + 4, 4);
            var body = data.AsSpan(pos + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    if (body[8] != 8) throw new NotSupportedException("Only 8-bit PNGs.");
                    colourType = body[9];
                    interlaced = body[12] == 1;
                    bytesPerPixel = colourType switch
                    {
                        2 => 3,
                        3 => 1,
                        6 => 4,
                        _ => throw new NotSupportedException($"PNG colour type {colourType} isn't supported."),
                    };
                    break;
                case "PLTE":
                    palette = new uint[length / 3];
                    for (int i = 0; i < palette.Length; i++)
                        palette[i] = (uint)(body[i * 3] << 16 | body[i * 3 + 1] << 8 | body[i * 3 + 2]);
                    break;
                case "IDAT":
                    idat.Write(body);
                    break;
            }
            pos += 12 + length;
        }

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        byte[] bytes = raw.ToArray();

        var pixels = new uint[width * height];
        int offset = 0;
        foreach (var (x0, y0, dx, dy) in interlaced ? Adam7 : [(0, 0, 1, 1)])
        {
            int passWidth = (width - x0 + dx - 1) / dx, passHeight = (height - y0 + dy - 1) / dy;
            if (passWidth <= 0 || passHeight <= 0) continue;
            int stride = passWidth * bytesPerPixel;
            var previous = new byte[stride];
            for (int y = 0; y < passHeight; y++)
            {
                int filter = bytes[offset];
                var line = bytes.AsSpan(offset + 1, stride);
                offset += stride + 1;
                Unfilter(filter, line, previous, bytesPerPixel);
                for (int x = 0; x < passWidth; x++)
                {
                    var p = line[(x * bytesPerPixel)..];
                    pixels[(y0 + y * dy) * width + x0 + x * dx] =
                        colourType == 3 ? palette[p[0]] : (uint)(p[0] << 16 | p[1] << 8 | p[2]);
                }
                line.CopyTo(previous);
            }
        }
        return (width, height, pixels);
    }

    private static void Unfilter(int filter, Span<byte> line, byte[] previous, int bytesPerPixel)
    {
        for (int x = 0; x < line.Length; x++)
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
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
