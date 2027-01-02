using System.Globalization;
using System.Text.RegularExpressions;

namespace CPCRaku.Profiles;

/// <summary>The buttons a controller's settings can set.</summary>
public enum ControllerButton { Fire1, Fire2, Back, Start }

/// <summary>
/// One controller's buttons from <c>settings.ini</c>: for each CPC button,
/// the controller's own button numbers that press it. A button left out
/// keeps its usual place.
/// </summary>
/// <param name="Section">The section it came from, such as <c>Controller 0079:181C</c>, for the log.</param>
public sealed record ButtonMap(string Section, IReadOnlyDictionary<ControllerButton, IReadOnlyList<int>> Buttons)
{
    /// <summary>The controller's buttons for <paramref name="button"/>, or null to use its usual place.</summary>
    public IReadOnlyList<int>? For(ControllerButton button) => Buttons.TryGetValue(button, out var numbers) ? numbers : null;
}

/// <summary>
/// The <c>[Controller ...]</c> sections of <c>settings.ini</c>, which set the
/// buttons for one controller. A section is named by the controller's USB
/// vendor and product IDs (<c>[Controller 0079:181C]</c>), which stay the same
/// whatever the system calls it, or by its name as the log shows it
/// (<c>[Controller STK-7024X]</c>). Its keys are <c>fire1</c>, <c>fire2</c>,
/// <c>back</c> and <c>start</c>, each one button number or several separated
/// by commas, as the controller numbers them from 0. A section given twice
/// is read as one, the later line winning.
/// </summary>
public sealed partial class ControllerSettings
{
    private const string SectionPrefix = "Controller";
    private const int MaxButton = 255;

    private readonly Dictionary<(ushort Vendor, ushort Product), ButtonMap> _byId = [];
    private readonly Dictionary<string, ButtonMap> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>No settings: every controller has its usual buttons.</summary>
    public static ControllerSettings None { get; } = new();

    public int Count => _byId.Count + _byName.Count;

    /// <summary>Reads the file; a missing file is no settings.</summary>
    /// <param name="warn">Told about lines that can't be used.</param>
    public static ControllerSettings Load(string path, Action<string> warn)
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
    public static ControllerSettings Parse(string text, Action<string> warn)
    {
        var settings = new ControllerSettings();
        var sections = new Dictionary<string, Dictionary<ControllerButton, IReadOnlyList<int>>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var warnedSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in IniFile.Parse(text, (number, message) => warn($"line {number}: {message}")))
        {
            if (line.Section.Equals(AppSettings.GeneralSection, StringComparison.OrdinalIgnoreCase)) continue;   // AppSettings's
            if (!line.Section.StartsWith(SectionPrefix + " ", StringComparison.OrdinalIgnoreCase) ||
                line.Section.Length <= SectionPrefix.Length + 1)
            {
                if (warnedSections.Add(line.Section))
                    warn(line.Section.Length == 0
                        ? $"line {line.LineNumber}: \"{line.Key}\" is outside a section: start with a line such as [General] or [Controller 0079:181C]."
                        : $"line {line.LineNumber}: [{line.Section}] isn't a section CPCRaku knows: use [General], or for a controller a section such as [Controller 0079:181C].");
                continue;
            }
            // A section given twice is read as one.
            string device = line.Section[(SectionPrefix.Length + 1)..].Trim();
            if (!sections.TryGetValue(device, out var buttons))
            {
                buttons = [];
                sections[device] = buttons;
                order.Add(device);
            }

            if (!TryButton(line.Key, out var button))
            {
                warn($"line {line.LineNumber}: \"{line.Key}\" isn't a controller setting: use fire1, fire2, back or start.");
                continue;
            }
            if (!TryNumbers(line.Value, out var numbers))
            {
                warn($"line {line.LineNumber}: {line.Key} = {line.Value} should be a button number from 0 to {MaxButton}, or several separated by commas.");
                continue;
            }
            buttons[button] = numbers;
        }

        foreach (string device in order)
        {
            var map = new ButtonMap($"{SectionPrefix} {device}", sections[device]);
            var id = IdPattern().Match(device);
            if (id.Success) settings._byId[(ParseHex(id.Groups[1].Value), ParseHex(id.Groups[2].Value))] = map;
            else settings._byName[device] = map;
        }
        return settings;
    }

    /// <summary>
    /// The buttons for a controller: by its IDs first, then by its name.
    /// Null if neither has a section, so it keeps its usual buttons.
    /// </summary>
    public ButtonMap? Find(ushort vendor, ushort product, string name) =>
        _byId.TryGetValue((vendor, product), out var map) ? map
        : _byName.TryGetValue(name.Trim(), out map) ? map
        : null;

    private static bool TryButton(string key, out ControllerButton button)
    {
        button = key.Trim().ToLowerInvariant() switch
        {
            "fire1" or "fire 1" => ControllerButton.Fire1,
            "fire2" or "fire 2" => ControllerButton.Fire2,
            "back" => ControllerButton.Back,
            "start" => ControllerButton.Start,
            _ => (ControllerButton)(-1),
        };
        return Enum.IsDefined(button);
    }

    private static bool TryNumbers(string? value, out IReadOnlyList<int> numbers)
    {
        numbers = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        var list = new List<int>();
        foreach (string part in value.Split(','))
        {
            if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number > MaxButton)
                return false;
            if (!list.Contains(number)) list.Add(number);
        }
        numbers = list;
        return true;
    }

    private static ushort ParseHex(string hex) => ushort.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex("^([0-9A-Fa-f]{4}):([0-9A-Fa-f]{4})$")]
    private static partial Regex IdPattern();
}
