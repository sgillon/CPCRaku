using System.Globalization;
using CPCRaku.Core;
using CPCRaku.Core.Files;

namespace CPCRaku.Profiles;

/// <summary>How a game saves.</summary>
public enum SavingMethod
{
    /// <summary>To files, which go to <c>saves\&lt;name&gt;\</c> (and sector writes to its <c>disks</c> folder). The default.</summary>
    Files,

    /// <summary>To a disk of its own, which it asks for: it gets a blank one.</summary>
    SaveDisk,
}

/// <summary>A file that must be on a game's disks for its profile to be used.</summary>
/// <param name="Name">NAME.EXT, in capitals (NAME alone for a blank extension).</param>
/// <param name="Crc">The CRC-32 of its data (after any header), or null to match any version.</param>
public sealed record MatchFile(string Name, uint? Crc);

/// <summary>Text a game prints to ask for a disk, and the disk it means.</summary>
/// <param name="Text">The text, in capitals with single spaces (see <see cref="GameProfile.Normalise"/>).</param>
/// <param name="Disk">The game disk asked for, from 1; or null for the save disk.</param>
public sealed record PromptRule(string Text, int? Disk)
{
    public bool SaveDisk => Disk is null;

    public string Describe() => Disk is { } n ? $"disk {n}" : "the save disk";
}

/// <summary>
/// What CPCRaku knows about one game, from a profile file: how to recognise
/// it, how it saves, and how it asks for disks.
/// </summary>
/// <remarks>See docs/developer/profiles.md, and profiles\_template.ini for the format.</remarks>
public sealed class GameProfile
{
    public required string Name { get; init; }

    /// <summary>The profile file it came from.</summary>
    public required string Path { get; init; }

    public IReadOnlyList<MatchFile> Match { get; init; } = [];

    public SavingMethod Saving { get; init; } = SavingMethod.Files;

    public IReadOnlyList<PromptRule> Prompts { get; init; } = [];

    /// <summary>
    /// Put in the next disk when the player presses a key or fire and the game
    /// then checks a small file that's different on each disk: for games that
    /// draw their own prompts, which <see cref="Prompts"/> can't see.
    /// </summary>
    public bool NextDiskOnAnyPress { get; init; }

    /// <summary>True if every file in <see cref="Match"/> is among <paramref name="files"/> (with the right checksum, where one's given).</summary>
    public bool Matches(IEnumerable<StoredFile> files)
    {
        if (Match.Count == 0) return false;
        var byName = files.ToLookup(f => f.FullName, StringComparer.OrdinalIgnoreCase);
        return Match.All(m => byName[m.Name].Any(f => m.Crc is not { } crc || Checksum(f) == crc));
    }

    /// <summary>The checksum <c>[Match]</c> uses: the CRC-32 of the file's data, after any header.</summary>
    public static uint Checksum(StoredFile file) => Crc32.Of(file.Data);

    /// <summary>
    /// Printed text, or a prompt's text, as prompts are compared: bit 7
    /// ignored (some games mark line ends with it), control codes as spaces,
    /// capitals, and runs of spaces as one.
    /// </summary>
    public static string Normalise(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            char ch = (char)(c & 0x7F);
            ch = ch < ' ' || ch == 0x7F ? ' ' : char.ToUpperInvariant(ch);
            if (ch == ' ' && (result.Length == 0 || result[^1] == ' ')) continue;
            result.Append(ch);
        }
        return result.ToString().TrimEnd();
    }

    /// <summary>The prompt the game printed last, if any of this profile's are in <paramref name="printed"/>.</summary>
    public PromptRule? LatestPrompt(string printed)
    {
        string text = Normalise(printed);
        PromptRule? best = null;
        int bestEnd = -1;
        foreach (var rule in Prompts)
        {
            int at = text.LastIndexOf(rule.Text, StringComparison.Ordinal);
            if (at < 0) continue;
            int end = at + rule.Text.Length;
            if (end > bestEnd || end == bestEnd && rule.Text.Length > best!.Text.Length)
            {
                best = rule;
                bestEnd = end;
            }
        }
        return best;
    }

    /// <summary>Reads a profile file.</summary>
    /// <param name="warn">Told about anything in it that CPCRaku doesn't understand, which is then skipped.</param>
    /// <exception cref="IOException">The file can't be read.</exception>
    public static GameProfile Load(string path, Action<string> warn) =>
        Parse(File.ReadAllText(path), path, warn);

    public static GameProfile Parse(string text, string path, Action<string> warn)
    {
        string fileName = System.IO.Path.GetFileName(path);
        void Warn(int line, string message) => warn($"{fileName} line {line}: {message}");

        string? name = null;
        var match = new List<MatchFile>();
        var prompts = new List<PromptRule>();
        var saving = SavingMethod.Files;
        bool nextDiskOnAnyPress = false;

        foreach (var line in IniFile.Parse(text, Warn))
        {
            string key = line.Key, value = line.Value ?? "";
            switch (line.Section.ToLowerInvariant())
            {
                case "game" when Is(key, "name") && value.Length > 0:
                    name = value;
                    break;
                case "match":
                    if (AmsdosName.Parse(key) is not { Drive: null, User: null } file)
                        Warn(line.LineNumber, $"\"{key}\" isn't a file name CPCRaku can look for: it should look like PICK.BAS.");
                    else if (value.Length == 0)
                        match.Add(new MatchFile(file.ToString(), null));
                    else if (uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint crc) && value.Length <= 8)
                        match.Add(new MatchFile(file.ToString(), crc));
                    else
                        Warn(line.LineNumber, $"\"{value}\" isn't a checksum: it should be 8 letters and digits, as --files shows them.");
                    break;
                case "saving" when Is(key, "method"):
                    if (Is(value, "files")) saving = SavingMethod.Files;
                    else if (Is(value, "save disk")) saving = SavingMethod.SaveDisk;
                    else Warn(line.LineNumber, $"\"{value}\" isn't a saving method: it should be files or save disk.");
                    break;
                case "prompts":
                    string prompt = Normalise(key);
                    if (Is(value, "save")) prompts.Add(new PromptRule(prompt, null));
                    else if (int.TryParse(value, out int disk) && disk >= 1) prompts.Add(new PromptRule(prompt, disk));
                    else Warn(line.LineNumber, $"\"{value}\" isn't a disk: it should be save, or a disk number from 1.");
                    break;
                case "disk changes" when Is(key, "next disk on any press"):
                    if (Is(value, "yes") || Is(value, "no")) nextDiskOnAnyPress = Is(value, "yes");
                    else Warn(line.LineNumber, $"\"{value}\" should be yes or no.");
                    break;
                default:
                    Warn(line.LineNumber, line.Section.Length == 0
                        ? $"\"{key}\" isn't in a section: put [Game], [Match] or the like above it."
                        : $"\"{key}\" isn't a setting CPCRaku knows in [{line.Section}]: see _template.ini.");
                    break;
            }
        }

        if (match.Count == 0) warn($"{fileName}: no [Match] files, so it's never used.");
        return new GameProfile
        {
            Name = name ?? System.IO.Path.GetFileNameWithoutExtension(path),
            Path = path,
            Match = match,
            Saving = saving,
            Prompts = prompts,
            NextDiskOnAnyPress = nextDiskOnAnyPress,
        };
    }

    private static bool Is(string text, string expected) => string.Equals(text.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;
}
