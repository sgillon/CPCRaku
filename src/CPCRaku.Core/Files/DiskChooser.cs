namespace CPCRaku.Core.Files;

/// <summary>
/// Decides which disk is in drive A when a game opens a file, or reads or
/// writes a sector itself: stands in for the player changing disks. The
/// <see cref="FileStore"/> asks its choosers in turn, and the first that
/// doesn't pass decides.
/// </summary>
/// <remarks>
/// The core has one, <see cref="StandardDiskChooser"/>, with the rules every
/// game gets. Rules for particular games (profiles) live outside the core and
/// go in front of it. See docs/developer/file-layer.md.
/// </remarks>
public interface IDiskChooser
{
    /// <summary>A file is being opened.</summary>
    DiskChoice Choose(DiskRequest request);

    /// <summary>The software is about to read or write a sector itself, with the disk controller.</summary>
    DiskChoice ChooseForSector(SectorRequest request) => DiskChoice.Pass;
}

/// <summary>
/// The software reading or writing a sector of drive A itself, with the disk
/// controller, and what's happened since the last file opened or sector read.
/// </summary>
/// <param name="Cylinder">The cylinder the drive's head is on.</param>
/// <param name="SectorId">The sector ID asked for.</param>
/// <param name="Write">True for a write.</param>
/// <param name="DirectoryRead">
/// True if it reads the directory of the disk in drive A (its first four
/// sectors), as software does to see which disk is in.
/// </param>
/// <param name="CurrentDisk">The disk in drive A: an index into the store's disks.</param>
/// <param name="Disks">How many disks there are, the save disk (if any) included.</param>
/// <param name="SaveDisk">The save disk's index, or null if there's no save disk.</param>
/// <param name="GameDisks">How many of the game's own disks there are.</param>
/// <param name="PlayerPressed">True if the player has pressed a key or fire since the last file opened or sector read.</param>
/// <param name="Printed">What the game printed through the firmware since then.</param>
/// <param name="ReadAgain">
/// True if it reads the same sector (cylinder, head and ID) of the same disk
/// as the last sector read, with no file opened in between: as games do when
/// they check which disk is in, and check again after asking for another.
/// </param>
/// <param name="DiffersOn">
/// For a read again, the other game disks (not the save disk) whose track
/// there isn't the same as the current disk's, in disk order. Empty
/// otherwise.
/// </param>
public sealed record SectorRequest(
    int Cylinder,
    int Head,
    byte SectorId,
    bool Write,
    bool DirectoryRead,
    int CurrentDisk,
    int Disks,
    int? SaveDisk,
    int GameDisks,
    bool PlayerPressed,
    string Printed,
    bool ReadAgain,
    IReadOnlyList<int> DiffersOn);

/// <summary>A file the game is opening, and what's happened since it last opened one.</summary>
/// <param name="Name">The name asked for. Without an extension, AMSDOS tries blank, BAS and BIN.</param>
/// <param name="User">The user number it's looked for under.</param>
/// <param name="ForWriting">True for a file being written; false for one being read.</param>
/// <param name="CurrentDisk">The disk in drive A: an index into the store's disks.</param>
/// <param name="GameDisks">How many of the game's own disks there are; the save disk, if any, comes after them.</param>
/// <param name="SaveDisk">The save disk's index, or null if there's no save disk.</param>
/// <param name="Files">The disks' copies of each name AMSDOS would try, in the order it tries them. Empty if no disk has the file.</param>
/// <param name="Saved">True if the game saved the file earlier, so it comes from the saves folder whatever disk is in (unless the save disk is in, and has it).</param>
/// <param name="PlayerPressed">True if the player has pressed a key or fire since the last file opened. Keys typed for the player don't count.</param>
/// <param name="Printed">What the game printed through the firmware (TXT OUTPUT) since the last file opened, as the bytes it printed.</param>
public sealed record DiskRequest(
    AmsdosName Name,
    int User,
    bool ForWriting,
    int CurrentDisk,
    int GameDisks,
    int? SaveDisk,
    IReadOnlyList<DiskCopies> Files,
    bool Saved,
    bool PlayerPressed,
    string Printed)
{
    /// <summary>True if the disk in drive A has the file.</summary>
    public bool OnCurrentDisk => Files.Any(f => f.On(CurrentDisk) is not null);
}

