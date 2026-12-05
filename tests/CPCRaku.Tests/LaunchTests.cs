using System.IO.Compression;
using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Input;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;

namespace CPCRaku.Tests;

public class AmsdosDirectoryTests
{
    private static readonly byte[] Small = DiskBuilder.Filled(100, 0x41);

    [Fact]
    public void Reads_files_from_a_data_disk()
    {
        var disk = DiskBuilder.AmsdosData(("GAME.BAS", Small), ("CODE.BIN", DiskBuilder.Filled(3000, 1)), ("NOEXT", Small));
        var directory = AmsdosDirectory.Read(disk);
        Assert.Equal(DiskFormat.Data, directory.Format);
        Assert.Equal(["GAME.BAS", "CODE.BIN", "NOEXT"], directory.Files.Select(f => f.FullName));
        var code = directory.Files[1];
        Assert.Equal((24, 3), (code.Records, code.Blocks.Count));   // 3000 bytes: 24 records of 128, three 1K blocks
    }

    [Fact]
    public void Reads_files_from_a_system_disk()
    {
        var directory = AmsdosDirectory.Read(DiskBuilder.Amsdos(system: true, ("DISC.BAS", Small)));
        Assert.Equal(DiskFormat.System, directory.Format);
        Assert.Equal(["DISC.BAS"], directory.Files.Select(f => f.FullName));
    }

    [Fact]
    public void Keeps_attributes_and_users_and_joins_extents()
    {
        var disk = DiskBuilder.AmsdosData();
        DiskBuilder.SetDirectoryEntry(disk, 0, DiskBuilder.Entry(0, "SECRET", "BIN", hidden: true));
        DiskBuilder.SetDirectoryEntry(disk, 1, DiskBuilder.Entry(0, "LOCKED", "BAS", readOnly: true));
        DiskBuilder.SetDirectoryEntry(disk, 2, DiskBuilder.Entry(3, "OTHER", "BAS"));
        DiskBuilder.SetDirectoryEntry(disk, 3, DiskBuilder.Entry(0, "BIG", "BIN", records: 128, extent: 0, blocks: [10, 11]));
        DiskBuilder.SetDirectoryEntry(disk, 4, DiskBuilder.Entry(0, "BIG", "BIN", records: 5, extent: 1, blocks: [12]));
        var files = AmsdosDirectory.Read(disk).Files.ToDictionary(f => f.FullName);

        Assert.True(files["SECRET.BIN"].Hidden);
        Assert.True(files["LOCKED.BAS"].ReadOnly);
        Assert.Equal(3, files["OTHER.BAS"].User);
        Assert.Equal(133, files["BIG.BIN"].Records);
        Assert.Equal([10, 11, 12], files["BIG.BIN"].Blocks);
    }

    [Fact]
    public void Ignores_junk_entries()
    {
        var disk = DiskBuilder.AmsdosData(("REAL.BIN", Small));
        var text = System.Text.Encoding.ASCII.GetBytes("To play this game type RUN\"DISK");
        DiskBuilder.SetDirectoryEntry(disk, 1, [0, .. text]);                              // lower case text
        DiskBuilder.SetDirectoryEntry(disk, 2, DiskBuilder.Entry(0x42, "USER", "BIG"));     // user above 15
        DiskBuilder.SetDirectoryEntry(disk, 3, DiskBuilder.Entry(0, "BLOCK", "BAD", blocks: [250]));   // off the disk
        DiskBuilder.SetDirectoryEntry(disk, 4, DiskBuilder.Entry(0, "DIR", "BLK", blocks: [1]));        // the directory's own block
        DiskBuilder.SetDirectoryEntry(disk, 5, DiskBuilder.Entry(0, "A*B", "BAS"));                     // forbidden character
        DiskBuilder.SetDirectoryEntry(disk, 6, DiskBuilder.Entry(0, "", "BAS"));                        // no name
        DiskBuilder.SetDirectoryEntry(disk, 7, DiskBuilder.Entry(0, "BAD", "BIN", records: 200));        // too many records
        Assert.Equal(["REAL.BIN"], AmsdosDirectory.Read(disk).Files.Select(f => f.FullName));
    }

