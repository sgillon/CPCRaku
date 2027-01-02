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

/// <summary>What the player and the game have done since the last file opened.</summary>
/// <param name="PlayerPressed">True if the player has pressed a key or fire. Keys typed for the player don't count.</param>
/// <param name="Printed">What the game printed through the firmware.</param>
public readonly record struct OpenContext(bool PlayerPressed = false, string? Printed = "")
{
    public string Printed { get; init; } = Printed ?? "";
}

/// <summary>
/// Every file on every disk, held in memory, plus the files the game has saved.
/// When a file is opened, the store's <see cref="Choosers"/> decide which disk
/// is in drive A, standing in for the player changing disks; the store then
/// finds the file.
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

    /// <summary>A name's copies, one per disk that has it, in disk order.</summary>
    private sealed class Entry
    {
        public List<StoredFile> Copies { get; } = [];

        /// <summary>On more than one disk, and the same everywhere.</summary>
        public bool Shared { get; set; }

        public StoredFile? On(int disk) => Copies.Find(c => c.Disk == disk);
    }

    /// <param name="disks">The disks in playlist order; the first starts in drive A.</param>
    /// <param name="savesFolder">Where saved files go (created when needed), or null to keep them in memory only.</param>
    /// <param name="saveDisk">
    /// The save disk, an index into <paramref name="disks"/>: the last one,
    /// a blank disk that stands in for the one a player would keep saved
    /// games on. Null for none.
    /// </param>
    public FileStore(IReadOnlyList<DskImage> disks, string? savesFolder = null, int? saveDisk = null)
    {
        if (saveDisk is { } s && s != disks.Count - 1)
            throw new ArgumentOutOfRangeException(nameof(saveDisk), "The save disk must be the last disk.");
        Disks = disks;
        SavesFolder = savesFolder;
        SaveDisk = saveDisk;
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
            entry.Shared = entry.Copies.Count > 1 && entry.Copies.All(c => c.Contents.AsSpan().SequenceEqual(entry.Copies[0].Contents));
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

    /// <summary>The save disk (see the constructor), or null.</summary>
    public int? SaveDisk { get; }

    /// <summary>How many of the game's own disks there are: all of them but the save disk.</summary>
    public int GameDisks => SaveDisk ?? Disks.Count;

    /// <summary>True if the save disk is in drive A.</summary>
    public bool SaveDiskIn => _currentDisk == SaveDisk;

    /// <summary>
    /// Decide, in turn, which disk is in drive A when a file is opened. The
    /// first that doesn't pass decides; if all pass, the disk stays. Starts
    /// with <see cref="StandardDiskChooser"/>; a game's own rules go in front.
    /// </summary>
    public List<IDiskChooser> Choosers { get; } = [new StandardDiskChooser()];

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

    /// <summary>
    /// Finds a file for reading. First the <see cref="Choosers"/> decide which
    /// disk is in; then the file comes from, in this order:
    /// <list type="number">
    /// <item>the save disk, if it's in and has the file</item>
    /// <item>a file the game saved</item>
    /// <item>a shared file (any disk's copy), or the disk in drive A</item>
    /// </list>
    /// A name without an extension tries blank, BAS and BIN at each step.
    /// </summary>
    /// <param name="defaultUser">The user number to use if the name doesn't give one.</param>
    /// <returns>The file, or null if it isn't there: AMSDOS then looks on the disk in drive A.</returns>
    public StoredFile? Open(AmsdosName name, int defaultUser = 0, OpenContext context = default)
    {
        int user = name.User ?? defaultUser;
        RefreshWrittenDisks();
        Choose(name, user, forWriting: false, context);
        var found = Find(user, name);
        _lastOpened = found is null ? null : new FileKey(found.User, found.Name, found.Extension);
        return found;
    }

    /// <summary>
    /// Lets the <see cref="Choosers"/> decide which disk is in before a file is
    /// written: the save disk, say, when the game has just asked for it.
    /// </summary>
    public void OpenForWriting(AmsdosName name, int defaultUser = 0, OpenContext context = default)
    {
        RefreshWrittenDisks();
        Choose(name, name.User ?? defaultUser, forWriting: true, context);
    }

    /// <summary>
    /// Puts a disk in drive A for the player (Page Up and Page Down), for
    /// games whose disk changes CPCRaku can't see. The disk stays for the
    /// game's next look at drive A: the choosers aren't asked then, so a key
    /// press or a check made again doesn't move it on. Only a file that isn't
    /// on it goes to the choosers as usual.
    /// </summary>
    /// <param name="disk">An index into <see cref="Disks"/>.</param>
    public void ChangeDiskByHand(int disk)
    {
        if ((uint)disk >= (uint)Disks.Count) throw new ArgumentOutOfRangeException(nameof(disk));
        _changedByHand = true;
        if (disk == _currentDisk) return;
        Log?.Invoke($"Disk {disk + 1} ({Disks[disk].Name}) is now in drive A: the player put it in.");
        CurrentDisk = disk;
    }

    private bool _changedByHand;

    private void Choose(AmsdosName name, int user, bool forWriting, OpenContext context)
    {
        _lastSectorRead = null;   // a file opened in between: not a sector read again
        var files = new List<DiskCopies>();
        foreach (string ext in name.Extensions)
        {
            var key = new FileKey(user, name.Name, ext);
            if (_files.TryGetValue(key, out var entry)) files.Add(new DiskCopies(ext, entry.Copies, entry.Shared, key == _lastOpened));
        }
        bool saved = name.Extensions.Any(ext => _saves.ContainsKey(new FileKey(user, name.Name, ext)));
        var request = new DiskRequest(name, user, forWriting, _currentDisk, GameDisks, SaveDisk, files, saved,
            context.PlayerPressed, context.Printed);

        // The player just put this disk in: it stays, if the file's on it (or
        // the game is writing, or the file isn't on any disk).
        bool byHand = _changedByHand;
        _changedByHand = false;
        if (byHand && (forWriting || saved || files.Count == 0 || request.OnCurrentDisk)) return;

        foreach (var chooser in Choosers)
        {
            var choice = chooser.Choose(request);
            if (choice.Kind == DiskChoiceKind.Pass) continue;
            if (choice.Kind == DiskChoiceKind.Insert) SwapTo(choice.Disk, choice.Reason ?? "chosen");
            return;
        }
    }

    /// <summary>
    /// Lets the <see cref="Choosers"/> decide which disk is in before the
    /// software reads or writes a sector of drive A itself.
    /// </summary>
    /// <param name="cylinder">The cylinder the drive's head is on.</param>
    /// <param name="sectorId">The sector ID asked for.</param>
    public void ChooseForSector(int cylinder, int head, byte sectorId, bool write, OpenContext context)
    {
        bool readAgain = !write && _lastSectorRead == (_currentDisk, cylinder, head, sectorId);
        if (_changedByHand) _changedByHand = false;   // the disk the player put in stays (see ChangeDiskByHand)
        else AskForSector(cylinder, head, sectorId, write, readAgain, context);
        _lastSectorRead = write ? null : (_currentDisk, cylinder, head, sectorId);
    }

    /// <summary>
    /// The last sector read, for the read-again rule: the disk it was read
    /// from, and where. A write, or a file opened, clears it.
    /// </summary>
    private (int Disk, int Cylinder, int Head, byte SectorId)? _lastSectorRead;

    private void AskForSector(int cylinder, int head, byte sectorId, bool write, bool readAgain, OpenContext context)
    {
        var format = AmsdosDirectory.FormatOf(Disks[_currentDisk]);
        bool directory = !write && head == 0 && format switch
        {
            DiskFormat.Data => cylinder == 0 && sectorId is >= 0xC1 and <= 0xC4,
            DiskFormat.System => cylinder == 2 && sectorId is >= 0x41 and <= 0x44,
            _ => false,
        };
        var request = new SectorRequest(cylinder, head, sectorId, write, directory, _currentDisk, Disks.Count, SaveDisk,
            GameDisks, context.PlayerPressed, context.Printed, readAgain,
            readAgain ? GameDisksDifferingAt(cylinder, head) : []);
        foreach (var chooser in Choosers)
        {
            var choice = chooser.ChooseForSector(request);
            if (choice.Kind == DiskChoiceKind.Pass) continue;
            if (choice.Kind == DiskChoiceKind.Insert) SwapTo(choice.Disk, choice.Reason ?? "chosen");
            return;
        }
    }

    /// <summary>The game disks, other than the current one, whose track at this cylinder and head differs from its.</summary>
    private List<int> GameDisksDifferingAt(int cylinder, int head)
    {
        var here = TrackOf(Disks[_currentDisk], cylinder, head);
        var differing = new List<int>();
        for (int d = 0; d < GameDisks; d++)
            if (d != _currentDisk && !SameTrack(here, TrackOf(Disks[d], cylinder, head))) differing.Add(d);
        return differing;
    }

    /// <summary>The track a drive's head reads: a single-sided disk has only side 0, as in <see cref="Storage.Fdc765"/>.</summary>
    private static DskTrack TrackOf(DskImage disk, int cylinder, int head) =>
        disk.Track(cylinder, disk.Sides > 1 ? head : 0);

    /// <summary>True if two tracks have the same sectors, in the same order, with the same data.</summary>
    private static bool SameTrack(DskTrack a, DskTrack b) =>
        a.Sectors.Count == b.Sectors.Count && a.Sectors.Zip(b.Sectors).All(pair =>
            pair.First.C == pair.Second.C && pair.First.H == pair.Second.H && pair.First.R == pair.Second.R
            && pair.First.N == pair.Second.N
            && pair.First.Copies.FirstOrDefault().AsSpan().SequenceEqual(pair.Second.Copies.FirstOrDefault()));

    /// <summary>
    /// Which disk is in drive A and what the disk choices go by. The files
    /// come from the disks (put back first, by the machine); files saved to
    /// the saves folder stay as they are.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_currentDisk);
        w.Write(_lastOpened is not null);
        if (_lastOpened is { } opened)
        {
            w.Write(opened.User);
            w.Write(opened.Name);
            w.Write(opened.Extension);
        }
        w.Write(_changedByHand);
        w.Write(_lastSectorRead is not null);
        if (_lastSectorRead is { } read)
        {
            w.Write(read.Disk);
            w.Write(read.Cylinder);
            w.Write(read.Head);
            w.Write(read.SectorId);
        }
    }

    /// <summary>Puts back what <see cref="SaveState"/> kept. The disk in drive A changes without <see cref="CurrentDiskChanged"/>.</summary>
    internal void LoadState(State.StateReader r)
    {
        _currentDisk = r.ReadInt(0, Disks.Count - 1);
        _lastOpened = r.ReadBoolean() ? new FileKey(r.ReadInt32(), r.ReadString(), r.ReadString()) : null;
        _changedByHand = r.ReadBoolean();
        _lastSectorRead = r.ReadBoolean() ? (r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte()) : null;
        RefreshWrittenDisks();
    }

    private StoredFile? Find(int user, AmsdosName name)
    {
        if (SaveDiskIn)
        {
            foreach (string ext in name.Extensions)
                if (_files.TryGetValue(new FileKey(user, name.Name, ext), out var entry) && entry.On(_currentDisk) is { } onSaveDisk)
                    return onSaveDisk;
        }

        foreach (string ext in name.Extensions)
            if (_saves.TryGetValue(new FileKey(user, name.Name, ext), out var saved)) return saved;

        foreach (string ext in name.Extensions)
        {
            if (!_files.TryGetValue(new FileKey(user, name.Name, ext), out var entry)) continue;
            if (entry.Shared) return entry.On(_currentDisk) ?? entry.Copies[0];
            if (entry.On(_currentDisk) is { } here) return here;
        }
        return null;
    }

    private void SwapTo(int disk, string reason)
    {
        if ((uint)disk >= (uint)Disks.Count) throw new InvalidOperationException($"A disk chooser asked for disk {disk + 1}, and there are {Disks.Count}.");
        if (disk == _currentDisk) return;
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
