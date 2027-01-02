namespace CPCRaku.Profiles;

/// <summary>Whether quitting saves the game, to carry on from next time, and how the next start offers it.</summary>
public enum ResumeMode
{
    /// <summary>Quitting saves nothing, and nothing is offered (the usual).</summary>
    Off,

    /// <summary>Quitting saves the game, and the next start offers to carry on from it.</summary>
    Ask,

    /// <summary>Quitting saves the game, and the next start carries on from it without asking.</summary>
    Auto,
}

/// <summary>
/// <c>settings.ini</c>, next to CPCRaku: the <c>[General]</c> section's
/// settings, and the controllers' buttons (see <see cref="ControllerSettings"/>).
/// </summary>
public sealed class AppSettings
{
    /// <summary>The section for settings that aren't a controller's.</summary>
    public const string GeneralSection = "General";

    /// <summary>No settings.ini: CPCRaku's usual settings.</summary>
    public static AppSettings None { get; } = new();

    public ControllerSettings Controllers { get; private init; } = ControllerSettings.None;

    /// <summary><c>resume</c>: carrying on where the player left off, for every game; null if not set.</summary>
    public ResumeMode? Resume { get; private init; }

    /// <summary>Reads the file; a missing file is no settings.</summary>
    /// <param name="warn">Told about lines that can't be used.</param>
    public static AppSettings Load(string path, Action<string> warn)
    {
        if (!File.Exists(path)) return None;
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"{Path.GetFileName(path)} can't be read: {ex.Message}");
            return None;
        }
        string file = Path.GetFileName(path);
        return Parse(text, message => warn($"{file} {message}"));
    }

    /// <param name="warn">Told about lines that can't be used, as "line N: ...".</param>
    public static AppSettings Parse(string text, Action<string> warn)
    {
        var controllers = ControllerSettings.Parse(text, warn);
        ResumeMode? resume = null;
        foreach (var line in IniFile.Parse(text, (_, _) => { }))   // the controllers have warned about these
        {
            if (!line.Section.Equals(GeneralSection, StringComparison.OrdinalIgnoreCase)) continue;
            switch (line.Key.Trim().ToLowerInvariant())
            {
                case "resume":
                    if (ParseResume(line.Value ?? "") is { } mode) resume = mode;
                    else warn($"line {line.LineNumber}: resume = {line.Value} should be off, ask or auto.");
                    break;
                default:
                    warn($"line {line.LineNumber}: \"{line.Key}\" isn't a setting CPCRaku knows in [{GeneralSection}]: it has resume.");
                    break;
            }
        }
        return new AppSettings { Controllers = controllers, Resume = resume };
    }

    /// <summary>
    /// off (also no, false, 0), ask (also on, yes, true, 1, or nothing) or
    /// auto; null for anything else.
    /// </summary>
    public static ResumeMode? ParseResume(string text) => text.Trim().ToLowerInvariant() switch
    {
        "off" or "no" or "false" or "0" => ResumeMode.Off,
        "" or "ask" or "on" or "yes" or "true" or "1" => ResumeMode.Ask,
        "auto" => ResumeMode.Auto,
        _ => null,
    };
}
