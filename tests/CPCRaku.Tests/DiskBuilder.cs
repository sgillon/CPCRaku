using System.Text;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;

namespace CPCRaku.Tests;

/// <summary>A sector for <see cref="DiskBuilder"/>: its ID, recorded flags and stored data.</summary>
internal sealed record TestSector(byte C, byte H, byte R, byte N, byte[] Data, byte St1 = 0, byte St2 = 0);

/// <summary>Builds DSK files in memory, so the tests don't need disk images on disk.</summary>
internal static class DiskBuilder
{
    /// <summary>A standard DSK: every track the same size, sectors stored at the track's size.</summary>
    public static byte[] Standard(int cylinders, Func<int, IReadOnlyList<TestSector>> track)
    {
        int sectorsPerTrack = track(0).Count, sizeCode = track(0)[0].N;
        int trackSize = 0x100 + sectorsPerTrack * DskImage.SizeOf(sizeCode);
        var image = new MemoryStream();
        image.Write(Header("MV - CPCEMU Disk-File\r\nDisk-Info\r\n", cylinders, 1));
        image.Position = 0x32;
        image.Write([(byte)trackSize, (byte)(trackSize >> 8)]);
        image.Position = 0x100;
        for (int c = 0; c < cylinders; c++) image.Write(Track(c, 0, track(c), extended: false));
        return image.ToArray();
    }

    /// <summary>An extended DSK; a null track is unformatted.</summary>
    public static byte[] Extended(int cylinders, int sides, Func<int, int, IReadOnlyList<TestSector>?> track)
    {
        var image = new MemoryStream();
        image.Write(Header("EXTENDED CPC DSK File\r\nDisk-Info\r\n", cylinders, sides));
        var blocks = new List<byte[]>();
        for (int c = 0; c < cylinders; c++)
            for (int s = 0; s < sides; s++)
                blocks.Add(track(c, s) is { } sectors ? Track(c, s, sectors, extended: true) : []);
        for (int i = 0; i < blocks.Count; i++)
        {
            image.Position = 0x34 + i;
            image.WriteByte((byte)(blocks[i].Length / 256));
        }
        image.Position = 0x100;
        foreach (var block in blocks) image.Write(block);
        return image.ToArray();
    }

    private static byte[] Header(string signature, int cylinders, int sides)
    {
        var header = new byte[0x100];
        Encoding.ASCII.GetBytes(signature).CopyTo(header, 0);
        Encoding.ASCII.GetBytes("CPCRaku tests").CopyTo(header, 0x22);
        header[0x30] = (byte)cylinders;
        header[0x31] = (byte)sides;
        return header;
    }

    private static byte[] Track(int cylinder, int side, IReadOnlyList<TestSector> sectors, bool extended)
    {
        var info = new byte[0x100];
        Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(info, 0);
        info[0x10] = (byte)cylinder;
        info[0x11] = (byte)side;
        info[0x14] = sectors.Count > 0 ? sectors[0].N : (byte)2;
        info[0x15] = (byte)sectors.Count;
        info[0x16] = 0x4E;
        info[0x17] = 0xE5;
        var data = new MemoryStream();
        for (int i = 0; i < sectors.Count; i++)
        {
            var s = sectors[i];
            int at = 0x18 + i * 8;
            info[at] = s.C; info[at + 1] = s.H; info[at + 2] = s.R; info[at + 3] = s.N;
            info[at + 4] = s.St1; info[at + 5] = s.St2;
            if (extended) { info[at + 6] = (byte)s.Data.Length; info[at + 7] = (byte)(s.Data.Length >> 8); }
            data.Write(s.Data);
        }
        int length = 0x100 + (int)data.Length;
        var block = new byte[extended ? (length + 255) & ~255 : length];
        info.CopyTo(block, 0);
        data.ToArray().CopyTo(block, 0x100);
        return block;
    }

    /// <summary>
    /// An AMSDOS data format disk (40 tracks of nine 512-byte sectors, &amp;C1 to
    /// &amp;C9) holding the given files, written without AMSDOS headers, as
    /// ASCII files are.
    /// </summary>
    public static DskImage AmsdosData(params (string Name, byte[] Content)[] files) => Amsdos(system: false, files);

    /// <summary>
    /// An AMSDOS disk in data format, or system format (sector IDs &amp;41 to
    /// &amp;49, the directory on track 2 after the two reserved tracks).
    /// </summary>
    public static DskImage Amsdos(bool system, params (string Name, byte[] Content)[] files) =>
        DskImage.Parse(AmsdosBytes(system, files), "test.dsk");

