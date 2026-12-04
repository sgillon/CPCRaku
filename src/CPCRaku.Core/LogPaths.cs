namespace CPCRaku.Core;

/// <summary>
/// Shortens the paths in a line of the log, so a log attached to a public bug
/// report doesn't give away the tester's user name or folder layout.
/// </summary>
/// <remarks>
/// CPCRaku's own folder (where the logs, screenshots, dumps and saves go)
/// is dropped, leaving <c>screenshots\Game-20261204-195947.png</c>. The
/// local application data folder (where those go when CPCRaku's folder
/// can't be written to) becomes <c>%LOCALAPPDATA%</c>, and the rest of the
/// home folder <c>~</c>. They're tried in that order, the most specific first.
/// </remarks>
public sealed class LogPaths
{
    private readonly (string Folder, string Shown)[] _folders;

    /// <param name="appFolder">CPCRaku's own folder.</param>
    /// <param name="localAppData">The local application data folder, or empty.</param>
    /// <param name="home">The user's home folder, or empty.</param>
    public LogPaths(string appFolder, string localAppData, string home)
    {
        _folders = new[]
            {
                (WithSeparator(appFolder), ""),
                (WithSeparator(localAppData), "%LOCALAPPDATA%" + Path.DirectorySeparatorChar),
                (WithSeparator(home), "~" + Path.DirectorySeparatorChar),
            }
            .Where(f => f.Item1.Length > 1)
            .ToArray();
    }

    /// <summary>The line, with the folders above shortened.</summary>
    public string Shorten(string text)
    {
        foreach (var (folder, shown) in _folders)
            text = text.Replace(folder, shown, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        return text;
    }

    private static string WithSeparator(string folder) =>
        folder.Length == 0 || Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
}
