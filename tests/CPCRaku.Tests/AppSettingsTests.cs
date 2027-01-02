using CPCRaku.Profiles;

namespace CPCRaku.Tests;

/// <summary>settings.ini as a whole: [General] and the controllers together.</summary>
public class AppSettingsTests
{
    private static (AppSettings Settings, List<string> Warnings) Parse(string text)
    {
        var warnings = new List<string>();
        return (AppSettings.Parse(text, warnings.Add), warnings);
    }

    [Fact]
    public void General_settings_and_controllers_are_read_together()
    {
        var (settings, warnings) = Parse("""
            [General]
            resume = auto

            [Controller 0079:181C]
            fire2 = 1
            """);

        Assert.Empty(warnings);
        Assert.Equal(ResumeMode.Auto, settings.Resume);
        Assert.Equal([1], settings.Controllers.Find(0x0079, 0x181C, "")!.For(ControllerButton.Fire2));
    }

    [Fact]
    public void Resume_is_off_unless_settings_ini_says_otherwise()
    {
        Assert.Null(AppSettings.None.Resume);
        var (settings, warnings) = Parse("""
            [Controller 0079:181C]
            fire2 = 1
            """);
        Assert.Empty(warnings);
        Assert.Null(settings.Resume);
    }

    [Theory]
    [InlineData("off", ResumeMode.Off)]
    [InlineData("no", ResumeMode.Off)]
    [InlineData("ask", ResumeMode.Ask)]
    [InlineData("on", ResumeMode.Ask)]
    [InlineData("yes", ResumeMode.Ask)]
    [InlineData("", ResumeMode.Ask)]   // #CPCRAKU:resume, or --resume=
    [InlineData("Auto", ResumeMode.Auto)]
    public void Resume_values(string text, ResumeMode mode) => Assert.Equal(mode, AppSettings.ParseResume(text));

    [Fact]
    public void Settings_it_cannot_use_are_reported_with_their_lines()
    {
        var (settings, warnings) = Parse("""
            [General]
            resume = sometimes
            volume = 11
            """);

        Assert.Null(settings.Resume);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("line 2:") && w.Contains("off, ask or auto"));
        Assert.Contains(warnings, w => w.StartsWith("line 3:") && w.Contains("volume"));
    }

    [Fact]
    public void The_controllers_leave_the_general_section_alone()
    {
        var warnings = new List<string>();
        ControllerSettings.Parse("""
            [General]
            resume = ask
            """, warnings.Add);
        Assert.Empty(warnings);
    }
}
