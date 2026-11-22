using System.Text;
using CPCRaku.Core.Media;

namespace CPCRaku.Core.Files;

/// <summary>The two disk formats AMSDOS reads, told apart by their sector IDs.</summary>
public enum DiskFormat
{
    /// <summary>Not a format AMSDOS knows (copy protected, CP/M-only or IBM).</summary>
    Unknown,

    /// <summary>Sector IDs &amp;C1 to &amp;C9, no reserved tracks.</summary>
    Data,

    /// <summary>Sector IDs &amp;41 to &amp;49, two reserved tracks holding the CP/M boot ("vendor" format too).</summary>
    System,
}

/// <summary>A file in an AMSDOS directory, its extents put together.</summary>
public sealed record AmsdosFile(int User, string Name, string Extension, bool ReadOnly, bool Hidden, int Records, IReadOnlyList<int> Blocks)
{
    /// <summary>NAME.EXT, or just NAME when the extension is blank.</summary>
    public string FullName => Extension.Length > 0 ? $"{Name}.{Extension}" : Name;

    public override string ToString() => FullName;
}

/// <summary>
/// The directory of an AMSDOS disk: 64 entries of 32 bytes in the first four
/// sectors (track 0 on a data disk, track 2 on a system disk). Junk entries,
/// which protected disks are full of, are left out.
/// </summary>
/// <remarks>See docs/developer/amsdos-directory.md.</remarks>
public sealed class AmsdosDirectory
{
    public const int Entries = 64, EntrySize = 32, BlockSize = 1024;

    /// <summary>Characters CP/M doesn't allow in names, besides controls and spaces inside a name.</summary>
    private const string Forbidden = "\"*,.:;<=>?[]|";

    private AmsdosDirectory(DiskFormat format, IReadOnlyList<AmsdosFile> files)
    {
        Format = format;
        Files = files;
    }

    public DiskFormat Format { get; }

    /// <summary>Every valid file, hidden ones included, in directory order.</summary>
    public IReadOnlyList<AmsdosFile> Files { get; }

    public static AmsdosDirectory Read(DskImage disk)
    {
        var format = FormatOf(disk);
        if (format == DiskFormat.Unknown) return new AmsdosDirectory(format, []);

        int firstSector = format == DiskFormat.Data ? 0xC1 : 0x41;
        int track = format == DiskFormat.Data ? 0 : 2;
        int highestBlock = (40 - track) * 9 / 2 - 1;   // AMSDOS's fixed disk parameters: 40 tracks of 9 sectors

        var raw = new byte[Entries * EntrySize];
        var sectors = disk.Track(track, 0).Sectors;
        for (int i = 0; i < 4; i++)
        {
            var sector = sectors.FirstOrDefault(s => s.R == firstSector + i);
            if (sector is null) return new AmsdosDirectory(format, []);
            var data = sector.Copies[0];
            data.AsSpan(0, Math.Min(data.Length, 512)).CopyTo(raw.AsSpan(i * 512));
        }

        var extents = new List<(int User, string Name, string Ext, int Extent, bool ReadOnly, bool Hidden, int Records, int[] Blocks)>();
        for (int i = 0; i < Entries; i++)
        {
            var entry = raw.AsSpan(i * EntrySize, EntrySize);
            if (Parse(entry, highestBlock) is { } extent) extents.Add(extent);
        }

        var files = extents
            .GroupBy(e => (e.User, e.Name, e.Ext))
            .Select(g =>
            {
                var parts = g.OrderBy(e => e.Extent).ToList();
                var last = parts[^1];
                return new AmsdosFile(g.Key.User, g.Key.Name, g.Key.Ext, parts[0].ReadOnly, parts[0].Hidden,
                    last.Extent * 128 + last.Records, parts.SelectMany(e => e.Blocks).ToList());
            })
            .ToList();
        return new AmsdosDirectory(format, files);
    }

    /// <summary>
    /// A file's contents, header and all: its records, read through its blocks.
    /// Null if a sector it needs isn't on the disk (a protected disk's junk
    /// entry, say).
    /// </summary>
    /// <remarks>
    /// A 1K block is two sectors. Counting sectors from the first track after
    /// the reserved ones, block <c>b</c> starts at sector <c>2b</c>, 9 to a track.
    /// </remarks>
    public byte[]? ReadContents(DskImage disk, AmsdosFile file)
    {
        if (Format == DiskFormat.Unknown) return null;
        int firstSector = Format == DiskFormat.Data ? 0xC1 : 0x41;
        int firstTrack = Format == DiskFormat.Data ? 0 : 2;
        int length = file.Records * 128;
        if (length > file.Blocks.Count * BlockSize) return null;

        var contents = new byte[length];
        for (int offset = 0; offset < length; offset += 512)
        {
            int sector = file.Blocks[offset / BlockSize] * 2 + offset % BlockSize / 512;
            int track = firstTrack + sector / 9;
            if (track >= disk.Cylinders) return null;
            var found = disk.Track(track, 0).Sectors.FirstOrDefault(s => s.R == firstSector + sector % 9);
            if (found is null) return null;
            var data = found.Copies[0];
            int count = Math.Min(512, length - offset);
            if (data.Length < count) return null;
            data.AsSpan(0, count).CopyTo(contents.AsSpan(offset));
        }
        return contents;
    }

    /// <summary>Data or system format from track 0's sector IDs.</summary>
    public static DiskFormat FormatOf(DskImage disk)
    {
        var sectors = disk.Track(0, 0).Sectors;
        if (sectors.Count == 0) return DiskFormat.Unknown;
        int lowest = sectors.Min(s => s.R);
        return lowest switch
        {
            0xC1 => DiskFormat.Data,
            0x41 => DiskFormat.System,
            _ => DiskFormat.Unknown,
        };
    }

    private static (int User, string Name, string Ext, int Extent, bool ReadOnly, bool Hidden, int Records, int[] Blocks)?
        Parse(ReadOnlySpan<byte> entry, int highestBlock)
    {
        int user = entry[0];
        if (user > 15) return null;   // &E5 is an unused entry; anything else above 15 is junk

        if (!TryName(entry[1..9], out string name) || name.Length == 0) return null;
        if (!TryName(entry[9..12], out string ext)) return null;

        int extent = entry[12] + 32 * entry[14];
        int records = entry[15];
        if (records > 128) return null;

        var blocks = new List<int>();
        foreach (byte block in entry[16..32])
        {
            if (block == 0) continue;
            if (block < 2 || block > highestBlock) return null;   // the directory's own blocks, or off the disk
            blocks.Add(block);
        }
        return (user, name, ext, extent, (entry[9] & 0x80) != 0, (entry[10] & 0x80) != 0, records, blocks.ToArray());
    }

    /// <summary>
    /// A name or extension: printable characters (attribute bits masked off),
    /// padded with spaces at the end only.
    /// </summary>
    private static bool TryName(ReadOnlySpan<byte> bytes, out string name)
    {
        var text = new StringBuilder(bytes.Length);
        bool padding = false;
        foreach (byte b in bytes)
        {
            char c = (char)(b & 0x7F);
            if (c == ' ') { padding = true; continue; }
            if (padding || c < 0x21 || c > 0x7E || Forbidden.Contains(c) || char.IsLower(c))
            {
                name = "";
                return false;
            }
            text.Append(c);
        }
        name = text.ToString();
        return true;
    }
}