    [Fact]
    public void Unknown_format_has_no_directory()
    {
        var bytes = DiskBuilder.Extended(1, 1, (_, _) => [new TestSector(0, 0, 0x01, 2, DiskBuilder.Filled(512, 0))]);
        var directory = AmsdosDirectory.Read(DskImage.Parse(bytes, "ibm.dsk"));
        Assert.Equal(DiskFormat.Unknown, directory.Format);
        Assert.Empty(directory.Files);
    }
}

public class AutoStartTests
{
    private static readonly byte[] Small = DiskBuilder.Filled(100, 0x41);

    private static string? Choose(string imageName, params string[] files) =>
        AutoStart.Choose(DiskBuilder.AmsdosData(files.Select(f => (f, Small)).ToArray()), imageName).Command;

    [Fact]
    public void Run_option_wins()
    {
        var disk = DiskBuilder.AmsdosData(("GAME.BAS", Small));
        Assert.Equal("RUN\"OTHER.BIN\n", AutoStart.Choose(disk, "x.dsk", "other.bin").Command);
        Assert.Equal("|CPM\n", AutoStart.Choose(disk, "x.dsk", "cpm").Command);
        Assert.Null(AutoStart.Choose(disk, "x.dsk", "none").Command);
    }

    [Fact]
    public void System_disk_with_nothing_to_run_boots_CPM()
    {
        Assert.Equal("|CPM\n", AutoStart.Choose(DiskBuilder.Amsdos(system: true), "x.dsk").Command);
        Assert.Equal("|CPM\n", AutoStart.Choose(DiskBuilder.Amsdos(system: true, ("GAME.COM", Small), ("GAME.DAT", Small)), "x.dsk").Command);
        Assert.Equal("RUN\"DISC\n", AutoStart.Choose(DiskBuilder.Amsdos(system: true, ("DISC.BAS", Small)), "x.dsk").Command);
    }

    [Fact]
    public void DISC_or_DISK_comes_first() =>
        Assert.Equal("RUN\"DISC\n", Choose("x.dsk", "GAME.BAS", "DISC.BIN"));

    [Fact]
    public void One_BASIC_program() => Assert.Equal("RUN\"GHOST.BAS\n", Choose("x.dsk", "GHOST.BAS", "GHOST.BIN", "GHOST.SCR"));

    [Fact]
    public void Cheat_files_are_ignored() =>
        Assert.Equal("RUN\"SB.BAS\n", Choose("x.dsk", "SB.BAS", "POKES.BAS", "CHEAT.BAS", "TRAINER.BAS", "HACK.BAS", "SB.POK", "X.BAK"));

    [Fact]
    public void Name_match_picks_between_several()
    {
        Assert.Equal("RUN\"BRUCE.BAS\n", Choose("Bruce Lee (1984)(US Gold)[t SJG].dsk", "BRUCE.BAS", "INFLIVES.BAS"));
        Assert.Equal("RUN\"FIRELORD.BIN\n", Choose("Firelord (1986)(Hewson).dsk", "FIRELORD.BIN", "FIRELOR2.BIN", "FIRELOR3.BIN"));
    }

    /// <summary>A sequel's file named with the middle of its name left out: SUMMER2 for Summer Games 2.</summary>
    [Fact]
    public void Name_match_allows_the_middle_left_out()
    {
        Assert.Equal("RUN\"SUMMER2.BIN\n", Choose("Summer Games 2 (1989)(US Gold)(Disk 1 of 2).dsk",
            "B.BIN", "C.BIN", "D.BIN", "E.BIN", "SUMMER2.BI1", "SUMMER2.BI2", "SUMMER2.BI3", "SUMMER2.BIN"));
        Assert.Equal("CAT\n", Choose("Summer Games (1988).dsk", "SUMM2.BIN", "SUMMER3.BIN"));   // the end must match too
        Assert.Equal("CAT\n", Choose("Sum Games 2.dsk", "SUM2.BIN", "X.BIN"));                  // and four letters of the start
    }

    [Fact]
    public void One_binary_file_then_one_blank_extension()
    {
        Assert.Equal("RUN\"FOTY.BIN\n", Choose("x.dsk", "FOTY.BIN", "FOTY.BI1", "FOTY.BI2"));
        Assert.Equal("RUN\"LOADER\n", Choose("x.dsk", "LOADER", "DATA.1", "DATA.2"));
    }

