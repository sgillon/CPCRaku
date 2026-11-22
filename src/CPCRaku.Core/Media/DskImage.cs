using System.Text;

namespace CPCRaku.Core.Media;

/// <summary>
/// One sector as the disk controller sees it: the four ID bytes, the error
/// flags the image recorded for it, and its data.
/// </summary>
public sealed class DskSector(byte c, byte h, byte r, byte n, byte st1, byte st2, byte[][] copies)
{
    /// <summary>The ID field: cylinder, head, record (sector number) and size code.</summary>
    public byte C { get; } = c;
    public byte H { get; } = h;
    public byte R { get; } = r;
    public byte N { get; } = n;

    /// <summary>The controller's status registers 1 and 2 as recorded when the disk was imaged.</summary>
    public byte St1 { get; set; } = st1;
    public byte St2 { get; set; } = st2;

    /// <summary>
    /// The data. More than one copy means a weak sector: one that reads back
    /// differently each time (extended DSK stores the reads one after another).
    /// </summary>
    public byte[][] Copies { get; set; } = copies;

    private int _nextCopy;

    /// <summary>The data for the next read, moving on through the copies of a weak sector.</summary>
    public byte[] NextRead()
    {
        var data = Copies[_nextCopy];
        _nextCopy = (_nextCopy + 1) % Copies.Length;
        return data;
    }

    public override string ToString() => $"C{C:X2} H{H:X2} R{R:X2} N{N:X2}";
}

/// <summary>One side of one cylinder: its sectors in the order they pass the head.</summary>
public sealed class DskTrack(int cylinder, int side, byte gap3, byte filler, List<DskSector> sectors)
{
    public int Cylinder { get; } = cylinder;
    public int Side { get; } = side;
    public byte Gap3 { get; set; } = gap3;
    public byte Filler { get; set; } = filler;
    public List<DskSector> Sectors { get; } = sectors;

    public static DskTrack Unformatted(int cylinder, int side) => new(cylinder, side, 0x4E, 0xE5, []);
}

/// <summary>
/// A disk image in the standard ("MV - CPC") or extended ("EXTENDED") DSK
/// format, held in memory. Everything the extended format can describe is
/// kept: odd sector IDs and sizes, recorded error flags, unformatted tracks
/// and weak sectors.
/// </summary>
/// <remarks>See docs/developer/dsk-format.md for the format.</remarks>
public sealed class DskImage
{
    private const int HeaderSize = 0x100;
    private const int SectorInfoOffset = 0x18;
    private const int MaxSides = 2;

    private readonly DskTrack[,] _tracks;

    private DskImage(string name, bool extended, string creator, DskTrack[,] tracks)
    {
        Name = name;
        Extended = extended;
        Creator = creator;
        _tracks = tracks;
    }

    /// <summary>The file name the image came from.</summary>
    public string Name { get; }

    public bool Extended { get; }

    /// <summary>The program that made the image, as its header records it.</summary>
    public string Creator { get; }

    public int Cylinders => _tracks.GetLength(0);
    public int Sides => _tracks.GetLength(1);

    /// <summary>The track at a cylinder and side; an unformatted one beyond the image.</summary>
    public DskTrack Track(int cylinder, int side) =>
        cylinder >= 0 && cylinder < Cylinders && side >= 0 && side < Sides
            ? _tracks[cylinder, side]
            : DskTrack.Unformatted(cylinder, side);

    /// <summary>Replaces a track (when the controller formats it), growing the image if needed.</summary>
    public void SetTrack(int cylinder, int side, DskTrack track)
    {
        if (cylinder < Cylinders && side < Sides) _tracks[cylinder, side] = track;
        // Formatting beyond the image's end (rare) isn't kept; v0.4's saves revisit writing.
    }

    public static DskImage Load(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    /// <exception cref="InvalidDataException">The data isn't a DSK image.</exception>
    public static DskImage Parse(byte[] data, string name)
    {
        if (data.Length < HeaderSize) throw new InvalidDataException($"{name} is too short to be a disk image.");
        string signature = Encoding.ASCII.GetString(data, 0, 8);
        bool extended = signature == "EXTENDED";
        if (!extended && signature != "MV - CPC")
            throw new InvalidDataException($"{name} isn't a disk image (DSK or extended DSK).");

        string creator = Encoding.ASCII.GetString(data, 0x22, 14).TrimEnd('\0', ' ');
        int cylinders = data[0x30], sides = data[0x31];
        if (cylinders == 0 || sides is < 1 or > MaxSides)
            throw new InvalidDataException($"{name} has an invalid disk image header ({cylinders} tracks, {sides} sides).");
        int standardTrackSize = data[0x32] | data[0x33] << 8;

        var tracks = new DskTrack[cylinders, sides];
        int offset = HeaderSize;
        for (int cylinder = 0; cylinder < cylinders; cylinder++)
        {
            for (int side = 0; side < sides; side++)
            {
                int index = cylinder * sides + side;
                int size = extended ? data[0x34 + index] << 8 : standardTrackSize;
                tracks[cylinder, side] = size == 0 || offset + HeaderSize > data.Length
                    ? DskTrack.Unformatted(cylinder, side)
                    : ParseTrack(data, offset, size, extended, cylinder, side);
                offset += size;
            }
        }
        return new DskImage(name, extended, creator, tracks);
    }

    private static DskTrack ParseTrack(byte[] data, int offset, int size, bool extended, int cylinder, int side)
    {
        if (Encoding.ASCII.GetString(data, offset, 10) != "Track-Info")
            return DskTrack.Unformatted(cylinder, side);

        int trackSizeCode = data[offset + 0x14];
        int count = Math.Min((int)data[offset + 0x15], (HeaderSize - SectorInfoOffset) / 8);
        var sectors = new List<DskSector>(count);
        int dataOffset = offset + HeaderSize;
        int trackEnd = Math.Min(offset + size, data.Length);

        for (int i = 0; i < count; i++)
        {
            int info = offset + SectorInfoOffset + i * 8;
            byte c = data[info], h = data[info + 1], r = data[info + 2], n = data[info + 3];
            byte st1 = data[info + 4], st2 = data[info + 5];

            // The standard format gives every sector the track's size; the
            // extended one records each sector's stored length.
            int nominal = SizeOf(n);
            int stored = extended ? data[info + 6] | data[info + 7] << 8 : Math.Min(SizeOf(trackSizeCode), 0x1800);
            int available = Math.Clamp(trackEnd - dataOffset, 0, stored);

            sectors.Add(new DskSector(c, h, r, n, st1, st2, SplitCopies(data.AsSpan(dataOffset, available), stored, nominal)));
            dataOffset += stored;
        }
        return new DskTrack(cylinder, side, data[offset + 0x16], data[offset + 0x17], sectors);
    }

    /// <summary>
    /// Extended DSK stores a weak sector as several reads back to back: a
    /// stored length that is an exact multiple (2 or more) of the sector size.
    /// </summary>
    private static byte[][] SplitCopies(ReadOnlySpan<byte> stored, int storedLength, int nominal)
    {
        int copies = nominal > 0 && storedLength > nominal && storedLength % nominal == 0 ? storedLength / nominal : 1;
        int length = storedLength / copies;
        var result = new byte[copies][];
        for (int i = 0; i < copies; i++)
        {
            result[i] = new byte[length];
            int start = i * length;
            if (start < stored.Length) stored[start..Math.Min(start + length, stored.Length)].CopyTo(result[i]);
        }
        return result;
    }

    /// <summary>The data length for a size code: 128 × 2^N (only the low three bits count).</summary>
    public static int SizeOf(int n) => 128 << (n & 7);
}
