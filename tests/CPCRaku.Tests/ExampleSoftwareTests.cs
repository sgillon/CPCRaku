using CPCRaku.Core;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;

namespace CPCRaku.Tests;

/// <summary>
/// Checks with real software from <c>_example-software</c>, which stays local:
/// each test passes without checking anything when its image is absent (as
/// on CI).
/// </summary>
public class ExampleSoftwareTests
{
    private static DskImage? Disk(string fileName) => Load(fileName)?.Disk;

    private static LoadedDisk? Load(string fileName)
    {
        string path = Path.Combine(RepoPaths.Root, "_example-software", "disk", fileName);
        return File.Exists(path) ? MediaLoader.LoadDisk(path) : null;
    }

    /// <summary>The program autostart picks for each of the 23 disk titles (disk 1 of the two-disk ones).</summary>
    [Theory]
    [InlineData("Bruce Lee (1984)(US Gold)[t SJG].zip", "RUN\"BRUCE.BAS")]
    [InlineData("Elite (1985)(Firebird Software).zip", "RUN\"ELITE.BAS")]
    [InlineData("Firelord (1986)(Hewson Consultants)[cr Mickey].zip", "RUN\"FIRELORD.BIN")]
    [InlineData("Footballer of the Year (1986)(Gremlin Graphics Software).dsk", "RUN\"FOTY.BIN")]
    [InlineData("Formula One (1985)(CRL Group).zip", "RUN\"FORMULA1.BAS")]
    [InlineData("Gauntlet (1986)(US Gold).dsk", "RUN\"GAUNTLET.BAS")]
    [InlineData("Gauntlet (1986)(US Gold)[cpm version].dsk", "|CPM")]
    [InlineData("Ghostbusters (1985)(Activision).dsk", "RUN\"GHOST.BAS")]
    [InlineData("Hitchhiker's Guide to the Galaxy, The (1984)(Infocom)[cpm version].zip", "|CPM")]
    [InlineData("Killed Until Dead (1987)(US Gold)(Disk 1 of 2).zip", "RUN\"KILL.BAS")]
    [InlineData("Laser Squad (E,F).dsk", "RUN\"LS.BIN")]
    [InlineData("Lords of Midnight, The (1985)(Beyond Software - Amsoft).zip", "RUN\"DISC")]
    [InlineData("Mission Genocide (1987)(Rotovision).zip", "RUN\"GENOCIDE.BAS")]
    [InlineData("Pirates (1987)(Microprose Software)(Disk 1 of 2).dsk", "RUN\"PIRATES.BIN")]
    [InlineData("Platoon (1988)(Ocean Software).zip", "RUN\"PLATOON.BAS")]
    [InlineData("Prehistorik 2 (1993)(Titus).zip", "RUN\"DISC")]
    [InlineData("Road Runner (1985)(US Gold).zip", "RUN\"DISC")]
    [InlineData("Robocop (1988)(Ocean Software).zip", "RUN\"M.BAS")]
    [InlineData("Rolling Thunder (1988)(US Gold).zip", "RUN\"DISK")]
    [InlineData("Shadow Dancer (1991)(US Gold).zip", "RUN\"DISC")]
    [InlineData("Summer Games (1988)(US Gold)(Disk 1 of 2).zip", "RUN\"DISK")]
    [InlineData("Summer Games 2 (1989)(US Gold)(Disk 1 of 2).zip", "RUN\"SUMMER2.BIN")]
    [InlineData("World Games (1987)(US Gold)(Disk 1 of 2).zip", "RUN\"WGAMES.BIN")]
    [InlineData("California Games (1987)(US Gold)(Disk 1 of 2).zip", "RUN\"-CALIFOR.BIN")]
    [InlineData("Winter Games (1986)(US Gold)(Disk 1 of 2).zip", "RUN\"DISK")]
    [InlineData("Super Cauldron (1992)(Titus).zip", "RUN\"DISC")]
    [InlineData("Switchblade (1991)(Gremlin Graphics Software).zip", "RUN\"SB.BAS")]
    public void Autostart_picks_the_right_program(string fileName, string expected)
    {
        if (Load(fileName) is not { } loaded) return;
        Assert.Equal(expected + "\n", AutoStart.Choose(loaded.Disk, loaded.Name).Command);
    }

    /// <summary>v0.3's goal: given the image, Ghostbusters starts with nothing typed by hand.</summary>
    [Fact]
    public void Ghostbusters_starts_by_itself()
    {
        if (Load("Ghostbusters (1985)(Activision).dsk") is not { } loaded) return;
        var machine = TestMachines.Create(CpcModel.Cpc6128);
        machine.InsertDisk(0, loaded.Disk);
        var autoStart = new AutoStarter(AutoStart.Choose(loaded.Disk, loaded.Name).Command!);
        while (machine.Frame < 800)
        {
            autoStart.BeforeFrame(machine);
            machine.RunFrame();
        }
        Assert.False(autoStart.Hidden);
        // The game, not BASIC: its border is black, where the firmware's is blue.
        Assert.Equal(0xFF000000u, machine.Picture.Pixels[5 * machine.Picture.Width + 5]);
    }

    /// <summary>v0.2's goal: <c>RUN"GHOST</c> loads the game, and it plays its music.</summary>
    [Fact]
    public void Ghostbusters_loads_and_plays_music()
    {
        if (Disk("Ghostbusters (1985)(Activision).dsk") is not { } disk) return;

        var machine = TestMachines.BootAndType(CpcModel.Cpc6128, "RUN\"GHOST\n", 0, disk);
        float peak = 0;
        var samples = new float[machine.Ay.BufferedSamples + 4096];
        while (machine.Frame < 800)
        {
            machine.RunFrame();
            int count = machine.Ay.ReadSamples(samples);
            for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
        }
        Assert.True(peak > 0.1f, $"The sound peaked at {peak:0.000}.");
        // The game has taken over from BASIC: the firmware's blue background is gone.
        Assert.NotEqual(0xFF000063u, machine.Picture.Pixels[100 * machine.Picture.Width + 384]);
    }
}