    [Fact]
    public void Otherwise_lists_the_files()
    {
        Assert.Equal("CAT\n", Choose("x.dsk", "A.BIN", "B.BIN"));
        Assert.Equal("CAT\n", Choose("x.dsk"));
        Assert.Equal(AutoStart.NoRuleNotice, AutoStart.Choose(DiskBuilder.AmsdosData(), "x.dsk").Notice);
        Assert.Null(AutoStart.Choose(DiskBuilder.AmsdosData(("DISC.BAS", Small)), "x.dsk").Notice);
    }

    [Fact]
    public void Hidden_and_other_users_files_are_ignored()
    {
        var disk = DiskBuilder.AmsdosData(("GAME.BIN", Small));
        DiskBuilder.SetDirectoryEntry(disk, 1, DiskBuilder.Entry(0, "SECRET", "BAS", hidden: true));
        DiskBuilder.SetDirectoryEntry(disk, 2, DiskBuilder.Entry(2, "OTHER", "BAS"));
        Assert.Equal("RUN\"GAME.BIN\n", AutoStart.Choose(disk, "x.dsk").Command);
    }

    [Fact]
    public void A_hidden_DISC_still_counts()
    {
        // The Shadows of Sergoth: a hidden DISC.BAS and one visible binary.
        var disk = DiskBuilder.AmsdosData(("KEYS.BIN", Small));
        DiskBuilder.SetDirectoryEntry(disk, 1, DiskBuilder.Entry(0, "DISC", "BAS", hidden: true));
        Assert.Equal("RUN\"DISC\n", AutoStart.Choose(disk, "x.dsk").Command);
    }

    [Theory]
    [InlineData("Bruce Lee (1984)(US Gold)[t SJG].dsk", "BRUCELEE")]
    [InlineData("Lords of Midnight, The (1985)(Beyond Software - Amsoft).zip", "LORDSOFMIDNIGHTTHE")]
    [InlineData("Laser Squad (E,F).dsk", "LASERSQUAD")]
    public void Image_names_are_normalised(string name, string expected) =>
        Assert.Equal(expected, AutoStart.NormaliseImageName(name));
}

/// <summary>Autostart in a running machine.</summary>
public class AutoStarterTests
{
    [Theory]
    [InlineData(CpcModel.Cpc6128)]
    [InlineData(CpcModel.Cpc464)]
    [InlineData(CpcModel.Cpc464Ddi1)]
    public void Notices_the_Ready_prompt(CpcModel model)
    {
        var machine = TestMachines.Create(model);
        while (!machine.HasWaitedForKey && machine.Frame < 200) machine.RunFrame();
        Assert.InRange(machine.Frame, 30, 80);
    }

    [Fact]
    public void Types_the_command_and_shows_the_screen_once_the_program_has_started()
    {
        var disk = DiskBuilder.AmsdosData(("HELLO.BAS", DiskBuilder.AsciiBasic("10 MODE 1:INK 0,0:PRINT \"Started\"", "20 GOTO 20")));
        var machine = TestMachines.Create();
        machine.InsertDisk(0, disk);
        var autoStart = new AutoStarter(AutoStart.Choose(disk, "hello.dsk").Command!);

        var phases = new List<AutoStarter.Phase>();
        while (autoStart.Hidden && machine.Frame < 1000)
        {
            autoStart.BeforeFrame(machine);
            if (phases.LastOrDefault() != autoStart.Current || phases.Count == 0) phases.Add(autoStart.Current);
            machine.RunFrame();
        }
        Assert.False(autoStart.Hidden);
        Assert.Equal([AutoStarter.Phase.WaitingForPrompt, AutoStarter.Phase.Settling, AutoStarter.Phase.Typing,
            AutoStarter.Phase.Starting, AutoStarter.Phase.Running], phases.Distinct());
        // The screen showed when the program's MODE 1 blanked the pens to clear the screen ...
        Assert.InRange(autoStart.StartedAt, 100, 300);
        // ... and the program went on to INK 0,0 (hardware colour 20, black), which the firmware sends at a frame flyback.
        machine.RunTo(machine.Frame + 10);
        Assert.Equal(20, machine.GateArray.Ink(0));
        Assert.Equal("", autoStart.Skipped);
    }