/// <summary>A name's copies on the disks, in disk order.</summary>
/// <param name="Shared">True if it's on several disks and the same on each, so any copy will do.</param>
/// <param name="OpenedLast">True if it was the last file opened.</param>
public sealed record DiskCopies(string Extension, IReadOnlyList<StoredFile> Copies, bool Shared, bool OpenedLast)
{
    public StoredFile? On(int disk) => Copies.FirstOrDefault(c => c.Disk == disk);

    /// <summary>The first copy on a disk after <paramref name="disk"/>, round to the first again.</summary>
    public StoredFile After(int disk) => Copies.FirstOrDefault(c => c.Disk > disk) ?? Copies[0];
}

public enum DiskChoiceKind
{
    /// <summary>No view: ask the next chooser.</summary>
    Pass,

    /// <summary>Leave the disk that's in.</summary>
    Keep,

    /// <summary>Put in <see cref="DiskChoice.Disk"/>.</summary>
    Insert,
}

/// <param name="Disk">For <see cref="DiskChoiceKind.Insert"/>, the disk to put in.</param>
/// <param name="Reason">For <see cref="DiskChoiceKind.Insert"/>, why, for the log: "the game asked for disk 2".</param>
public readonly record struct DiskChoice(DiskChoiceKind Kind, int Disk = -1, string? Reason = null)
{
    public static DiskChoice Pass => new(DiskChoiceKind.Pass);
    public static DiskChoice Keep => new(DiskChoiceKind.Keep);
    public static DiskChoice Insert(int disk, string reason) => new(DiskChoiceKind.Insert, disk, reason);
}

/// <summary>
/// The rules every game gets, chosen to be safe for any game:
/// <list type="number">
/// <item>A file on the disk that's in comes from that disk. A shared file
/// (the same on every disk that has it), or one the game saved, needs no
/// change.</item>
/// <item>A file opened twice in a row comes from the next disk that has it
/// the second time: the game didn't like the first copy (the repeated-open
/// rule).</item>
/// <item>A file that isn't on the disk that's in puts in the first disk that
/// has it.</item>
/// <item>A sector read again straight after it was read, with a press in
/// between, comes from the next game disk whose track there is different:
/// the game checked which disk was in, didn't like it, asked for another,
/// and checked again (the read-again rule).</item>
/// </list>
/// Files being written leave the disk where it is, and so do other sector
/// reads and writes.
/// </summary>
public sealed class StandardDiskChooser : IDiskChooser
{
    public DiskChoice ChooseForSector(SectorRequest request)
    {
        if (!request.ReadAgain || !request.PlayerPressed || request.DiffersOn.Count == 0
            || request.CurrentDisk >= request.GameDisks) return DiskChoice.Keep;
        int next = request.DiffersOn.FirstOrDefault(d => d > request.CurrentDisk, request.DiffersOn[0]);
        return DiskChoice.Insert(next,
            $"the game read track {request.Cylinder}'s sector &{request.SectorId:X2} again after a press, and this disk's track {request.Cylinder} is different");
    }

    public DiskChoice Choose(DiskRequest request)
    {
        if (request.ForWriting || request.Saved) return DiskChoice.Keep;
        foreach (var file in request.Files)
        {
            if (file.Shared) return DiskChoice.Keep;
            if (file.On(request.CurrentDisk) is null) continue;
            if (file.OpenedLast && file.Copies.Count > 1)
            {
                var next = file.After(request.CurrentDisk);
                return DiskChoice.Insert(next.Disk, $"{next.FullName} was opened again");
            }
            return DiskChoice.Keep;
        }
        if (request.Files.Count == 0) return DiskChoice.Keep;   // AMSDOS looks, and reports "not found"
        var copy = request.Files[0].Copies[0];
        return DiskChoice.Insert(copy.Disk, $"{copy.FullName} is on it");
    }
}
