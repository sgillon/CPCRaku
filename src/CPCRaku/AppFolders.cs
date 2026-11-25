namespace CPCRaku;

/// <summary>
/// The folders CPCRaku writes to (logs, screenshots, state dumps): next to
/// it, where a portable install keeps everything, or if that can't be
/// written to, in the user's local application data folder.
/// </summary>
internal static class AppFolders
{
    /// <summary>The places for the named folder, best first.</summary>
    public static IEnumerable<string> Candidates(string name)
    {
        yield return Path.Combine(AppContext.BaseDirectory, name);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0) yield return Path.Combine(local, "CPCRaku", name);
    }

    /// <summary>The named folder, made if need be, in the first place that can be written to.</summary>
    /// <exception cref="IOException">Neither place can be written to.</exception>
    public static string Writable(string name)
    {
        Exception? last = null;
        foreach (var folder in Candidates(name))
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, ".write-test");
                File.WriteAllBytes(probe, []);
                File.Delete(probe);
                return folder;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
            }
        }
        throw new IOException($"Can't write a {name} folder: {last?.Message}", last);
    }

    /// <summary>A name safe for a file: the characters the host forbids are dropped.</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        string safe = new(name.Where(c => !bad.Contains(c)).ToArray());
        return safe.Trim().Length > 0 ? safe.Trim() : "CPC";
    }

    /// <summary>A stamp for file names: the date and time to the second.</summary>
    public static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");
}
