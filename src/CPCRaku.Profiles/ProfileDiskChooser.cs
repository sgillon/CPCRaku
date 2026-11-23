using CPCRaku.Core.Files;

namespace CPCRaku.Profiles;

/// <summary>
/// A profile's disk-change rules, in front of the core's
/// <see cref="StandardDiskChooser"/>:
/// <list type="bullet">
/// <item>With <c>[Prompts]</c>: once the player has pressed a key or fire,
/// the last prompt the game printed puts in the disk it names. Otherwise the
/// disk stays in for a file on it, a file being written, or a disk check
/// (which must read the disk that's in, even a blank save disk). There's no
/// repeated-open rule: a game that asks for disks by name checks the same
/// disk again on purpose, after a menu say. Other files, only on another
/// disk, go to the standard rules. Prompts work the same way when the game
/// reads or writes a sector itself.</item>
/// <item>With <c>next disk on any press</c>: a press, then a check of which
/// disk is in, puts in the next disk. The check is either a small file
/// that's different on each disk (the next disk that has it), or the game
/// reading the disk's directory itself (the next disk).</item>
/// </list>
/// </summary>
/// <remarks>See docs/developer/profiles.md.</remarks>
public sealed class ProfileDiskChooser(GameProfile profile) : IDiskChooser
{
    /// <summary>The longest a disk check's file can be: one record.</summary>
    public const int DiskCheckMaxLength = 128;

    public GameProfile Profile { get; } = profile;

    public DiskChoice Choose(DiskRequest request)
    {
        if (request.PlayerPressed && Asked(request.Printed, request.GameDisks, request.SaveDisk) is { } asked) return asked;

        if (Profile.NextDiskOnAnyPress && request.PlayerPressed && !request.ForWriting && DiskCheck(request) is { } check)
        {
            var next = check.After(request.CurrentDisk);
            return DiskChoice.Insert(next.Disk, $"{next.FullName} was checked after a key press");
        }

        if (Profile.Prompts.Count > 0 && (request.ForWriting || request.OnCurrentDisk || DiskCheck(request) is not null))
            return DiskChoice.Keep;
        return DiskChoice.Pass;
    }

    public DiskChoice ChooseForSector(SectorRequest request)
    {
        if (request.PlayerPressed && Asked(request.Printed, request.GameDisks, request.SaveDisk) is { } asked) return asked;

        if (Profile.NextDiskOnAnyPress && request.PlayerPressed && request.DirectoryRead)
            return DiskChoice.Insert((request.CurrentDisk + 1) % request.Disks, "the directory was read after a key press");

        return DiskChoice.Pass;
    }

    /// <summary>The disk the last prompt printed asks for, if it's one there is.</summary>
    private DiskChoice? Asked(string printed, int gameDisks, int? saveDisk)
    {
        if (Profile.LatestPrompt(printed) is not { } prompt) return null;
        int? disk = prompt.Disk is { } n ? (n <= gameDisks ? n - 1 : null) : saveDisk;
        return disk is { } d ? DiskChoice.Insert(d, $"the game asked for {prompt.Describe()}") : null;
    }

    /// <summary>
    /// The file, if it's what games read to see which disk is in: on several
    /// disks, different on each, and no more than a record long.
    /// </summary>
    public static DiskCopies? DiskCheck(DiskRequest request) =>
        request.Files.FirstOrDefault(f =>
            f.Copies.Count > 1 && !f.Shared && f.Copies.All(c => c.Data.Length <= DiskCheckMaxLength));
}
