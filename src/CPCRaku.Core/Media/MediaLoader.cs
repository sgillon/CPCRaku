using System.IO.Compression;

namespace CPCRaku.Core.Media;

/// <summary>A disk image and the name it came under (inside a zip, the entry's name).</summary>
public sealed record LoadedDisk(DskImage Disk, string Name);

/// <summary>Everything the command line named, in order.</summary>
/// <param name="Disks">The disks in playlist order. The first starts in drive A.</param>
/// <param name="Settings">
/// <c>#CPCRAKU:name=value</c> lines from playlists, names in lower case. The
/// front end applies the ones it knows, unless the command line gave them too.
/// </param>
/// <param name="Name">
/// The first file named, without its extension: what the saves folder is
/// called after.
/// </param>
public sealed record MediaSet(IReadOnlyList<LoadedDisk> Disks, IReadOnlyDictionary<string, string> Settings, string Name);

/// <summary>
/// Opens what the command line names: disk images, zips, and <c>.m3u</c>
/// playlists of either.
/// </summary>
/// <remarks>See docs/developer/file-layer.md.</remarks>
public static class MediaLoader
{
    private const string SettingPrefix = "#CPCRAKU:";

    /// <summary>
    /// Loads each file in turn: a <c>.dsk</c>; a <c>.zip</c> (its own
    /// <c>.m3u</c> if it has one, otherwise every <c>.dsk</c> in name order);
    /// or an <c>.m3u</c>, whose lines name images relative to it.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a type CPCRaku opens, or nothing to load.</exception>
    /// <exception cref="IOException">A file can't be read.</exception>
    public static MediaSet Load(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) throw new ArgumentException("Nothing to load.", nameof(paths));
        var disks = new List<LoadedDisk>();
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths) LoadFile(path, disks, settings);
        if (disks.Count == 0) throw new InvalidDataException("There are no disk images to load.");
        return new MediaSet(disks, settings, Path.GetFileNameWithoutExtension(paths[0]));
    }

    /// <summary>The first disk in a file, for callers that want just one.</summary>
    public static LoadedDisk LoadDisk(string path) => Load([path]).Disks[0];

    private static void LoadFile(string path, List<LoadedDisk> disks, Dictionary<string, string> settings)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".dsk":
                disks.Add(new LoadedDisk(DskImage.Load(path), Path.GetFileName(path)));
                break;
            case ".zip":
                LoadZip(path, disks, settings);
                break;
            case ".m3u":
                string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
                foreach (string entry in ReadPlaylist(File.ReadAllLines(path), settings))
                {
                    string target = Path.Combine(folder, entry.Replace('\\', Path.DirectorySeparatorChar));
                    if (Path.GetExtension(target).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"{Path.GetFileName(path)} names another playlist ({entry}); playlists can't nest.");
                    LoadFile(target, disks, settings);
                }
                break;
            default:
                throw new InvalidDataException(
                    $"CPCRaku can open disk images (.dsk), zips and .m3u playlists, so far; not {Path.GetFileName(path)}.");
        }
    }

    private static void LoadZip(string path, List<LoadedDisk> disks, Dictionary<string, string> settings)
    {
        using var zip = ZipFile.OpenRead(path);
        var files = zip.Entries.Where(e => e.Length > 0 && !e.FullName.EndsWith('/')).ToList();

        var playlist = files.Where(e => e.FullName.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        IEnumerable<ZipArchiveEntry> images;
        if (playlist is not null)
        {
            using var reader = new StreamReader(playlist.Open());
            var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            string folder = Path.GetDirectoryName(playlist.FullName.Replace('\\', '/'))?.Replace('\\', '/') ?? "";
            images = ReadPlaylist(lines, settings).Select(entry =>
            {
                string wanted = (folder.Length > 0 ? folder + "/" : "") + entry.Replace('\\', '/');
                return files.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException($"The playlist in {Path.GetFileName(path)} names {entry}, which isn't in the zip.");
            }).ToList();
        }
        else
        {
            images = files.Where(e => e.FullName.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        int before = disks.Count;
        foreach (var entry in images)
        {
            if (!entry.FullName.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{entry.Name} in {Path.GetFileName(path)} isn't a disk image (.dsk).");
            using var stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            disks.Add(new LoadedDisk(DskImage.Parse(bytes.ToArray(), entry.Name), entry.Name));
        }
        if (disks.Count == before) throw new InvalidDataException($"There's no disk image (.dsk) in {Path.GetFileName(path)}.");
    }

    /// <summary>
    /// The entries of a playlist, in order. Blank lines and <c>#</c> comments
    /// are skipped; <c>#CPCRAKU:name=value</c> lines go into the settings (the
    /// first one for a name wins, as the command line does over the playlist).
    /// </summary>
    public static IEnumerable<string> ReadPlaylist(IEnumerable<string> lines, IDictionary<string, string> settings)
    {
        foreach (string raw in lines)
        {
            string line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;
            if (line.StartsWith(SettingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string setting = line[SettingPrefix.Length..];
                int equals = setting.IndexOf('=');
                string name = (equals < 0 ? setting : setting[..equals]).Trim().ToLowerInvariant();
                string value = equals < 0 ? "" : setting[(equals + 1)..].Trim();
                if (name.Length > 0) settings.TryAdd(name, value);
                continue;
            }
            if (line.StartsWith('#')) continue;
            yield return line;
        }
    }
}
