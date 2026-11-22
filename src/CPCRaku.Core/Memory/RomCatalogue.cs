using System.Security.Cryptography;

namespace CPCRaku.Core.Memory;

/// <summary>What a system ROM is for.</summary>
public enum RomRole
{
    /// <summary>The operating system (firmware), the lower ROM at &amp;0000.</summary>
    Os,
    /// <summary>Locomotive BASIC, upper ROM 0 at &amp;C000.</summary>
    Basic,
    /// <summary>The disk operating system, upper ROM 7 at &amp;C000.</summary>
    Amsdos,
}

/// <summary>A system ROM the emulator knows, identified by its SHA-1.</summary>
public sealed record KnownRom(string FileName, string Description, RomRole Role, string Sha1);

/// <summary>
/// The system ROMs bundled in <c>roms/</c>. Each is identified by hash, so the
/// emulator can tell which firmware it is running (the firmware trap addresses
/// differ between ROM versions) and can warn about a damaged or replaced file.
/// </summary>
public static class RomCatalogue
{
    /// <summary>Every ROM is 16K.</summary>
    public const int RomSize = 0x4000;

    public static readonly IReadOnlyList<KnownRom> All =
    [
        new("OS_464.ROM", "CPC 464 firmware (OS 1.0)", RomRole.Os, "475c8080065a7aa9984daca0415a3d70a5305be2"),
        new("BASIC_1.0.ROM", "Locomotive BASIC 1.0 (CPC 464)", RomRole.Basic, "0e414c79f7d4458c68ddc0fc2fec96b0045fda88"),
        new("OS_6128.ROM", "CPC 6128 firmware (OS 3.0)", RomRole.Os, "732ac62865052d7526a0a1a93f5beb66fa18f67d"),
        new("BASIC_1.1.ROM", "Locomotive BASIC 1.1 (CPC 6128)", RomRole.Basic, "d7d03755099d0aff501fa5fffc9c0b14c0825448"),
        new("AMSDOS_0.5.ROM", "AMSDOS 0.5 (CPC 6128 and DDI-1)", RomRole.Amsdos, "39102c8e9cb55fcc0b9b62098780ed4a3cb6a4bb"),
    ];

    /// <summary>The catalogue entry for a ROM image, or null if it isn't one we know.</summary>
    public static KnownRom? Identify(ReadOnlySpan<byte> image)
    {
        if (image.Length != RomSize) return null;
        string sha1 = Convert.ToHexStringLower(SHA1.HashData(image));
        return All.FirstOrDefault(rom => rom.Sha1 == sha1);
    }
}
