using CPCRaku.Core;

namespace CPCRaku.Tests;

public class LogPathsTests
{
    private static readonly char S = Path.DirectorySeparatorChar;
    private static string P(params string[] parts) => (OperatingSystem.IsWindows() ? "C:" : "") + S + string.Join(S, parts);

    private static readonly LogPaths Paths = new(P("Users", "tester", "Games", "CPCRaku"),
        P("Users", "tester", "AppData", "Local"), P("Users", "tester"));

    [Fact]
    public void CPCRakus_own_folder_is_left_out()
    {
        Assert.Equal($"Screenshot saved as screenshots{S}Game-1.png.",
            Paths.Shorten($"Screenshot saved as {P("Users", "tester", "Games", "CPCRaku", "screenshots", "Game-1.png")}."));
    }

    [Fact]
    public void The_local_app_data_folder_and_the_home_folder_are_named_without_the_user()
    {
        Assert.Equal($"Dumped to %LOCALAPPDATA%{S}CPCRaku{S}dumps{S}Game, and ~{S}Downloads{S}game.dsk",
            Paths.Shorten($"Dumped to {P("Users", "tester", "AppData", "Local", "CPCRaku", "dumps", "Game")}, " +
                          $"and {P("Users", "tester", "Downloads", "game.dsk")}"));
    }

    [Fact]
    public void Other_paths_are_kept()
    {
        string line = $"Command line: \"{P("Games", "CPC", "game.dsk")}\"";
        Assert.Equal(line, Paths.Shorten(line));
    }

    [Fact]
    public void Missing_folders_are_skipped()
    {
        var paths = new LogPaths(P("CPCRaku"), "", "");
        Assert.Equal($"logs{S}x.txt and {P("Users", "x")}", paths.Shorten($"{P("CPCRaku", "logs", "x.txt")} and {P("Users", "x")}"));
    }
}
