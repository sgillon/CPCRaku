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

    /// <summary>Which copy <see cref="NextRead"/> gives next (for save states).</summary>
    internal int NextCopy
    {
        get => _nextCopy;
        set => _nextCopy = value;
    }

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

    /// <summary>
    /// Counts the changes made since the image was loaded: sectors written and
    /// tracks formatted. A change of count means the image needs saving.
    /// </summary>
    public long Writes { get; private set; }

    /// <summary>Records that a sector has been written (the controller calls this).</summary>
    public void NoteWrite() => Writes++;

    /// <summary>Replaces a track (when the controller formats it). A track beyond the image's end isn't kept.</summary>
    public void SetTrack(int cylinder, int side, DskTrack track)
    {
        if (cylinder >= Cylinders || side >= Sides) return;
        _tracks[cylinder, side] = track;
        Writes++;
    }

    /// <summary>
    /// Everything on the disk, exactly, for a save state: every track and
    /// sector, and which copy of each weak sector is read next.
    /// </summary>
    internal byte[] StateBytes()
    {
        using var stream = new MemoryStream();
        using (var w = new State.StateWriter(stream))
        {
            w.Write(Cylinders);
            w.Write(Sides);
            foreach (var track in _tracks)
            {
                w.Write(track.Gap3);
                w.Write(track.Filler);
                w.Write(track.Sectors.Count);
                foreach (var sector in track.Sectors)
                {
                    w.Write(sector.C);
                    w.Write(sector.H);
                    w.Write(sector.R);
                    w.Write(sector.N);
                    w.Write(sector.St1);
                    w.Write(sector.St2);
                    w.Write(sector.Copies.Length);
                    foreach (var copy in sector.Copies) w.WriteBlock(copy);
                    w.Write(sector.NextCopy);
                }
            }
        }
        return stream.ToArray();
    }

    /// <summary>
    /// Puts back what <see cref="StateBytes"/> recorded, in this same image,
    /// so everything holding it sees the change. If anything differs, it
    /// counts as a write (so the file layer reads the disk again, and the
    /// change is kept as any write is).
    /// </summary>
    /// <exception cref="InvalidDataException">The state's disk is a different size: not this disk.</exception>
    internal void RestoreState(byte[] state)
    {
        if (state.AsSpan().SequenceEqual(StateBytes())) return;
        using var stream = new MemoryStream(state);
        using var r = new State.StateReader(stream);
        if (r.ReadInt32() != Cylinders || r.ReadInt32() != Sides)
            throw new InvalidDataException($"The save state's copy of {Name} isn't the same size as the disk.");
        var tracks = new DskTrack[Cylinders, Sides];
        for (int cylinder = 0; cylinder < Cylinders; cylinder++)
        {
            for (int side = 0; side < Sides; side++)
            {
                byte gap3 = r.ReadByte(), filler = r.ReadByte();
                int count = r.ReadInt(0, 255);
                var sectors = new List<DskSector>(count);
                for (int i = 0; i < count; i++)
                {
                    byte c = r.ReadByte(), h = r.ReadByte(), id = r.ReadByte(), n = r.ReadByte(), st1 = r.ReadByte(), st2 = r.ReadByte();
                    var copies = new byte[r.ReadInt(1, 64)][];
                    for (int copy = 0; copy < copies.Length; copy++) copies[copy] = r.ReadBlock();
                    sectors.Add(new DskSector(c, h, id, n, st1, st2, copies) { NextCopy = r.ReadInt(0, copies.Length - 1) });
                }
                tracks[cylinder, side] = new DskTrack(cylinder, side, gap3, filler, sectors);
            }
        }
        Array.Copy(tracks, _tracks, tracks.Length);
        Writes++;
    }

    /// <summary>A disk made from what <see cref="StateBytes"/> recorded (one the machine was given outside its disk list).</summary>
    internal static DskImage FromState(string name, byte[] state)
    {
        if (state.Length < 8) throw State.StateReader.Damaged();
        int cylinders = BitConverter.ToInt32(state, 0), sides = BitConverter.ToInt32(state, 4);
        if (cylinders is < 1 or > 255 || sides is < 1 or > MaxSides) throw State.StateReader.Damaged();
        var tracks = new DskTrack[cylinders, sides];
        for (int cylinder = 0; cylinder < cylinders; cylinder++)
            for (int side = 0; side < sides; side++) tracks[cylinder, side] = DskTrack.Unformatted(cylinder, side);
        var disk = new DskImage(name, true, "CPCRaku", tracks);
        disk.RestoreState(state);
        disk.Writes = 0;
        return disk;
    }

    /// <summary>
    /// The image as an extended DSK file, whatever format it was loaded from,
    /// so that everything it holds (odd sizes, error flags, weak sectors) is kept.
    /// </summary>
    public byte[] ToBytes()
    {
        using var output = new MemoryStream();
        var header = new byte[HeaderSize];
        Encoding.ASCII.GetBytes("EXTENDED CPC DSK File\r\nDisk-Info\r\n").CopyTo(header, 0);
        Encoding.ASCII.GetBytes("CPCRaku".PadRight(14, '\0')).CopyTo(header, 0x22);
        header[0x30] = (byte)Cylinders;
        header[0x31] = (byte)Sides;

        var trackBlocks = new List<byte[]>();
        for (int cylinder = 0; cylinder < Cylinders; cylinder++)
        {
            for (int side = 0; side < Sides; side++)
            {
                var block = TrackBytes(_tracks[cylinder, side]);
                header[0x34 + cylinder * Sides + side] = (byte)(block.Length >> 8);
                trackBlocks.Add(block);
            }
        }
        output.Write(header);
        foreach (var block in trackBlocks) output.Write(block);
        return output.ToArray();
    }

    /// <summary>A track's Track-Info block and data, a multiple of 256 bytes long; empty if unformatted.</summary>
    private static byte[] TrackBytes(DskTrack track)
    {
        if (track.Sectors.Count == 0) return [];
        int maxSectors = (HeaderSize - SectorInfoOffset) / 8;
        var sectors = track.Sectors.Take(maxSectors).ToList();
        int dataLength = sectors.Sum(s => s.Copies.Sum(c => c.Length));
        var block = new byte[HeaderSize + (dataLength + 0xFF & ~0xFF)];
        Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(block, 0);
        block[0x10] = (byte)track.Cylinder;
        block[0x11] = (byte)track.Side;
        block[0x14] = sectors[0].N;
        block[0x15] = (byte)sectors.Count;
        block[0x16] = track.Gap3;
        block[0x17] = track.Filler;
        int dataOffset = HeaderSize;
        for (int i = 0; i < sectors.Count; i++)
        {
            var sector = sectors[i];
            int info = SectorInfoOffset + i * 8;
            int stored = sector.Copies.Sum(c => c.Length);
            block[info] = sector.C;
            block[info + 1] = sector.H;
            block[info + 2] = sector.R;
            block[info + 3] = sector.N;
            block[info + 4] = sector.St1;
            block[info + 5] = sector.St2;
            block[info + 6] = (byte)stored;
            block[info + 7] = (byte)(stored >> 8);
            foreach (var copy in sector.Copies)
            {
                copy.CopyTo(block, dataOffset);
                dataOffset += copy.Length;
            }
        }
        return block;
    }

    public static DskImage Load(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    /// <summary>
    /// A blank disk as AMSDOS formats it in its data format: one side of 40
    /// tracks, each of nine 512-byte sectors numbered &amp;C1 to &amp;C9
    /// (interleaved), every byte &amp;E5. An empty directory, and 178K free.
    /// </summary>
    public static DskImage BlankData(string name)
    {
        const int cylinders = 40;
        byte[] order = [0xC1, 0xC6, 0xC2, 0xC7, 0xC3, 0xC8, 0xC4, 0xC9, 0xC5];
        var tracks = new DskTrack[cylinders, 1];
        for (int c = 0; c < cylinders; c++)
        {
            var sectors = order.Select(r =>
            {
                var data = new byte[512];
                Array.Fill(data, (byte)0xE5);
                return new DskSector((byte)c, 0, r, 2, 0, 0, [data]);
            }).ToList();
            tracks[c, 0] = new DskTrack(c, 0, 0x52, 0xE5, sectors);
        }
        return new DskImage(name, true, "CPCRaku", tracks);
    }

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