    [Fact]
    public void Shows_the_screen_after_an_error_once_the_disk_is_idle()
    {
        var disk = DiskBuilder.AmsdosData(("GAME.BAS", DiskBuilder.Filled(10, 0x41)));
        var machine = TestMachines.Create();
        machine.InsertDisk(0, disk);
        var autoStart = new AutoStarter("RUN\"MISSING\n");
        while (autoStart.Hidden && machine.Frame < 2000)
        {
            autoStart.BeforeFrame(machine);
            machine.RunFrame();
        }
        // "MISSING not found" leaves BASIC waiting for a key again, which shows the screen at once.
        Assert.False(autoStart.Hidden);
        Assert.True(autoStart.StartedAt < 400, $"Shown at frame {autoStart.StartedAt}.");
    }
}

public class JoystickTests
{
    [Fact]
    public void Joystick_0_is_row_9_and_joystick_1_shares_row_6()
    {
        var keyboard = new Keyboard();
        keyboard.SetJoystick(0, JoystickState.Up | JoystickState.Fire1);
        Assert.Equal(0xFF & ~0x21, keyboard.ReadRow(9));
        Assert.True(keyboard.IsPressed(CpcKey.Joy0Up));

        keyboard.SetJoystick(1, JoystickState.Right | JoystickState.Fire2);
        Assert.True(keyboard.IsPressed(CpcJoystick1.Right));
        Assert.True(keyboard.IsPressed(CpcJoystick1.Fire2));
        Assert.False(keyboard.IsPressed(CpcJoystick1.Up));

        keyboard.SetJoystick(0, JoystickState.None);
        Assert.Equal(0xFF, keyboard.ReadRow(9));
    }

    [Fact]
    public void Joysticks_are_independent_of_the_keys()
    {
        var keyboard = new Keyboard();
        keyboard.SetJoystick(0, JoystickState.Left);
        keyboard.ReleaseAll();                       // the player's keys, every frame
        Assert.True(keyboard.IsPressed(CpcKey.Joy0Left));
    }

    [Fact]
    public void Counts_the_frames_with_a_new_press_but_not_typing()
    {
        var keyboard = new Keyboard();
        void Frame(Action held) { keyboard.ReleaseAll(); held(); keyboard.NotePresses(); }   // as the front end does

        Frame(() => keyboard.Press(CpcKey.Space));
        Frame(() => keyboard.Press(CpcKey.Space));                  // still held
        Frame(() => { });                                           // let go
        Frame(() => keyboard.SetTyped(CpcKey.A, shift: false));     // typed for the player
        Assert.Equal(1, keyboard.PlayerPresses);

        keyboard.SetTyped(null, false);
        Frame(() => keyboard.SetJoystick(0, JoystickState.Up));
        Frame(() => keyboard.SetJoystick(0, JoystickState.Up | JoystickState.Fire2));
        Frame(() => keyboard.SetJoystick(0, JoystickState.Fire2));   // a release
        Assert.Equal(3, keyboard.PlayerPresses);
    }
}

public class MediaLoaderTests
{
    [Fact]
    public void Opens_a_disk_inside_a_zip()
    {
        string zipPath = Path.Combine(Path.GetTempPath(), $"cpcraku-test-{Guid.NewGuid():N}.zip");
        try
        {
            var bytes = DiskBuilder.Standard(40, c => [new TestSector((byte)c, 0, 0xC1, 2, DiskBuilder.Filled(512, 0xE5))]);
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var readme = zip.CreateEntry("readme.txt").Open()) readme.Write("hello"u8);
                using var entry = zip.CreateEntry("Some Game (1986).dsk").Open();
                entry.Write(bytes);
            }
            var loaded = MediaLoader.LoadDisk(zipPath);
            Assert.Equal("Some Game (1986).dsk", loaded.Name);
            Assert.Equal(40, loaded.Disk.Cylinders);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    [Fact]
    public void Rejects_other_files() =>
        Assert.Throws<InvalidDataException>(() => MediaLoader.LoadDisk("game.tap"));
}
