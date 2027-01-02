using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;
using CPCRaku.Core.State;
using CPCRaku.Core.Video;

namespace CPCRaku.Tests;

/// <summary>Software that needs a 6128, run on a 464: started again, or a notice.</summary>
public class GameSessionTests
{
    /// <summary>Calls GRA SET BACK (a 6128 firmware routine), then marks memory to show it carried on.</summary>
    private static readonly DskImage CallsA6128Routine = DiskBuilder.AmsdosData(("GAME.BAS", DiskBuilder.AsciiBasic(
        "10 POKE &4000,&CD:POKE &4001,&46:POKE &4002,&BD:POKE &4003,&C9:CALL &4000",
        "20 POKE &5000,77",
        "30 GOTO 30")));

    /// <summary>Switches in the extra memory (which a 464 ignores), then marks memory.</summary>
    private static readonly DskImage SwitchesMemory = DiskBuilder.AmsdosData(("GAME.BAS", DiskBuilder.AsciiBasic(
        "10 OUT &7F00,&C4:OUT &7F00,&C0",
        "20 POKE &5000,77",
        "30 GOTO 30")));

    /// <summary>Loads GAME.BAS's next file, then waits.</summary>
    private static readonly DskImage LoadsAFile = DiskBuilder.AmsdosData(
        ("GAME.BAS", DiskBuilder.AsciiBasic("10 LOAD\"DATA.BIN\",&4000", "20 GOTO 20")),
        ("DATA.BIN", [1, 2, 3, 4]));

    /// <summary>Asks for a file that no disk has.</summary>
    private static readonly DskImage AsksForAMissingFile = DiskBuilder.AmsdosData(
        ("GAME.BAS", DiskBuilder.AsciiBasic("10 LOAD\"NOTHERE.BIN\"", "20 GOTO 20")));

    private static GameSession Start(CpcModel model, bool verbose, List<string>? log, string? notice, params DskImage[] disks) =>
        new GameSession(m =>
        {
            var machine = TestMachines.Create(m);
            machine.UseFiles(new FileStore(disks));
            return (machine, new AutoStarter("RUN\"GAME\n") { Notice = notice });
        }) { Log = log is null ? null : log.Add, Verbose = verbose }.Begin(model);

    /// <summary>Runs to the frame, calling <paramref name="each"/> after every frame.</summary>
    private static GameSession RunTo(GameSession session, int frames, Action<GameSession>? each = null)
    {
        while (session.Machine.Frame < frames)
        {
            session.AutoStart?.BeforeFrame(session.Machine);
            session.Machine.RunFrame();
            session.RestartIfNeeded();
            each?.Invoke(session);
        }
        return session;
    }

    private static GameSession Run(DskImage disk, CpcModel model, int frames, List<string>? log = null) =>
        RunTo(Start(model, verbose: false, log, notice: null, disk), frames);

