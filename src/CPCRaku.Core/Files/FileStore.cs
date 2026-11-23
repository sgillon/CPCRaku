using CPCRaku.Core.Media;

namespace CPCRaku.Core.Files;

/// <summary>A file in the store: from a disk, or saved by the game.</summary>
/// <param name="Disk">The disk it's on (an index into <see cref="FileStore.Disks"/>), or -1 for a saved file.</param>
public sealed record StoredFile(int User, string Name, string Extension, byte[] Contents, int Disk)
{
    public bool HasHeader => AmsdosHeader.IsPresent(Contents);

    /// <summary>The contents after the header (if any), cut to the header's length.</summary>
    public ReadOnlySpan<byte> Data
    {
        get
        {
            if (!HasHeader) return Contents;
            int length = Math.Min(AmsdosHeader.Length(Contents), Contents.Length - AmsdosHeader.Size);
            return Contents.AsSpan(AmsdosHeader.Size, length);
        }
    }

    public string FullName => Extension.Length > 0 ? $"{Name}.{Extension}" : Name;

    public override string ToString() => FullName;
}

/// <summary>
/// Every file on every disk, held in memory, plus the files the game has saved.
/// Opening a file follows the current-disk rules, which stand in for the player
/// swapping disks.
/// </summary>
/// <remarks>See docs/developer/file-layer.md.</remarks>
public sealed class FileStore
{
    private readonly Dictionary<FileKey, Entry> _files = [];
    private readonly Dictionary<FileKey, StoredFile> _saves = [];
    private FileKey? _lastOpened;
    private readonly long[] _indexedWrites;
    private int _currentDisk;

    private readonly record struct FileKey(int User, string Name, string Extension);

    /// <summary>The longest a disk-identity file can be: one record.</summary>
    private const int IdentityMaxLength = 128;

    /// <summary>A name's copies, one per disk that has it, in disk order.</summary>
    private sealed class Entry
    {
        public List<StoredFile> Copies { get; } = [];

        /// <summary>On more than one disk, and the same everywhere.</summary>
        public bool Shared { get; set; }

        /// <summary>
        /// On more than one disk, different on each, and no more than a record
        /// long: what games check to see which disk is in.
        /// </summary>
        public bool Identity { get; set; }

        public StoredFile? On(int disk) => Copies.Find(c => c.Disk == disk);
    }

    /// <param name="disks">The disks in playlist order; the first starts in drive A.</param>
    /// <param name="savesFolder">Where saved files go (created when needed), or null to keep them in memory only.</param>
    public FileStore(IReadOnlyList<DskImage> disks, string? savesFolder = null)
    {
        Disks = disks;
        SavesFolder = savesFolder;
        _indexedWrites = new long[disks.Count];
        for (int d = 0; d < disks.Count; d++) Index(d);
        Classify();
        LoadSaves();
    }

    /// <summary>Adds disk <paramref name="d"/>'s readable files.</summary>
    private void Index(int d)
    {
        var disk = Disks[d];
        _indexedWrites[d] = disk.Writes;
        var directory = AmsdosDirectory.Read(disk);
        foreach (var file in directory.Files)
        {
            if (directory.ReadContents(disk, file) is not { } contents) continue;
            var key = new FileKey(file.User, file.Name, file.Extension);
            if (!_files.TryGetValue(key, out var entry)) _files[key] = entry = new Entry();
            entry.Copies.Add(new StoredFile(file.User, file.Name, file.Extension, contents, d));
            entry.Copies.Sort((a, b) => a.Disk.CompareTo(b.Disk));
        }
    }

    private void Classify()
    {
        foreach (var entry in _files.Values)
        {
            entry.Shared = entry.Copies.Count > 1 && entry.Copies.All(c => c.Contents.AsSpan().SequenceEqual(entry.Copies[0].Contents));
            entry.Identity = entry.Copies.Count > 1 && !entry.Shared && entry.Copies.All(c => c.Data.Length <= IdentityMaxLength);
        }
    }

    /// <summary>
    /// Reads again any disk the software has written sectors to (with its own
    /// disk code, or through AMSDOS when a call wasn't trapped), so the store
    /// holds what's on it now.
    /// </summary>
    private void RefreshWrittenDisks()
    {
        bool changed = false;
        for (int d = 0; d < Disks.Count; d++)
        {
            if (Disks[d].Writes == _indexedWrites[d]) continue;
            foreach (var (key, entry) in _files.ToList())
            {
                entry.Copies.RemoveAll(c => c.Disk == d);
                if (entry.Copies.Count == 0) _files.Remove(key);
            }
            Index(d);
            changed = true;
        }
        if (changed) Classify();
    }

    public IReadOnlyList<DskImage> Disks { get; }

    public string? SavesFolder { get; }

    /// <summary>Reports each change of the current disk, and other things worth logging.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Raised when <see cref="CurrentDisk"/> changes, with the new index.</summary>
    public event Action<int>? CurrentDiskChanged;

    /// <summary>The disk notionally in drive A: an index into <see cref="Disks"/>.</summary>
    public int CurrentDisk
    {
        get => _currentDisk;
        set
        {
            if (value == _currentDisk) return;
            if ((uint)value >= (uint)Disks.Count) throw new ArgumentOutOfRangeException(nameof(value));
            _currentDisk = value;
            CurrentDiskChanged?.Invoke(value);
        }
    }

    /// <summary>All the files from the disks: each disk's copy, for names on several.</summary>
    public IEnumerable<StoredFile> DiskFiles => _files.Values.SelectMany(e => e.Copies);