    /// <summary>The DSK file <see cref="Amsdos"/> makes, as bytes.</summary>
    public static byte[] AmsdosBytes(bool system, params (string Name, byte[] Content)[] files)
    {
        const int Cylinders = 40, SectorsPerTrack = 9, SectorSize = 512, BlockSize = 1024;
        int reserved = system ? 2 * SectorsPerTrack * SectorSize : 0;
        int firstId = system ? 0x41 : 0xC1;
        var disk = new byte[Cylinders * SectorsPerTrack * SectorSize];
        Array.Fill(disk, (byte)0xE5);
        var data = disk.AsSpan(reserved);

        int block = 2;   // blocks 0 and 1 hold the directory
        int entry = 0;
        foreach (var (name, content) in files)
        {
            var parts = name.ToUpperInvariant().Split('.');
            int records = (content.Length + 127) / 128;
            int blocks = (content.Length + BlockSize - 1) / BlockSize;
            if (blocks > 16) throw new ArgumentException("Files over 16K need more directory entries.");
            int at = entry++ * 32;
            data[at] = 0;   // user 0
            Encoding.ASCII.GetBytes(parts[0].PadRight(8)).CopyTo(data[(at + 1)..]);
            Encoding.ASCII.GetBytes((parts.Length > 1 ? parts[1] : "").PadRight(3)).CopyTo(data[(at + 9)..]);
            data[at + 12] = data[at + 13] = data[at + 14] = 0;
            data[at + 15] = (byte)records;
            data.Slice(at + 16, 16).Clear();
            for (int b = 0; b < blocks; b++) data[at + 16 + b] = (byte)(block + b);
            content.CopyTo(data[(block * BlockSize)..]);
            block += blocks;
        }

        return Standard(Cylinders, c =>
            Enumerable.Range(0, SectorsPerTrack)
                .Select(i => new TestSector((byte)c, 0, (byte)(firstId + i), 2,
                    disk.AsSpan((c * SectorsPerTrack + i) * SectorSize, SectorSize).ToArray()))
                .ToList());
    }

    /// <summary>A file with an AMSDOS header in front, as AMSDOS saves BASIC and binary files.</summary>
    public static byte[] WithHeader(string name, byte type, int loadAddress, byte[] data, int entryAddress = 0)
    {
        var parts = name.ToUpperInvariant().Split('.');
        return [.. AmsdosHeader.Create(0, parts[0], parts.Length > 1 ? parts[1] : "", type, loadAddress, data.Length, entryAddress), .. data];
    }

    /// <summary>Overwrites directory entry <paramref name="index"/> (32 bytes) of a disk made by <see cref="Amsdos"/>.</summary>
    public static void SetDirectoryEntry(DskImage disk, int index, byte[] entry, bool system = false)
    {
        int track = system ? 2 : 0, firstId = system ? 0x41 : 0xC1;
        var sector = disk.Track(track, 0).Sectors.Single(s => s.R == firstId + index * 32 / 512);
        entry.CopyTo(sector.Copies[0], index * 32 % 512);
    }

    /// <summary>A directory entry: user, name, extension (with attribute bits set as asked), records and blocks.</summary>
    public static byte[] Entry(int user, string name, string extension, int records = 1, bool hidden = false,
        bool readOnly = false, int extent = 0, params byte[] blocks)
    {
        var entry = new byte[32];
        entry[0] = (byte)user;
        Encoding.ASCII.GetBytes(name.PadRight(8)).CopyTo(entry, 1);
        Encoding.ASCII.GetBytes(extension.PadRight(3)).CopyTo(entry, 9);
        if (readOnly) entry[9] |= 0x80;
        if (hidden) entry[10] |= 0x80;
        entry[12] = (byte)extent;
        entry[15] = (byte)records;
        (blocks.Length > 0 ? blocks : [2]).CopyTo(entry, 16);
        return entry;
    }

    /// <summary>A BASIC program as an ASCII file: CR LF line ends, ended with &amp;1A.</summary>
    public static byte[] AsciiBasic(params string[] lines) =>
        Encoding.ASCII.GetBytes(string.Join("\r\n", lines) + "\r\n\x1A");

    /// <summary>A sector of <paramref name="size"/> bytes all <paramref name="fill"/>.</summary>
    public static byte[] Filled(int size, byte fill)
    {
        var data = new byte[size];
        Array.Fill(data, fill);
        return data;
    }
}