    [Fact]
    public void Software_sure_to_need_a_6128_starts_again_on_one()
    {
        var log = new List<string>();
        var session = Run(CallsA6128Routine, CpcModel.Cpc464Ddi1, 400, log);
        Assert.Equal(CpcModel.Cpc6128, session.Machine.Model);
        Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));   // and runs there
        Assert.Contains("started again", session.Notice);
        Assert.Contains(log, line => line.Contains("GRA SET BACK") && line.Contains("Started again on the 6128"));
    }

    [Fact]
    public void Software_that_may_need_a_6128_carries_on_with_a_notice()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc464Ddi1, 400);
        Assert.Equal(CpcModel.Cpc464Ddi1, session.Machine.Model);
        Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));
        Assert.Contains("may need a CPC 6128", session.Notice);

        // The notice goes after its time.
        session.Machine.RunTo(session.Machine.Frame + GameSession.NoticeMilliseconds / 19 + 1);
        Assert.Null(session.Notice);
    }

    [Fact]
    public void The_6128_runs_either_without_a_word()
    {
        foreach (var disk in new[] { CallsA6128Routine, SwitchesMemory })
        {
            var session = Run(disk, CpcModel.Cpc6128, 400);
            Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));
            Assert.Null(session.Notice);
        }
    }

    [Fact]
    public void The_notice_is_drawn_over_the_bottom_of_the_picture()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc464Ddi1, 400);
        var picture = session.Machine.Picture;
        var scratch = new FrameBuffer(picture.Width, picture.Height);
        var shown = session.Picture(picture, scratch);
        Assert.Same(scratch, shown);
        int changedTop = 0, changedBottom = 0;
        for (int i = 0; i < picture.Pixels.Length; i++)
            if (shown.Pixels[i] != picture.Pixels[i])
            {
                if (i / picture.Width < picture.Height / 2) changedTop++;
                else changedBottom++;
            }
        Assert.Equal(0, changedTop);
        Assert.True(changedBottom > 1000, $"{changedBottom} pixels changed.");
    }

    [Theory]
    [InlineData("Short.", new[] { "Short." })]
    [InlineData("one two three four", new[] { "one two", "three", "four" })]
    [InlineData("abcdefghijkl", new[] { "abcdefg", "hijkl" })]
    [InlineData("first\nsecond", new[] { "first", "second" })]
    public void Notices_wrap_at_spaces(string text, string[] expected) =>
        Assert.Equal(expected, Notice.Wrap(text, columns: 7));

    [Fact]
    public void The_disk_light_comes_on_as_files_load_and_goes_after()
    {
        bool lit = false;
        var labels = new HashSet<string>();
        var session = RunTo(Start(CpcModel.Cpc6128, verbose: false, null, null, LoadsAFile), 400, s =>
        {
            s.Update();
            foreach (var light in s.Lights)
            {
                labels.Add(light.Label);
                lit |= light.Lit;
            }
        });
        Assert.True(lit);
        Assert.Equal(["Disk"], labels);
        session.Update();
        Assert.Empty(session.Lights);   // long since idle
    }

    [Fact]
    public void With_several_disks_the_light_says_which_is_in()
    {
        var other = DiskBuilder.AmsdosData(("OTHER.BIN", [9]));
        var labels = new HashSet<string>();
        RunTo(Start(CpcModel.Cpc6128, verbose: false, null, null, LoadsAFile, other), 300, s =>
        {
            s.Update();
            foreach (var light in s.Lights) labels.Add(light.Label);
        });
        Assert.Equal(["Disk 1/2"], labels);
    }

    [Fact]
    public void Status_lines_show_only_when_verbose()
    {
        var seen = new HashSet<string>();
        RunTo(Start(CpcModel.Cpc6128, verbose: true, null, null, LoadsAFile), 300, s => seen.UnionWith(s.StatusLines));
        Assert.Contains("Loading GAME.BAS", seen);
        Assert.Contains("Loading DATA.BIN", seen);

        var quiet = RunTo(Start(CpcModel.Cpc6128, verbose: false, null, null, LoadsAFile), 300, s => Assert.Empty(s.StatusLines));
        quiet.Status("Asked for", always: true);
        Assert.Equal(["Asked for"], quiet.StatusLines);
    }

    [Fact]
    public void A_file_on_none_of_the_disks_is_logged()
    {
        var log = new List<string>();
        RunTo(Start(CpcModel.Cpc6128, verbose: false, log, null, AsksForAMissingFile), 300);
        Assert.Contains(log, line => line.Contains("NOTHERE.BIN") && line.Contains("isn't on any of the disks"));
    }

    [Fact]
    public void Restarting_starts_the_software_again_on_the_same_model()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc6128, 400);
        var before = session.Machine;
        session.Machine.Memory.Write(0x5000, 0);
        Assert.True(session.Restart());
        Assert.NotSame(before, session.Machine);
        Assert.Equal(CpcModel.Cpc6128, session.Machine.Model);
        Assert.Equal(0, session.Machine.Frame);
        Assert.Contains("Started again", session.StatusLines);   // shown even without --verbose
        RunTo(session, 400);
        Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));
    }

    [Fact]
    public void Paused_says_so_in_the_middle_of_the_picture()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc6128, 400);
        var picture = session.Machine.Picture;
        var scratch = new FrameBuffer(picture.Width, picture.Height);
        Assert.Same(picture, session.Picture(picture, scratch));   // nothing to draw
        session.Paused = true;
        var shown = session.Picture(picture, scratch);
        int middle = picture.Height / 2 * picture.Width + picture.Width / 2;
        Assert.NotEqual(picture.Pixels[middle], shown.Pixels[middle]);
    }

    [Fact]
    public void An_autostart_notice_is_shown_as_it_starts()
    {
        var session = Start(CpcModel.Cpc6128, verbose: false, null, AutoStart.NoRuleNotice, LoadsAFile);
        Assert.Equal(AutoStart.NoRuleNotice, session.Notice);
    }

    [Fact]
    public void The_lights_are_drawn_in_the_top_right_corner()
    {
        var frame = new FrameBuffer(Screen.Width, Screen.Height);
        frame.Fill(0xFF808080);
        Overlay.DrawLights(frame, TestMachines.Rom("OS_6128.ROM"), [new ActivityLight("Disk 1/2", true, Overlay.DiskColour)]);
        for (int i = 0; i < frame.Pixels.Length; i++)
            if (frame.Pixels[i] != 0xFF808080)
            {
                Assert.True(i % frame.Width >= frame.Width / 2, "drawn in the left half");
                Assert.True(i / frame.Width < 20, "drawn below the top");
            }
        Assert.Contains(Overlay.DiskColour, frame.Pixels);
    }

    [Fact]
    public void Page_Down_and_Page_Up_change_the_disk()
    {
        var disk2 = DiskBuilder.AmsdosData();
        var session = Start(CpcModel.Cpc6128, verbose: false, null, notice: null, LoadsAFile, disk2);
        var store = session.Machine.Files!.Store;

        Assert.True(session.ChangeMedia(+1));
        Assert.Equal(1, store.CurrentDisk);
        Assert.Same(disk2, session.Machine.Fdc!.Drives[0].Disk);
        Assert.Contains("Disk 2 of 2 in drive A", session.StatusLines);

        Assert.False(session.ChangeMedia(+1));
        Assert.Contains("Disk 2 is the last disk", session.StatusLines);
        Assert.True(session.ChangeMedia(-1));
        Assert.Equal(0, store.CurrentDisk);
        Assert.False(session.ChangeMedia(-1));
        Assert.Contains("Disk 1 is the first disk", session.StatusLines);
    }

    [Fact]
    public void With_one_disk_there_is_nothing_to_change_to()
    {
        var session = Start(CpcModel.Cpc6128, verbose: false, null, notice: null, LoadsAFile);
        Assert.False(session.ChangeMedia(+1));
        Assert.Contains("There's only one disk or tape to use", session.StatusLines);
    }

    [Fact]
    public void Page_Down_and_Page_Up_change_the_tape_side()
    {
        // A tape that's only a tone: ZXTape! 1.20, then block &12 (2,168 µs pulses, 16 of them).
        byte[] cdt = [.. "ZXTape!"u8, 0x1A, 1, 20, 0x12, 0x78, 0x08, 0x10, 0x00];
        var sides = new[] { CdtImage.Parse(cdt, "a.cdt"), CdtImage.Parse(cdt, "b.cdt") };
        var session = new GameSession(m =>
        {
            var machine = TestMachines.Create(m);
            machine.UseTapes(sides);
            return (machine, null);
        }).Begin(CpcModel.Cpc464);

        Assert.True(session.ChangeMedia(+1));
        Assert.Equal(1, session.Machine.CurrentTape);
        Assert.Same(sides[1], session.Machine.Tape.Tape);
        Assert.Equal(0, session.Machine.Tape.Position);
        Assert.Contains("Tape 2 of 2 in, rewound", session.StatusLines);
        Assert.False(session.ChangeMedia(+1));
        Assert.True(session.ChangeMedia(-1));
        Assert.Equal(0, session.Machine.CurrentTape);
    }

    [Theory]
    [InlineData(CpcModel.Cpc6128, 128)]
    [InlineData(CpcModel.Cpc464, 64)]
    public void A_state_dump_has_the_registers_the_memory_and_the_picture(CpcModel model, int ramK)
    {
        var machine = TestMachines.Create(model).RunTo(TestMachines.BootFrames);
        string folder = Path.Combine(Path.GetTempPath(), "cpcraku-dump-" + Guid.NewGuid().ToString("N"));
        try
        {
            StateDump.Write(machine, folder);
            string state = File.ReadAllText(Path.Combine(folder, "state.txt"));
            Assert.Contains($"PC {machine.Cpu.PC:X4}", state);
            Assert.Contains("Code from PC", state);
            Assert.Equal(ramK * 1024, new FileInfo(Path.Combine(folder, "ram.bin")).Length);
            Assert.Equal(65536, new FileInfo(Path.Combine(folder, "memory.bin")).Length);
            Assert.True(File.Exists(Path.Combine(folder, "screen.png")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // ---- F5 and F6: the quick save -------------------------------------------

    private static StateSlot TempSlot() => new(Path.Combine(Path.GetTempPath(), "cpcraku-tests", Guid.NewGuid().ToString("N")));

    private static void Remove(StateSlot slot)
    {
        if (Directory.Exists(slot.Folder)) Directory.Delete(slot.Folder, recursive: true);
    }

    [Fact]
    public void F6_carries_on_from_where_F5_saved()
    {
        var slot = TempSlot();
        try
        {
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 300);
            Assert.False(session.AutoStart!.Hidden);
            var ram = Enumerable.Range(0, session.Machine.Memory.RamBanks).Select(b => session.Machine.Memory.Bank(b).ToArray()).ToList();
            Assert.True(session.SaveState(slot));
            Assert.True(File.Exists(slot.StatePath));
            Assert.True(File.Exists(slot.PicturePath));
            Assert.Contains("Saved: F6 carries on from here", session.StatusLines);

            RunTo(session, 350);
            session.Machine.Memory.Write(0x6000, 0x99);
            Assert.True(session.LoadState(slot));
            Assert.Equal(300, session.Machine.Frame);
            Assert.Equal(0, session.Machine.Memory.ReadRam(0x6000));
            for (int bank = 0; bank < ram.Count; bank++) Assert.Equal(ram[bank], session.Machine.Memory.Bank(bank).ToArray());
            Assert.Null(session.AutoStart);
            Assert.Contains("Loaded the saved game", session.StatusLines);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void F5_waits_until_the_game_has_started()
    {
        var slot = TempSlot();
        var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
        Assert.True(session.AutoStart!.Hidden);
        Assert.False(session.SaveState(slot));
        Assert.False(slot.Exists);
        Assert.Contains("The game is still starting: save once it's going", session.StatusLines);
    }

    [Fact]
    public void F6_with_nothing_saved_says_so()
    {
        var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
        Assert.False(session.LoadState(TempSlot()));
        Assert.Contains("Nothing saved yet: F5 saves", session.StatusLines);
    }

    [Fact]
    public void A_state_saved_on_another_model_carries_on_on_that_model()
    {
        var slot = TempSlot();
        try
        {
            Assert.True(Run(LoadsAFile, CpcModel.Cpc6128, 300).SaveState(slot));
            var session = Run(LoadsAFile, CpcModel.Cpc464Ddi1, 5);
            Assert.True(session.LoadState(slot));
            Assert.Equal(CpcModel.Cpc6128, session.Machine.Model);
            Assert.Equal(300, session.Machine.Frame);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void A_damaged_state_is_refused_with_a_notice()
    {
        var slot = TempSlot();
        try
        {
            Directory.CreateDirectory(slot.Folder);
            File.WriteAllBytes(slot.StatePath, [1, 2, 3]);
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 300);
            Assert.False(session.LoadState(slot));
            Assert.Contains("couldn't be loaded", session.Notice);
            Assert.Equal(300, session.Machine.Frame);   // carries on as it was
        }
        finally
        {
            Remove(slot);
        }
    }

    // ---- Carrying on after quitting ------------------------------------------

    /// <summary>A resume slot holding the state of <see cref="LoadsAFile"/> quit at frame 300.</summary>
    private static StateSlot QuitAt300()
    {
        var slot = new StateSlot(TempSlot().Folder, "resume");
        Assert.True(Run(LoadsAFile, CpcModel.Cpc6128, 300).SaveOnQuit(slot));
        return slot;
    }

    [Fact]
    public void Quitting_saves_and_the_next_start_offers_to_carry_on()
    {
        var slot = QuitAt300();
        try
        {
            Assert.True(File.Exists(slot.StatePath));
            Assert.True(File.Exists(slot.PicturePath));
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
            Assert.False(session.ResumeOffered);
            Assert.True(session.OfferResume(slot));
            RunTo(session, 100);   // the game starts afresh behind the offer
            Assert.True(session.ResumeOffered);

            Assert.True(session.AcceptResume());
            Assert.Equal(300, session.Machine.Frame);
            Assert.Null(session.AutoStart);
            Assert.False(session.ResumeOffered);
            Assert.Contains("Carrying on where you left off", session.StatusLines);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void The_offer_to_carry_on_shows_over_the_picture()
    {
        var slot = QuitAt300();
        try
        {
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 300);
            var scratch = new FrameBuffer(Screen.Width, Screen.Height);
            var plain = session.Picture(session.Machine.Picture, scratch).Pixels.ToArray();
            Assert.True(session.OfferResume(slot));
            var offered = session.Picture(session.Machine.Picture, scratch).Pixels;
            Assert.NotEqual(plain, offered);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void The_offer_to_carry_on_counts_down_the_seconds()
    {
        var slot = QuitAt300();
        try
        {
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
            Assert.True(session.OfferResume(slot));
            Assert.Equal(5, session.ResumeOfferSecondsLeft);
            Assert.StartsWith("Carry on where you left off? 5\n", session.ResumeOfferText);
            RunTo(session, 5 + 55);   // just over a second
            Assert.Equal(4, session.ResumeOfferSecondsLeft);
            Assert.StartsWith("Carry on where you left off? 4\n", session.ResumeOfferText);
            RunTo(session, 5 + 240);   // just under five
            Assert.Equal(1, session.ResumeOfferSecondsLeft);
            RunTo(session, 5 + 255);
            Assert.Equal(0, session.ResumeOfferSecondsLeft);
            Assert.Null(session.ResumeOfferText);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void The_offer_to_carry_on_goes_after_a_few_seconds()
    {
        var slot = QuitAt300();
        try
        {
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
            Assert.True(session.OfferResume(slot));
            RunTo(session, 5 + GameSession.ResumeOfferMilliseconds / 20 + 25);
            Assert.False(session.ResumeOffered);
            long frame = session.Machine.Frame;
            Assert.False(session.AcceptResume());   // F6 is the quick slot's again
            Assert.Equal(frame, session.Machine.Frame);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void Quitting_while_the_offer_shows_keeps_where_the_player_had_got_to()
    {
        var slot = QuitAt300();
        try
        {
            var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
            Assert.True(session.OfferResume(slot));
            RunTo(session, 150);
            Assert.False(session.AutoStart!.Hidden);
            Assert.False(session.SaveOnQuit(slot));
            Assert.Equal(300, MachineState.ReadInfo(slot.Read()).Frame);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void Quitting_while_the_game_is_still_starting_saves_nothing()
    {
        var slot = new StateSlot(TempSlot().Folder, "resume");
        var session = Run(LoadsAFile, CpcModel.Cpc6128, 5);
        Assert.True(session.AutoStart!.Hidden);
        Assert.False(session.SaveOnQuit(slot));
        Assert.False(slot.Exists);
    }

    [Fact]
    public void There_is_no_offer_with_nothing_saved_or_for_other_disks()
    {
        var slot = QuitAt300();
        try
        {
            Assert.False(Run(LoadsAFile, CpcModel.Cpc6128, 5).OfferResume(new StateSlot(TempSlot().Folder, "resume")));
            var others = Start(CpcModel.Cpc6128, verbose: false, log: null, notice: null, LoadsAFile, AsksForAMissingFile);
            Assert.False(others.OfferResume(slot));
            Assert.False(others.ResumeOffered);
            Assert.False(others.Resume(slot));
            Assert.Equal(0, others.Machine.Frame);
        }
        finally
        {
            Remove(slot);
        }
    }

    [Fact]
    public void Resume_carries_on_without_asking()
    {
        var slot = QuitAt300();
        try
        {
            var session = Start(CpcModel.Cpc464Ddi1, verbose: false, log: null, notice: null, LoadsAFile);
            Assert.True(session.Resume(slot));
            Assert.Equal(CpcModel.Cpc6128, session.Machine.Model);
            Assert.Equal(300, session.Machine.Frame);
            Assert.False(session.ResumeOffered);
        }
        finally
        {
            Remove(slot);
        }
    }
}
