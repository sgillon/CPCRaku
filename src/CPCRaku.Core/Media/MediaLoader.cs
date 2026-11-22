using System.IO.Compression;

namespace CPCRaku.Core.Media;

/// <summary>A disk image and the name it came under (inside a zip, the entry's name).</summary>
public sealed record LoadedDisk(DskImage Disk, string Name);

/// <summary>Opens what the command line names: a disk image, or a zip holding one.</summary>
public static class MediaLoader
{
    /// <exception cref="InvalidDataException">Not a disk image, or a zip with none inside.</exception>
    /// <exception cref="IOException">The file can't be read.</exception>
    public static LoadedDisk LoadDisk(string path, Action<string>? warn = null)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".dsk") return new LoadedDisk(DskImage.Load(path), Path.GetFileName(path));
        if (extension != ".zip")
            throw new InvalidDataException("CPCRaku can open disk images (.dsk) and zips holding one, so far.");

        using var zip = ZipFile.OpenRead(path);
        var images = zip.Entries
            .Where(e => e.FullName.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase) && e.Length > 0)
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (images.Count == 0) throw new InvalidDataException("There's no disk image (.dsk) in the zip.");
        if (images.Count > 1)
            warn?.Invoke($"The zip holds {images.Count} disk images; using {images[0].Name}. " +
                         "Using all of them (playlists) comes in v0.4.");

        using var stream = images[0].Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return new LoadedDisk(DskImage.Parse(bytes.ToArray(), images[0].Name), images[0].Name);
    }
}
