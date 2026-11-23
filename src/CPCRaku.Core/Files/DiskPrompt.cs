using System.Text;
using System.Text.RegularExpressions;

namespace CPCRaku.Core.Files;

/// <summary>What the game printed since it last opened a file.</summary>
public enum PromptKind
{
    /// <summary>No text went through the firmware (control codes aside): the game draws its own, or printed nothing.</summary>
    NothingPrinted,

    /// <summary>Text, but no request to change disks (a menu, say).</summary>
    NoPrompt,

    /// <summary>"Insert", "turn" or "flip": the game asked for a disk.</summary>
    Prompt,
}

/// <summary>
/// A disk prompt read from the text a game printed, such as Pirates' "INSERT
/// GAME SAVE DISK THEN PRESS THE TRIGGER", and which disk it asks for.
/// </summary>
/// <param name="Disk">The game disk asked for by number, from 1 ("SIDE 2", "DISK 1", "SIDE B"), or null.</param>
/// <param name="SaveDisk">True if it asks for a save disk, a blank one or a formatted one.</param>
/// <remarks>See docs/developer/file-layer.md.</remarks>
public readonly partial record struct DiskPrompt(PromptKind Kind, int? Disk = null, bool SaveDisk = false)
{
    [GeneratedRegex(@"\b(?:INSER[A-Z]*|TURN|FLIP|PLACE)\b")]
    private static partial Regex Request();

    [GeneratedRegex(@"\bSAVED?\s*(?:GAMES?\s*)?DIS[CK]|\bBLANK\b|\bFORMATT?ED\b")]
    private static partial Regex Save();

    [GeneratedRegex(@"\bSIDE\s*([1-9AB]|ONE|TWO)\b")]
    private static partial Regex Side();

    [GeneratedRegex(@"\bDIS[CK]\s*([1-9]|ONE|TWO)\b")]
    private static partial Regex Numbered();

    /// <summary>
    /// Reads printed text: the last request in it, and what follows, says
    /// which disk is wanted. Control codes count as spaces, and bit 7 is
    /// ignored (some games mark the ends of lines with it).
    /// </summary>
    public static DiskPrompt Read(string printed)
    {
        if (printed.Length == 0) return new DiskPrompt(PromptKind.NothingPrinted);
        var text = new StringBuilder(printed.Length);
        foreach (char c in printed)
        {
            char ch = (char)(c & 0x7F);
            text.Append(ch < ' ' || ch == 0x7F ? ' ' : char.ToUpperInvariant(ch));
        }
        string upper = text.ToString();
        if (!upper.Any(char.IsAsciiLetterOrDigit)) return new DiskPrompt(PromptKind.NothingPrinted);   // only control codes

        var requests = Request().Matches(upper);
        if (requests.Count == 0) return new DiskPrompt(PromptKind.NoPrompt);
        string prompt = upper[requests[^1].Index..];

        if (Save().IsMatch(prompt)) return new DiskPrompt(PromptKind.Prompt, SaveDisk: true);
        var number = Side().Match(prompt);
        if (!number.Success) number = Numbered().Match(prompt);
        int? disk = number.Success
            ? number.Groups[1].Value switch
            {
                "A" or "ONE" => 1,
                "B" or "TWO" => 2,
                var digit => digit[0] - '0',
            }
            : null;
        return new DiskPrompt(PromptKind.Prompt, disk);
    }
}
