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
/// disk, go to the standard rules.</item>
/// <item>With <c>next disk on any press</c>: a press, then a check of a small
/// file that's different on each disk, puts in the next disk that has it.</item>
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
        if (request.PlayerPressed && Profile.LatestPrompt(request.Printed) is { } prompt)
        {
            int? disk = prompt.Disk is { } n ? (n <= request.GameDisks ? n - 1 : null) : request.SaveDisk;
            if (disk is { } d) return DiskChoice.Insert(d, $"the game asked for {prompt.Describe()}");
        }

        if (Profile.NextDiskOnAnyPress && request.PlayerPressed && !request.ForWriting && DiskCheck(request) is { } check)
        {
            var next = check.After(request.CurrentDisk);
            return DiskChoice.Insert(next.Disk, $"{next.FullName} was checked after a key press");
        }

        if (Profile.Prompts.Count > 0 && (request.ForWriting || request.OnCurrentDisk || DiskCheck(request) is not null))
            return DiskChoice.Keep;
        return DiskChoice.Pass;
    }

    /// <summary>
    /// The file, if it's what games read to see which disk is in: on several
    /// disks, different on each, and no more than a record long.
    /// </summary>
    public static DiskCopies? DiskCheck(DiskRequest request) =>
        request.Files.FirstOrDefault(f =>
            f.Copies.Count > 1 && !f.Shared && f.Copies.All(c => c.Data.Length <= DiskCheckMaxLength));
}