    /// <summary>Files the game has saved, this run or before.</summary>
    public IEnumerable<StoredFile> SavedFiles => _saves.Values;

    /// <summary>True if the name is on several disks, identical on each.</summary>
    public bool IsShared(int user, string name, string extension) =>
        _files.TryGetValue(new FileKey(user, name, extension), out var e) && e.Shared;

    /// <summary>True if the name is a disk-identity file: on several disks, different on each, and a record or less.</summary>
    public bool IsIdentity(int user, string name, string extension) =>
        _files.TryGetValue(new FileKey(user, name, extension), out var e) && e.Identity;

    /// <summary>
    /// Finds a file for reading, as AMSDOS would if the player always had the
    /// right disk in:
    /// <list type="number">
    /// <item>a file the game saved</item>
    /// <item>a shared file, or one on the current disk</item>
    /// <item>one on another disk, which becomes the current disk</item>
    /// </list>
    /// A name without an extension tries blank, BAS and BIN at each step.
    /// Two rules stand in for the player changing disks when a game checks
    /// which disk is in, as "insert disk 2, then press fire" prompts do:
    /// <list type="bullet">
    /// <item>opening a disk-identity file just after the player pressed a key
    /// or fire moves on to the next disk that has it</item>
    /// <item>opening a disk-specific file twice in a row moves on to the next
    /// disk that has it (the repeated-open rule)</item>
    /// </list>
    /// </summary>
    /// <param name="defaultUser">The user number to use if the name doesn't give one.</param>
    /// <param name="afterInput">True if the player has pressed a key or fire since the last file call.</param>
    /// <returns>The file, or null if no disk has it.</returns>
    public StoredFile? Open(AmsdosName name, int defaultUser = 0, bool afterInput = false)
    {
        int user = name.User ?? defaultUser;
        RefreshWrittenDisks();
        var found = Find(user, name, afterInput);
        _lastOpened = found is null ? null : new FileKey(found.User, found.Name, found.Extension);
        return found;
    }

    private StoredFile? Find(int user, AmsdosName name, bool afterInput)
    {
        foreach (string ext in name.Extensions)
            if (_saves.TryGetValue(new FileKey(user, name.Name, ext), out var saved)) return saved;

        foreach (string ext in name.Extensions)
        {
            var key = new FileKey(user, name.Name, ext);
            if (!_files.TryGetValue(key, out var entry)) continue;
            if (entry.Shared) return entry.On(_currentDisk) ?? entry.Copies[0];
            if (entry.On(_currentDisk) is not { } here) continue;
            bool again = key == _lastOpened && entry.Copies.Count > 1;
            if (again || afterInput && entry.Identity)
            {
                // Asked for again straight away, the game didn't like this disk's
                // copy; or the player has just answered an "insert disk" prompt.
                var next = entry.Copies.FirstOrDefault(c => c.Disk > _currentDisk) ?? entry.Copies[0];
                SwapTo(next.Disk, again ? $"{next.FullName} was opened again" : $"{next.FullName} was checked after a key press");
                return next;
            }
            return here;
        }

        foreach (string ext in name.Extensions)
        {
            if (!_files.TryGetValue(new FileKey(user, name.Name, ext), out var entry)) continue;
            var copy = entry.Copies[0];
            SwapTo(copy.Disk, $"{copy.FullName} is on it");
            return copy;
        }
        return null;
    }

    private void SwapTo(int disk, string reason)
    {
        Log?.Invoke($"Disk {disk + 1} ({Disks[disk].Name}) is now in drive A: {reason}.");
        CurrentDisk = disk;
    }

    /// <summary>Stores a file the game has written, and writes it to the saves folder.</summary>
    /// <param name="contents">The file as AMSDOS would write it: header first, unless it's ASCII.</param>
    /// <exception cref="IOException">The saves folder can't be written.</exception>
    public void Save(int user, string name, string extension, byte[] contents)
    {
        var file = new StoredFile(user, name, extension, contents, -1);
        _saves[new FileKey(user, name, extension)] = file;
        if (SavesFolder is null) return;
        Directory.CreateDirectory(SavesFolder);
        File.WriteAllBytes(Path.Combine(SavesFolder, HostName(user, file.FullName)), contents);
        Log?.Invoke($"Saved {file.FullName} to {SavesFolder}.");
    }

    /// <summary>The host file name: NAME.EXT, with the user number in front for users other than 0.</summary>
    private static string HostName(int user, string fullName) => user == 0 ? fullName : $"{user}_{fullName}";

    private void LoadSaves()
    {
        if (SavesFolder is null || !Directory.Exists(SavesFolder)) return;
        foreach (string path in Directory.EnumerateFiles(SavesFolder))
        {
            string fileName = Path.GetFileName(path);
            int user = 0;
            int underscore = fileName.IndexOf('_');
            if (underscore is 1 or 2 && int.TryParse(fileName[..underscore], out int u) && u <= 15)
            {
                user = u;
                fileName = fileName[(underscore + 1)..];
            }
            if (AmsdosName.Parse(fileName) is not { User: null, Drive: null } name) continue;
            if (!string.Equals(name.ToString(), fileName, StringComparison.OrdinalIgnoreCase)) continue;   // spaces, say
            _saves[new FileKey(user, name.Name, name.Extension ?? "")] =
                new StoredFile(user, name.Name, name.Extension ?? "", File.ReadAllBytes(path), -1);
        }
    }
}
