namespace CPCRaku.Profiles;

/// <summary>A <c>key = value</c> line in an .ini file, with where it came from.</summary>
/// <param name="Value">What follows the <c>=</c>, trimmed; null if the line has no <c>=</c>.</param>
public sealed record IniLine(string Section, string Key, string? Value, int LineNumber);

/// <summary>
/// Reads the simple .ini files profiles are written in: <c>[Section]</c>
/// lines, <c>key = value</c> lines, and comments on lines of their own,
/// starting <c>;</c> or <c>#</c>. Keys may hold spaces, may repeat, and need
/// no value. Case is kept; callers compare without it.
/// </summary>
public static class IniFile
{
    /// <param name="warn">Told about lines that can't be read, with their line numbers.</param>
    public static IReadOnlyList<IniLine> Parse(string text, Action<int, string> warn)
    {
        var lines = new List<IniLine>();
        string section = "";
        int number = 0;
        foreach (string raw in text.Split('\n'))
        {
            number++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[')
            {
                if (line[^1] != ']' || line.Length < 3) warn(number, $"\"{line}\" isn't a section name: it should look like [Prompts].");
                else section = line[1..^1].Trim();
                continue;
            }
            int equals = line.IndexOf('=');
            string key = (equals < 0 ? line : line[..equals]).Trim();
            if (key.Length == 0)
            {
                warn(number, $"\"{line}\" has nothing before the =.");
                continue;
            }
            lines.Add(new IniLine(section, key, equals < 0 ? null : line[(equals + 1)..].Trim(), number));
        }
        return lines;
    }
}
