namespace CPCRaku.Core.Memory;

/// <summary>The system ROMs one model needs, loaded from the <c>roms</c> folder.</summary>
/// <param name="Amsdos">AMSDOS, upper ROM 7, or null for a machine with no disk interface.</param>
public sealed record SystemRoms(byte[] Os, byte[] Basic, byte[]? Amsdos)
{
    /// <summary>The ROM files each model uses.</summary>
    public static (string Os, string Basic, string? Amsdos) FilesFor(CpcModel model) => model switch
    {
        CpcModel.Cpc464 => ("OS_464.ROM", "BASIC_1.0.ROM", null),
        CpcModel.Cpc464Ddi1 => ("OS_464.ROM", "BASIC_1.0.ROM", "AMSDOS_0.5.ROM"),
        _ => ("OS_6128.ROM", "BASIC_1.1.ROM", "AMSDOS_0.5.ROM"),
    };

    /// <summary>
    /// Loads a model's ROMs. Throws <see cref="FileNotFoundException"/> or
    /// <see cref="InvalidDataException"/> with a message fit to show the player.
    /// A ROM that isn't the one expected (by SHA-1) is still used, but reported
    /// through <paramref name="warn"/>: the firmware traps depend on knowing it.
    /// </summary>
    public static SystemRoms Load(string directory, CpcModel model, Action<string>? warn = null)
    {
        var (os, basic, amsdos) = FilesFor(model);
        return new SystemRoms(Read(directory, os, warn), Read(directory, basic, warn),
            amsdos is null ? null : Read(directory, amsdos, warn));
    }

    private static byte[] Read(string directory, string fileName, Action<string>? warn)
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path)) throw new FileNotFoundException($"The system ROM {fileName} is missing from {directory}.", path);
        byte[] image = File.ReadAllBytes(path);
        if (image.Length != RomCatalogue.RomSize)
            throw new InvalidDataException($"The system ROM {fileName} should be 16K, but is {image.Length:N0} bytes.");
        if (RomCatalogue.Identify(image)?.FileName != fileName)
            warn?.Invoke($"The system ROM {fileName} isn't the expected version (damaged or replaced?).");
        return image;
    }
}
