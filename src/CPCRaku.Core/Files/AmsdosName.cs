using System.Text;

namespace CPCRaku.Core.Files;

/// <summary>
/// A file name as software passes it to AMSDOS, such as <c>"ghost.scr"</c>,
/// <c>"code1   .bin"</c> or <c>"0A:DISC"</c>.
/// </summary>
/// <param name="User">The user number given (0 to 15), or null for the current one.</param>
/// <param name="Drive">'A' or 'B' if given, or null for the current drive.</param>
/// <param name="Name">Up to 8 characters, upper case.</param>
/// <param name="Extension">
/// Up to 3 characters, upper case. Null when the name has no dot, which means
/// "try a blank extension, then BAS, then BIN".
/// </param>
public sealed record AmsdosName(int? User, char? Drive, string Name, string? Extension)
{
    /// <summary>The extensions AMSDOS tries, in order, for a name without one.</summary>
    public static readonly string[] Implied = ["", "BAS", "BIN"];

    private const string Forbidden = "\"*,.:;<=>?[]|";

    /// <summary>The extensions to look for, in order.</summary>
    public IReadOnlyList<string> Extensions => Extension is null ? Implied : [Extension];

    public override string ToString() => Extension is null ? Name : $"{Name}.{Extension}";

    /// <summary>
    /// Parses a name the way AMSDOS does: case and spaces don't matter, and
    /// bit 7 is ignored. Returns null for anything the file layer leaves to
    /// AMSDOS itself: wildcards, an empty name, or anything malformed.
    /// </summary>
    public static AmsdosName? Parse(ReadOnlySpan<byte> raw)
    {
        var text = new StringBuilder(raw.Length);
        foreach (byte b in raw)
        {
            char c = char.ToUpperInvariant((char)(b & 0x7F));
            if (c != ' ') text.Append(c);
        }
        string s = text.ToString();

        int? user = null;
        char? drive = null;
        int colon = s.IndexOf(':');
        if (colon >= 0)
        {
            string prefix = s[..colon];
            s = s[(colon + 1)..];
            if (prefix.Length > 0 && prefix[^1] is 'A' or 'B')
            {
                drive = prefix[^1];
                prefix = prefix[..^1];
            }
            if (prefix.Length > 0)
            {
                if (!int.TryParse(prefix, out int u) || u > 15 || prefix.Length > 2) return null;
                user = u;
            }
        }

        string name = s, ext;
        int dot = s.IndexOf('.');
        string? extension = null;
        if (dot >= 0)
        {
            name = s[..dot];
            extension = ext = s[(dot + 1)..];
            if (ext.Length > 3 || !Valid(ext)) return null;
        }
        if (name.Length is 0 or > 8 || !Valid(name)) return null;
        return new AmsdosName(user, drive, name, extension);
    }

    public static AmsdosName? Parse(string text) => Parse(Encoding.ASCII.GetBytes(text));

    private static bool Valid(string part)
    {
        foreach (char c in part)
            if (c < 0x21 || c > 0x7E || Forbidden.Contains(c)) return false;
        return true;
    }
}
