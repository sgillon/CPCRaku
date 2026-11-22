namespace CPCRaku.Tests;

/// <summary>Locates folders in the repository from the test assembly's output folder.</summary>
internal static class RepoPaths
{
    /// <summary>The repository root: the nearest folder above the tests holding CPCRaku.slnx.</summary>
    public static string Root { get; } = FindRoot();

    public static string Roms => Path.Combine(Root, "roms");

    /// <summary>
    /// The local sample software. It stays out of git, so tests that need it
    /// skip themselves when it isn't there (as on CI).
    /// </summary>
    public static string ExampleSoftware => Path.Combine(Root, "_example-software");

    /// <summary>A file under _reference (WinAPE screenshots and the like, local only), or null if it isn't here.</summary>
    public static string? Reference(params string[] parts)
    {
        string path = Path.Combine([Root, "_reference", .. parts]);
        return File.Exists(path) ? path : null;
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "CPCRaku.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Can't find the repository root (CPCRaku.slnx) above the test output.");
    }
}
