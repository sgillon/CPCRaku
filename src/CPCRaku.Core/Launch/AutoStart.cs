using System.Text;
using System.Text.RegularExpressions;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;

namespace CPCRaku.Core.Launch;

/// <summary>What autostart types, and which rule chose it.</summary>
/// <param name="Command">The text to type, ending in RETURN; null to type nothing.</param>
/// <param name="Reason">Why, for the log.</param>
/// <param name="Notice">What to tell the player, when the choice is only a fallback.</param>
public sealed record AutoStartChoice(string? Command, string Reason, string? Notice = null);

/// <summary>
/// Chooses what to type to start the software on a disk: the rules from the
/// feasibility document, the first that matches winning.
/// </summary>
/// <remarks>See docs/developer/autostart.md.</remarks>
public static partial class AutoStart
{
    private static readonly string[] CheatPrefixes = ["POKE", "CHEAT", "TRAIN", "HACK"];
    private static readonly string[] CheatExtensions = ["POK", "BAK"];
    private static readonly string[] Runnable = ["", "BAS", "BIN"];

    /// <summary>
    /// Chooses the command for a disk.
    /// </summary>
    /// <param name="disk">The disk in drive A.</param>
    /// <param name="imageName">The image's file name (inside a zip, the entry's), for the name match.</param>
    /// <param name="run">The <c>--run</c> option: a file name, <c>cpm</c>, <c>none</c>, or null for automatic.</param>
    public static AutoStartChoice Choose(DskImage disk, string imageName, string? run = null)
    {
        // 1. Told what to run.
        if (run is not null)
        {
            return run.ToLowerInvariant() switch
            {
                "none" => new AutoStartChoice(null, "--run=none: boot only"),
                "cpm" => new AutoStartChoice("|CPM\n", "--run=cpm"),
                _ => new AutoStartChoice(RunCommand(run.ToUpperInvariant()), $"--run={run}"),
            };
        }

        var directory = AmsdosDirectory.Read(disk);
        var files = directory.Files.Where(f => f.User == 0 && !f.Hidden && !IsCheat(f)).ToList();
        var runnable = files.Where(f => Runnable.Contains(f.Extension)).ToList();

        // 2. A system disk with nothing AMSDOS can run: CP/M, whose boot starts the game.
        if (directory.Format == DiskFormat.System && runnable.Count == 0)
            return new AutoStartChoice("|CPM\n", "a system format disk with no BASIC or binary files: CP/M");
        if (directory.Format == DiskFormat.Unknown && directory.Files.Count == 0 && IsCpmBootable(disk))
            return new AutoStartChoice("|CPM\n", "no AMSDOS directory, but a CP/M boot sector");

        // 3. DISC or DISK: AMSDOS tries a blank extension, then .BAS, then .BIN.
        // Hidden counts here: RUN"DISC runs a hidden file (The Shadows of Sergoth's).
        if (directory.Files.FirstOrDefault(f => f.User == 0 && !IsCheat(f) && f.Name is "DISC" or "DISK"
                && Runnable.Contains(f.Extension)) is { } disc)
            return new AutoStartChoice(RunCommand(disc.Name), $"{disc.FullName}: the conventional loader name");

        // 4. One BASIC program.
        var basic = runnable.Where(f => f.Extension == "BAS").ToList();
        if (basic.Count == 1)
            return new AutoStartChoice(RunCommand(basic[0].FullName), $"{basic[0].FullName}: the only BASIC program");

        // 5. A file named like the image.
        string normalised = NormaliseImageName(imageName);
        var named = runnable
            .Where(f => NamedLike(f.Name, normalised))
            .OrderByDescending(f => f.Name.Length)
            .ThenBy(f => Array.IndexOf(["BAS", "BIN", ""], f.Extension))
            .FirstOrDefault();
        if (named is not null)
            return new AutoStartChoice(RunCommand(named.FullName), $"{named.FullName}: named like the image");

        // 6. One binary file.
        var binary = runnable.Where(f => f.Extension == "BIN").ToList();
        if (binary.Count == 1)
            return new AutoStartChoice(RunCommand(binary[0].FullName), $"{binary[0].FullName}: the only binary file");

        // 7. One file with a blank extension.
        var blank = runnable.Where(f => f.Extension == "").ToList();
        if (blank.Count == 1)
            return new AutoStartChoice(RunCommand(blank[0].Name), $"{blank[0].Name}: the only file with no extension");

        // 8. List the files and leave it to the player.
        return new AutoStartChoice("CAT\n", "no rule matched: listing the files", NoRuleNotice);
    }

