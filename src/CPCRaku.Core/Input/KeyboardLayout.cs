namespace CPCRaku.Core.Input;

/// <summary>
/// Which CPC key, with or without SHIFT, types each character. Taken from the
/// firmware's own key translation tables (the same on the 464 and 6128: OS
/// ROM &amp;1D69 and &amp;1EEF), so typing a character always gives that
/// character, whatever the host keyboard's layout. The tests check these
/// tables against the ROMs.
/// </summary>
public static class KeyboardLayout
{
    /// <summary>The firmware's unshifted table: the code each key number gives.</summary>
    public static readonly byte[] Normal = Convert.FromHexString(
        "F0F3F18986838B8A" + "F2E0878885818280" + "105B0D5D84FF5CFF" + "5E2D40703B3A2F2E" +
        "30396F696C6B6D2C" + "38377579686A6E20" + "3635727467666276" + "3433657773646378" +
        "3132FC710961FD7A" + "0B0A0809585AFF7F");

    /// <summary>The firmware's shifted table.</summary>
    public static readonly byte[] Shifted = Convert.FromHexString(
        "F4F7F58986838B8A" + "F6E0878885818280" + "107B0D7D84FF60FF" + "A33D7C502B2A3F3E" +
        "5F294F494C4B4D3C" + "28275559484A4E20" + "2625525447464256" + "2423455753444358" +
        "2122FC510941FD5A" + "0B0A0809585AFF7F");

    private static readonly Dictionary<char, (CpcKey Key, bool Shift)> ByCharacter = Build();

    /// <summary>The key (and whether SHIFT is needed) that types a character, if the CPC has one.</summary>
    public static bool TryGetKey(char c, out CpcKey key, out bool shift)
    {
        if (c == '\n' || c == '\r')
        {
            (key, shift) = (CpcKey.Return, false);
            return true;
        }
        bool found = ByCharacter.TryGetValue(c, out var entry);
        (key, shift) = entry;
        return found;
    }

    /// <summary>The host character for a CPC character code: ASCII, and £ at &amp;A3.</summary>
    public static char? ToChar(byte code) => code switch
    {
        >= 0x20 and <= 0x7E => (char)code,
        0xA3 => '£',
        _ => null,
    };

    private static Dictionary<char, (CpcKey, bool)> Build()
    {
        var map = new Dictionary<char, (CpcKey, bool)>();
        // Unshifted first, so a character on both tables (space) takes the plain key.
        // Row 9 is joystick 0, whose table entries are only there for the firmware.
        foreach (var (table, shift) in new[] { (Normal, false), (Shifted, true) })
        {
            for (int key = 0; key < (int)CpcKey.Joy0Up; key++)
                if (ToChar(table[key]) is char c) map.TryAdd(c, ((CpcKey)key, shift));
        }
        return map;
    }
}
