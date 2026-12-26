using CPCRaku.Profiles;

namespace CPCRaku.Tests;

/// <summary>The controllers' buttons in settings.ini.</summary>
public class ControllerSettingsTests
{
    private static (ControllerSettings Settings, List<string> Warnings) Parse(string text)
    {
        var warnings = new List<string>();
        return (ControllerSettings.Parse(text, warnings.Add), warnings);
    }

    [Fact]
    public void A_controller_is_found_by_its_ids_whatever_it_is_called()
    {
        var (settings, warnings) = Parse("""
            [Controller 0079:181C]
            ; STK-7024X
            fire2 = 1
            fire1 = 2
            """);

        Assert.Empty(warnings);
        var map = settings.Find(0x0079, 0x181C, "Some other name");
        Assert.NotNull(map);
        Assert.Equal("Controller 0079:181C", map.Section);
        Assert.Equal([1], map.For(ControllerButton.Fire2));
        Assert.Equal([2], map.For(ControllerButton.Fire1));
        Assert.Null(map.For(ControllerButton.Back));
        Assert.Null(settings.Find(0x0738, 0x2217, "Speedlink Competition Pro"));
    }

    [Fact]
    public void Ids_can_be_in_either_case()
    {
        var (settings, _) = Parse("[controller 0079:181c]\nfire2 = 0");
        Assert.NotNull(settings.Find(0x0079, 0x181C, ""));
    }

    [Fact]
    public void A_controller_is_found_by_name_when_its_ids_have_no_section()
    {
        var (settings, warnings) = Parse("""
            [Controller Speedlink Competition Pro]
            fire2 = 0, 2
            back = 3
            start = 4
            """);

        Assert.Empty(warnings);
        var map = settings.Find(0x0738, 0x2217, "speedlink competition pro");
        Assert.NotNull(map);
        Assert.Equal([0, 2], map.For(ControllerButton.Fire2));
        Assert.Equal([3], map.For(ControllerButton.Back));
        Assert.Equal([4], map.For(ControllerButton.Start));
    }

    [Fact]
    public void The_ids_win_over_the_name()
    {
        var (settings, _) = Parse("""
            [Controller Pad]
            fire2 = 5
            [Controller 1234:ABCD]
            fire2 = 6
            """);

        Assert.Equal([6], settings.Find(0x1234, 0xABCD, "Pad")!.For(ControllerButton.Fire2));
        Assert.Equal([5], settings.Find(0x1111, 0x2222, "Pad")!.For(ControllerButton.Fire2));
    }

    [Fact]
    public void Lines_that_cant_be_used_are_reported_and_the_rest_kept()
    {
        var (settings, warnings) = Parse("""
            fire1 = 1
            [Display]
            size = 2
            [Controller 0079:181C]
            fire3 = 1
            fire1 = A
            fire2 = 256
            fire2 = 1
            [Controller 0079:181C]
            fire1 = 9
            """);

        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("line 1:") && w.Contains("outside a section"));
        Assert.Contains(warnings, w => w.StartsWith("line 3:") && w.Contains("[Display]"));
        Assert.Contains(warnings, w => w.StartsWith("line 5:") && w.Contains("fire3"));
        Assert.Contains(warnings, w => w.StartsWith("line 6:"));
        Assert.Contains(warnings, w => w.StartsWith("line 7:"));

        // The section given twice is read as one.
        var map = settings.Find(0x0079, 0x181C, "")!;
        Assert.Equal([1], map.For(ControllerButton.Fire2));
        Assert.Equal([9], map.For(ControllerButton.Fire1));
    }

    [Fact]
    public void No_file_is_no_settings()
    {
        var warnings = new List<string>();
        var settings = ControllerSettings.Load(Path.Combine(Path.GetTempPath(), $"no-such-{Guid.NewGuid():N}.ini"), warnings.Add);
        Assert.Equal(0, settings.Count);
        Assert.Empty(warnings);
    }

    [Fact]
    public void The_example_that_ships_sets_nothing_until_copied_and_changed()
    {
        string text = File.ReadAllText(Path.Combine(RepoPaths.Root, "settings.example.ini"));
        var (settings, warnings) = Parse(text);
        Assert.Empty(warnings);
        Assert.Equal(0, settings.Count);

        // Its example sections, with their comment marks taken off, are good settings.
        string uncommented = string.Join('\n', text.Split('\n')
            .SkipWhile(line => !line.StartsWith("; [Controller 0079"))
            .Select(line => line.StartsWith("; ") ? line[2..] : line));
        (settings, warnings) = Parse(uncommented);
        Assert.Empty(warnings);
        Assert.Equal(2, settings.Count);
        Assert.Equal([0], settings.Find(0x0738, 0x2217, "")!.For(ControllerButton.Fire2));
    }
}
