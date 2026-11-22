namespace CPCRaku.Core.Video;

/// <summary>
/// The CPC's 27 colours, by firmware (BASIC <c>INK</c>) colour number.
/// Each of red, green and blue is off, half or full, and the firmware number
/// is <c>9 × green + 3 × red + blue</c>, each counted 0 to 2: 1 is blue,
/// 3 red, 9 green, 13 the half-level "white" (grey), 26 bright white.
/// </summary>
/// <remarks>
/// The gate array is programmed with its own hardware colour numbers (0 to 31,
/// some repeated), not these. That mapping arrives with the gate array in v0.1.
/// The half level is a plain 50% here; a real monitor's levels can be tuned
/// later if pictures look wrong against WinAPE.
/// </remarks>
public static class CpcPalette
{
    public const int Count = 27;

    private static readonly byte[] Levels = [0x00, 0x80, 0xFF];

    /// <summary>ARGB for each firmware colour number, 0 to 26.</summary>
    public static readonly uint[] Firmware = Build();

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
            colours[i] = 0xFF000000u | (uint)Levels[r] << 16 | (uint)Levels[g] << 8 | Levels[b];
        }
        return colours;
    }
}
