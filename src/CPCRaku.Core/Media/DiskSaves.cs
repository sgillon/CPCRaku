namespace CPCRaku.Core.Media;

/// <summary>
/// Keeps what software writes to its disks' sectors, as Laser Squad and The
/// Lords of Midnight do to save games. A disk that has been written to is
/// saved whole, as an extended DSK, in the saves folder's <c>disks</c> folder,
/// and that copy is used in place of the original from then on. The original
/// image is never changed.
/// </summary>
/// <remarks>See docs/developer/file-layer.md.</remarks>
public sealed class DiskSaves
{
    /// <summary>How long the drive must be quiet before a written disk is saved: 1 second.</summary>
    public const int QuietFrames = 50;

    private readonly List<(DskImage Disk, string FileName, long SavedWrites)> _disks = [];
    private long _lastDiskCommands = -1;
    private int _quietFrames;

    /// <param name="folder">Where the written disks go: <c>saves\&lt;name&gt;\disks</c>.</param>
    public DiskSaves(string folder) => Folder = folder;

    public string Folder { get; }

    /// <summary>Reports each disk saved, and problems saving.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Raised with the disk's index when its changes are saved.</summary>
    public event Action<int>? Saved;

    /// <summary>Raised with the disk's index and the error when its changes can't be saved.</summary>
    public event Action<int, string>? SaveFailed;

    /// <summary>
    /// The disks to use: each one's saved copy if there is one, otherwise the
    /// disk itself. Watches the results for writes.
    /// </summary>
    /// <exception cref="InvalidDataException">A saved copy isn't a disk image.</exception>
    public IReadOnlyList<LoadedDisk> Restore(IReadOnlyList<LoadedDisk> disks)
    {
        var fileNames = FileNames(disks.Select(d => d.Name).ToList());
        var result = new List<LoadedDisk>();
        for (int i = 0; i < disks.Count; i++)
        {
            string path = Path.Combine(Folder, fileNames[i]);
            var disk = disks[i];
            if (File.Exists(path))
            {
                disk = disk with { Disk = DskImage.Parse(File.ReadAllBytes(path), disk.Disk.Name) };
                Log?.Invoke($"Using the saved copy of disk {i + 1} ({disk.Name}).");
            }
            _disks.Add((disk.Disk, fileNames[i], disk.Disk.Writes));
            result.Add(disk);
        }
        return result;
    }

    /// <summary>
    /// Called once a frame with the disk controller's command count. Saves the
    /// written disks once the drive has been quiet for <see cref="QuietFrames"/>.
    /// </summary>
    public void Update(long diskCommands)
    {
        _quietFrames = diskCommands == _lastDiskCommands ? _quietFrames + 1 : 0;
        _lastDiskCommands = diskCommands;
        if (_quietFrames == QuietFrames) Save();
    }

    /// <summary>Saves every disk written to since it was last saved.</summary>
    public void Save()
    {
        for (int i = 0; i < _disks.Count; i++)
        {
            var (disk, fileName, savedWrites) = _disks[i];
            if (disk.Writes == savedWrites) continue;
            string path = Path.Combine(Folder, fileName);
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(path, disk.ToBytes());
                _disks[i] = (disk, fileName, disk.Writes);
                Log?.Invoke($"Saved the changes to disk {i + 1} as {path}.");
                Saved?.Invoke(i);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log?.Invoke($"Couldn't save the changes to disk {i + 1} ({path}): {ex.Message}");
                SaveFailed?.Invoke(i, ex.Message);
            }
        }
    }

    /// <summary>
    /// A file name for each disk: its own name, made safe for the host and
    /// ending .dsk, with the disk's number in front if two names are the same.
    /// </summary>
    public static IReadOnlyList<string> FileNames(IReadOnlyList<string> names)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var safe = names.Select(n =>
        {
            string name = new(n.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            if (name.Length == 0) name = "disk";
            return name.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase) ? name : name + ".dsk";
        }).ToList();
        return safe.Select((name, i) =>
            safe.Count(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) > 1 ? $"{i + 1} {name}" : name).ToList();
    }
}
