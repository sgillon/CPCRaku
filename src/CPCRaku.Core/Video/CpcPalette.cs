namespace CPCRaku.Core.Video;

/// <summary>
/// The CPC's 27 colours, by firmware (BASIC <c>INK</c>) colour number.
/// Each of red, green and blue is off, half or full, and the firmware number
/// is <c>9 × green + 3 × red + blue</c>, each counted 0 to 2: 1 is blue,
/// 3 red, 9 green, 13 the half-level "white" (grey), 26 bright white.
/// </summary>
/// <remarks>
/// The gate array is programmed with its own hardware colour numbers (0 to 31,
/// five of them repeats): see <see cref="HardwareToFirmware"/>. The levels
/// are WinAPE's, read from its screenshots of every colour: off, &amp;63 and
/// &amp;F7 for red and blue, and off, &amp;61 and &amp;F7 for green.
/// </remarks>
public static class CpcPalette
{
    public const int Count = 27;

    private static readonly byte[] RedBlueLevels = [0x00, 0x63, 0xF7];
    private static readonly byte[] GreenLevels = [0x00, 0x61, 0xF7];

    /// <summary>ARGB for each firmware colour number, 0 to 26.</summary>
    public static readonly uint[] Firmware = Build();

    /// <summary>
    /// The firmware colour number for each gate array hardware colour number
    /// (0 to 31). It's the inverse of the firmware's own table (OS ROM &amp;0D99
    /// on the 6128, &amp;0D93 on the 464), which the tests check.
    /// </summary>
    public static readonly byte[] HardwareToFirmware =
    [
        13, 13, 19, 25, 1, 7, 10, 16, 7, 25, 24, 26, 6, 8, 15, 17,
        1, 19, 18, 20, 0, 2, 9, 11, 4, 22, 21, 23, 3, 5, 12, 14,
    ];

    /// <summary>ARGB for each gate array hardware colour number, 0 to 31.</summary>
    public static readonly uint[] Hardware = [.. HardwareToFirmware.Select(f => Firmware[f])];

    /// <summary>The firmware names for each colour number, as in the CPC manuals.</summary>
    public static readonly string[] Names =
    [
        "Black", "Blue", "Bright Blue", "Red", "Magenta", "Mauve", "Bright Red", "Purple", "Bright Magenta",
        "Green", "Cyan", "Sky Blue", "Yellow", "White", "Pastel Blue", "Orange", "Pink", "Pastel Magenta",
        "Bright Green", "Sea Green", "Bright Cyan", "Lime", "Pastel Green", "Pastel Cyan", "Bright Yellow",
        "Pastel Yellow", "Bright White",
    ];

    /// <summary>The red, green and blue levels (0, 1 or 2) of a firmware colour number.</summary>
    public static (int Red, int Green, int Blue) Components(int firmwareColour)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firmwareColour);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(firmwareColour, Count);
        return (firmwareColour / 3 % 3, firmwareColour / 9, firmwareColour % 3);
    }

    private static uint[] Build()
    {
        var colours = new uint[Count];
        for (int i = 0; i < Count; i++)
        {
            var (r, g, b) = Components(i);
            colours[i] = 0xFF000000u | (uint)RedBlueLevels[r] << 16 | (uint)GreenLevels[g] << 8 | RedBlueLevels[b];
        }
        return colours;
    }
}