    /// <summary>What the player is told when CPCRaku can't tell what to start.</summary>
    public const string NoRuleNotice =
        "CPCRaku couldn't tell which file starts this game, so it has listed the disk's files. " +
        "Type RUN\"NAME for the one to start, or add a game profile or --run=NAME.";

    /// <summary>
    /// Chooses the command for a tape: <c>RUN"</c>, which runs the first file
    /// on it (or the one named). A machine with AMSDOS (the 6128, or the 464 +
    /// DDI-1) needs <c>|TAPE</c> first, to switch
    /// file calls from the disk to the tape.
    /// </summary>
    /// <remarks>
    /// Not <c>RUN"!</c>, though it would skip "Press PLAY then any key" (the
    /// machine answers that itself): Gauntlet's loader runs code left on the
    /// stack by loading with the tape messages on, and resets the CPC without
    /// them.
    /// </remarks>
    /// <param name="model">The machine.</param>
    /// <param name="run">The <c>--run</c> option: a file name, <c>none</c>, or null for the first file.</param>
    public static AutoStartChoice ChooseForTape(CpcModel model, string? run = null)
    {
        if (run?.ToLowerInvariant() == "none") return new AutoStartChoice(null, "--run=none: boot only");
        string tape = model.HasDiskDrive() ? "|TAPE\n" : "";
        return run is null
            ? new AutoStartChoice($"{tape}RUN\"\n", "the first file on the tape")
            : new AutoStartChoice($"{tape}RUN\"{run.ToUpperInvariant()}\n", $"--run={run}");
    }

    /// <summary><c>RUN"NAME</c>: it runs BASIC and binary files alike.</summary>
    private static string RunCommand(string fileName) => $"RUN\"{fileName}\n";

    /// <summary>
    /// True if a file's name is the start of the image's name (BRUCELEE for
    /// BRUCELEE), or its start and end with the middle left out (SUMMER2 for
    /// SUMMERGAMES2, as sequels are often shortened). Either way, at least
    /// four letters of the start.
    /// </summary>
    private static bool NamedLike(string fileName, string normalised)
    {
        if (fileName.Length < 4) return false;
        if (normalised.StartsWith(fileName, StringComparison.Ordinal)) return true;
        if (fileName.Length >= normalised.Length) return false;
        for (int start = 4; start < fileName.Length; start++)
            if (normalised.StartsWith(fileName[..start], StringComparison.Ordinal)
                && normalised.EndsWith(fileName[start..], StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool IsCheat(AmsdosFile file) =>
        CheatPrefixes.Any(p => file.Name.StartsWith(p, StringComparison.Ordinal)) || CheatExtensions.Contains(file.Extension);

    /// <summary>
    /// The image name for matching: bracketed and parenthesised parts removed,
    /// then everything but letters and digits, upper-cased.
    /// "Bruce Lee (1984)(US Gold)[t SJG].dsk" becomes BRUCELEE.
    /// </summary>
    public static string NormaliseImageName(string imageName)
    {
        string name = Path.GetFileNameWithoutExtension(imageName);
        name = Brackets().Replace(name, "");
        var result = new StringBuilder();
        foreach (char c in name)
            if (char.IsAsciiLetterOrDigit(c)) result.Append(char.ToUpperInvariant(c));
        return result.ToString();
    }

    /// <summary>A disk whose first track holds a CP/M boot sector (&amp;41 on a system disk).</summary>
    private static bool IsCpmBootable(DskImage disk) => disk.Track(0, 0).Sectors.Any(s => s.R == 0x41);

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Brackets();
}
