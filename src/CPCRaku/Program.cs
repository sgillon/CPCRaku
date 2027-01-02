using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;
using CPCRaku.Core.Memory;
using CPCRaku.Core.State;
using CPCRaku.Profiles;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

internal static unsafe class Program
{
    private const string Usage = """
        CPCRaku - an Amstrad CPC 6128 and 464 (with or without a DDI-1) emulator.

        Experimental: CPCRaku starts the software on a disk or tape by
        itself, and loads its files instantly from any of its disks and
        from tapes in the firmware's format. The games tried so far are
        in GAMES.md, and the plan in docs/roadmap.md.

        Usage:
          CPCRaku <image.dsk|image.cdt|archive.zip|list.m3u>... [options]
              Load the disks and tapes (a zip can hold several, or a playlist),
              put the first disk in drive A and the first tape in the deck, and
              start the software: the disk's, or if there's no disk, the tape's.
          CPCRaku [options]
              Start the CPC at the BASIC prompt.
          CPCRaku --sdl-test [--display=N] [--frames=N]
              Check the window, sound, keyboard and gamepads (no emulation).
          CPCRaku --about
              Show the ROM copyright notice and check the bundled ROMs.
          CPCRaku --files <image.dsk|archive.zip|list.m3u>...
              List the files on each disk, with the checksums a profile's
              [Match] section uses.
          CPCRaku --version
          CPCRaku --help

        Options:
          --model=6128|464|464ddi1
                                The machine (default 6128). 464ddi1 is the
                                464 with the DDI-1 disk interface; a plain
                                464 given a disk gets one. Software that
                                needs a 6128 starts again on one.
          --run=FILE|cpm|none   What to start: a file on the disk, CP/M, or
                                nothing (just boot). Chosen automatically if
                                left out.
          --log-files           Print each file the software opens or saves,
                                each disk change, and each tape block read
                                instantly.
          --verbose             Show what happens in the window as it
                                happens: disks and tapes going in, and
                                files loading and saving.
          --traps=off           Load files through the emulated disk drive
                                and tape signal only, as a real CPC would
                                (slower).
          --profile=FILE|none   Use this game profile, or none, rather than
                                the one that matches the disks.
          --state=FILE          Carry on from a save state (the machine.state
                                in an F8 dump), given the same disks or tapes.
          --resume[=ask|auto|off]
                                Quitting saves the game as it is, and the next
                                start offers to carry on from there (--resume
                                or ask), or carries on without asking (auto).
                                Off by default: settings.ini can turn it on
                                for every game.
          --display=N           Window scale, 1 to 3 (default 1).
          --scanlines[=off]     Darken every second row of the picture, as
                                the gaps between a monitor's lines would
                                (off by default; screenshots never have them).
          --frames=N            Stop after N frames (50 a second).
          --headless            No window: run --frames frames (default 250) and stop.
          --screenshot=FILE     Save the last frame as a PNG.
          --wav=FILE            With --headless: save the sound as a WAV file.
          --type=TEXT           Type TEXT on the CPC keyboard; \n is RETURN.
          --type-at=N           The frame to start typing at (default 100).

        A playlist (.m3u) lists images one per line, relative to it. Lines
        starting #CPCRAKU: give settings, such as #CPCRAKU:run=PIRATES.BIN,
        #CPCRAKU:model=6128, #CPCRAKU:scanlines or #CPCRAKU:resume; the
        command line wins.
        Files the software saves go in the saves folder next to CPCRaku, in a
        folder named after the image or playlist. A disk the software writes
        sectors to is kept there too (in "disks") and used instead of the
        original next time.

        Game profiles, in the profiles folder next to CPCRaku, tell it how
        particular games change disks and save. Put your own in profiles\user,
        where they win over the ones that come with CPCRaku; start from
        profiles\_template.ini.

        settings.ini, next to CPCRaku, can set each controller's fire buttons,
        and turn --resume on for every game; start from settings.example.ini.
        --sdl-test shows the button numbers.

        Each run in a window is logged in the logs folder next to CPCRaku
        (the newest 10 are kept): send the log with a bug report.

        Keys are mapped by character: what a key types on the PC, it types on
        the CPC. The keypad is the CPC's F0 to F9; Alt or End is COPY; Delete is
        CLR; F11 or Alt+Enter is full screen; F7 turns scanlines on and off.
        F5 saves the game as it is (one save for each game, kept with its
        other saves) and F6 carries on from it. With --resume, when the next
        start offers to carry on where you left off, F6 (or Start on a pad)
        says yes.
        """;

    /// <summary>
    /// The blank disk that comes after the game's own when its profile says it
    /// saves to a disk of its own, and its name in <c>saves\&lt;name&gt;\disks</c>.
    /// </summary>
    private const string SaveDiskName = "Save disk.dsk";

    private const string RomNotice = """
        The CPC system ROMs are copyright Amstrad plc and Locomotive Software Ltd.
        Amstrad have kindly given their permission for the redistribution of
        their copyrighted material but retain that copyright.
        """;

    /// <summary>True for runs that report errors on the console only.</summary>
    private static bool _consoleOnly;

    private static int Main(string[] args)
    {
        WindowsConsole.Attach();
        // Runs in a window are logged: from a launcher, nobody sees the console.
        if (!args.Any(a => a is "--headless" or "--about" or "--files" or "--version" or "--help" or "-h" or "/?" or "--sdl-test"))
            RunLog.Start(args);
        bool sdlTest = false, about = false, headless = false, traps = true, modelGiven = false, logFiles = false, listFiles = false, verbose = false;
        int scale = 1;
        bool? scanlines = null;   // null: as the playlist says, else off
        ResumeMode? resume = null;   // null: as the playlist says, else settings.ini, else off
        string resumeFrom = "the command line";
        long frames = -1, typeAt = DefaultTypeAt;
        var model = CpcModel.Cpc6128;
        string? screenshotPath = null, wavPath = null, typeText = null, run = null, profileOption = null, statePath = null;
        var mediaPaths = new List<string>();

        foreach (var arg in args)
        {
            if (arg is "--help" or "-h" or "/?") return ShowUsage();
            else if (arg == "--version") { Console.WriteLine($"CPCRaku {RunLog.FullVersion}"); return 0; }
            else if (arg == "--sdl-test") sdlTest = true;
            else if (arg == "--about") about = true;
            else if (TryValue(arg, "--display=", out var d) && int.TryParse(d, out scale) && scale is >= 1 and <= 3) { }
            else if (arg == "--scanlines") scanlines = true;
            else if (TryValue(arg, "--scanlines=", out var sl) && ParseOnOff(sl) is { } on) scanlines = on;
            else if (TryValue(arg, "--frames=", out var f) && long.TryParse(f, out frames) && frames >= 0) { }
            else if (arg == "--headless") headless = true;
            else if (TryValue(arg, "--model=", out var m) && ParseModel(m) is { } chosen) { model = chosen; modelGiven = true; }
            else if (TryValue(arg, "--screenshot=", out var shot) && shot.Length > 0) screenshotPath = shot;
            else if (TryValue(arg, "--wav=", out var wav) && wav.Length > 0) wavPath = wav;
            else if (TryValue(arg, "--run=", out var r) && r.Length > 0) run = r;
            else if (TryValue(arg, "--type=", out var text)) typeText = Unescape(text);
            else if (TryValue(arg, "--type-at=", out var at) && long.TryParse(at, out typeAt) && typeAt >= 0) { }
            else if (TryValue(arg, "--traps=", out var t) && t is "on" or "off") traps = t == "on";
            else if (arg == "--log-files") logFiles = true;
            else if (arg == "--verbose") verbose = true;
            else if (arg == "--files") listFiles = true;
            else if (TryValue(arg, "--profile=", out var pr) && pr.Length > 0) profileOption = pr;
            else if (TryValue(arg, "--state=", out var st) && st.Length > 0) statePath = st;
            else if (arg == "--resume") resume = ResumeMode.Ask;
            else if (TryValue(arg, "--resume=", out var rs) && AppSettings.ParseResume(rs) is { } mode) resume = mode;
            else if (!arg.StartsWith('-')) mediaPaths.Add(arg);
            else return Fail($"Unrecognised option: {arg}\n\n{Usage}");
        }

        if (about) { _consoleOnly = true; return ShowAbout(); }
        if (listFiles) { _consoleOnly = true; return ListFiles(mediaPaths); }

        GameProfile? namedProfile = null;
        if (profileOption is not (null or "none"))
        {
            try
            {
                namedProfile = GameProfile.Load(profileOption, WarnProfile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Fail($"Can't read the profile {profileOption}: {ex.Message}");
            }
        }
        if (sdlTest) return RunSdlTest(scale, Math.Max(frames, 0));
        if (headless) _consoleOnly = true;

        MediaSet? media = null;
        Func<CpcModel, AutoStartChoice>? chooseStart = null;
        DiskSaves? diskSaves = null;
        GameProfile? profile = null;
        int? saveDisk = null;
        string? savesFolder = null;
        if (mediaPaths.Count > 0)
        {
            try
            {
                media = MediaLoader.Load(mediaPaths);
                profile = profileOption is not null ? namedProfile : media.Disks.Count > 0 ? FindProfile(media) : null;
                if (profile is not null) Console.WriteLine($"Profile: {profile.Name} ({Path.GetFileName(profile.Path)}).");
                if (profile?.Saving == SavingMethod.SaveDisk)
                {
                    // A blank disk after the game's own, for the game to keep
                    // its saves on. Kept, once written to, as any disk is.
                    saveDisk = media.Disks.Count;
                    media = media with { Disks = [.. media.Disks, new LoadedDisk(DskImage.BlankData(SaveDiskName), SaveDiskName)] };
                }
                savesFolder = Path.Combine(AppContext.BaseDirectory, "saves", media.Name);
                diskSaves = new DiskSaves(Path.Combine(savesFolder, "disks")) { Log = Console.WriteLine };
                media = media with { Disks = diskSaves.Restore(media.Disks) };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Fail($"Can't open {Path.GetFileName(mediaPaths[0])}: {ex.Message}");
            }

            // Playlist settings, where the command line didn't say.
            foreach (var (name, value) in media.Settings)
            {
                switch (name)
                {
                    case "model" when ParseModel(value) is { } chosen:
                        if (!modelGiven) model = chosen;
                        break;
                    case "run" when value.Length > 0:
                        run ??= value;
                        break;
                    case "scanlines" when (value.Length == 0 ? true : ParseOnOff(value)) is { } on:
                        scanlines ??= on;
                        break;
                    case "resume" when AppSettings.ParseResume(value) is { } mode:
                        if (resume is null) (resume, resumeFrom) = (mode, "the playlist");
                        break;
                    default:
                        Console.Error.WriteLine($"Ignoring the playlist setting {name}={value}: not one CPCRaku knows.");
                        break;
                }
            }
            if (model == CpcModel.Cpc464 && media.Disks.Count > 0)
            {
                // 464 owners played disks through the DDI-1: plug one in.
                model = CpcModel.Cpc464Ddi1;
                Console.WriteLine("Model: the 464 has no disk drive, so it gets the DDI-1 disk interface for the disk.");
            }

            var gameDisks = media.Disks.Take(saveDisk ?? media.Disks.Count).ToList();
            if (gameDisks.Count > 1)
                Console.WriteLine($"Disks: {string.Join(", ", gameDisks.Select((d, i) => $"{i + 1} {d.Name}"))}.");
            if (media.Tapes.Count > 1)
                Console.WriteLine($"Tapes: {string.Join(", ", media.Tapes.Select((t, i) => $"{i + 1} {t.Name}"))}.");
            foreach (var warning in media.Tapes.SelectMany(t => t.Tape.Warnings)) Console.Error.WriteLine(warning);
            // Chosen again if the software has to start again on the 6128:
            // a tape needs |TAPE there.
            var startMedia = media;
            var startRun = run;
            chooseStart = m => startMedia.Disks.Count > 0
                ? AutoStart.Choose(startMedia.Disks[0].Disk, startMedia.Disks[0].Name, startRun)
                : AutoStart.ChooseForTape(m, startRun);
            var choice = chooseStart(model);
            Console.WriteLine(choice.Command is null
                ? $"Autostart: nothing ({choice.Reason})."
                : $"Autostart: {choice.Command.TrimEnd().Replace("\n", " then ")} ({choice.Reason}).");
        }

        // Files saved to tape, F5's saved state and the one saved on quitting,
        // kept with the game's other saves (or the plain CPC's, with nothing
        // loaded). One for every machine of the run.
        string gameSaves = savesFolder ?? Path.Combine(AppContext.BaseDirectory, "saves", "CPC");
        var quickSlot = new StateSlot(Path.Combine(gameSaves, "states"));
        var resumeSlot = new StateSlot(Path.Combine(gameSaves, "states"), "resume");
        var tapeSaves = new TapeSaves(Path.Combine(gameSaves, "tape"))
        {
            Warn = Console.Error.WriteLine,
        };

        // A machine of the given model with the media in, and its autostart.
        (CpcMachine, AutoStarter?) Start(CpcModel startModel)
        {
            var roms = SystemRoms.Load(Path.Combine(AppContext.BaseDirectory, "roms"), startModel, Console.Error.WriteLine);
            var machine = new CpcMachine(startModel, roms);
            machine.InstantTape = traps;
            machine.Cassette.Saves = tapeSaves;
            if (logFiles) machine.Cassette.Trace = line => Console.WriteLine($"[frame {machine.Frame}] {line}");
            if (media is not null && media.Tapes.Count > 0)
            {
                machine.UseTapes(media.Tapes.Select(t => t.Tape).ToList());
                machine.TapeChanged += tape =>
                    Console.WriteLine($"[frame {machine.Frame}] Tape {tape + 1} in: {media.Tapes[tape].Name}.");
            }
            if (media is { Disks.Count: > 0 } && traps)
            {
                var store = new FileStore(media.Disks.Select(d => d.Disk).ToList(), savesFolder, saveDisk) { Log = Console.WriteLine };
                if (profile is not null) store.Choosers.Insert(0, new ProfileDiskChooser(profile));
                var files = machine.UseFiles(store);
                files.Warn = Console.Error.WriteLine;
                if (logFiles)
                {
                    files.Trace = line => Console.WriteLine($"[frame {machine.Frame}] {line}");
                    store.Log = line => Console.WriteLine($"[frame {machine.Frame}] {line}");
                }
            }
            else if (media is { Disks.Count: > 0 }) machine.UseDisks(media.Disks.Select(d => d.Disk).ToList());

            if (diskSaves is not null) machine.FrameCompleted = () => diskSaves.Update(machine.Fdc?.CommandsExecuted ?? 0);
            var started = chooseStart?.Invoke(startModel);
            return (machine, started?.Command is { } command ? new AutoStarter(command) { Notice = started.Notice } : null);
        }

        // settings.ini: for windows only (headless runs are tests, which mustn't depend on it).
        var settings = headless ? AppSettings.None : LoadSettings();
        if (resume is null && settings.Resume is { } everyGame) (resume, resumeFrom) = (everyGame, "settings.ini");
        resume ??= ResumeMode.Off;
        if (resume != ResumeMode.Off && !headless)
            Console.WriteLine($"Resume: {(resume == ResumeMode.Ask ? "offer to carry on where the player left off" : "carry on where the player left off without asking")} ({resumeFrom}).");

        GameSession session;
        try
        {
            session = new GameSession(Start) { RealTime = !headless, Verbose = verbose, Log = Console.WriteLine }.Begin(model);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return Fail(ex.Message);
        }
        if (statePath is not null)
        {
            byte[] state;
            try
            {
                state = File.ReadAllBytes(statePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Fail($"Can't read the save state {Path.GetFileName(statePath)}: {ex.Message}");
            }
            if (!session.TryLoadState(state, out string error))
                return Fail($"Can't load the save state {Path.GetFileName(statePath)}: {error}");
        }
        else if (!headless && resume == ResumeMode.Auto) session.Resume(resumeSlot);
        else if (!headless && resume == ResumeMode.Ask) session.OfferResume(resumeSlot);
        tapeSaves.Saved += (file, path) =>
        {
            Console.WriteLine($"[frame {session.Machine.Frame}] Saved {file} to tape, as {path}.");
            session.Status($"Saved {file} to tape");
        };
        tapeSaves.SaveFailed += (file, error) =>
        {
            Console.WriteLine($"[frame {session.Machine.Frame}] {file} couldn't be saved to tape: {error}");
            session.Tell($"{file} couldn't be saved: {error}");
        };
        if (diskSaves is not null)
        {
            diskSaves.Saved += disk => session.Status($"Saved the changes to disk {disk + 1}");
            diskSaves.SaveFailed += (disk, error) => session.Tell($"The changes to disk {disk + 1} couldn't be saved: {error}");
        }

        int result = headless
            ? HeadlessMode.Run(session, frames < 0 ? 250 : frames, screenshotPath, wavPath, typeText, typeAt)
            : RunWindow(session, scale, Math.Max(frames, 0), screenshotPath, typeText, typeAt, media?.Name ?? "CPC",
                scanlines ?? false, settings.Controllers, quickSlot, resume == ResumeMode.Off ? null : resumeSlot);
        diskSaves?.Save();   // anything written in the last second
        return result;
    }

    /// <summary>The profiles folder next to CPCRaku; the user's own are in its <c>user</c> folder.</summary>
    private static string ProfilesFolder => Path.Combine(AppContext.BaseDirectory, "profiles");

    /// <summary>settings.ini next to CPCRaku, if it's there.</summary>
    private static AppSettings LoadSettings()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "settings.ini");
        var settings = AppSettings.Load(path, Console.Error.WriteLine);
        int count = settings.Controllers.Count;
        if (count > 0) Console.WriteLine($"settings.ini sets the buttons of {count} controller{(count == 1 ? "" : "s")}.");
        return settings;
    }

    private static void WarnProfile(string message) => Console.Error.WriteLine($"Profile {message}");

    /// <summary>The game profile whose [Match] files are on the disks, if any.</summary>
    private static GameProfile? FindProfile(MediaSet media)
    {
        var library = ProfileLibrary.Load(ProfilesFolder, Path.Combine(ProfilesFolder, "user"), WarnProfile);
        return library.Find(new FileStore(media.Disks.Select(d => d.Disk).ToList()).DiskFiles);
    }

    /// <summary>--files: each disk's files, as lines a profile's [Match] section can use.</summary>
    private static int ListFiles(List<string> paths)
    {
        if (paths.Count == 0) return Fail("--files needs a disk image, zip or playlist to list.");
        MediaSet media;
        try
        {
            media = MediaLoader.Load(paths);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Fail($"Can't open {Path.GetFileName(paths[0])}: {ex.Message}");
        }
        Console.WriteLine("; The files on each disk, with the checksums a profile's [Match] section uses.");
        for (int i = 0; i < media.Disks.Count; i++)
        {
            Console.WriteLine();
            Console.WriteLine($"; Disk {i + 1}: {media.Disks[i].Name}");
            var files = new FileStore([media.Disks[i].Disk]).DiskFiles.OrderBy(f => f.FullName, StringComparer.Ordinal).ToList();
            if (files.Count == 0) Console.WriteLine("; (no AMSDOS files)");
            foreach (var file in files) Console.WriteLine($"{file.FullName} = {GameProfile.Checksum(file):X8}");
        }
        return 0;
    }

    /// <summary>When --type starts, unless --type-at says otherwise: after the machine has booted.</summary>
    private const long DefaultTypeAt = 100;

    /// <summary>Queues text to type, and reports any characters the CPC keyboard can't type.</summary>
    internal static void Type(CpcMachine machine, string text)
    {
        string skipped = machine.Typing.Enqueue(text);
        if (skipped.Length > 0) Console.Error.WriteLine($"The CPC keyboard can't type these, so they were skipped: {skipped}");
    }

    /// <summary>Turns \n into a newline (RETURN) and \\ into a backslash.</summary>
    private static string Unescape(string text)
    {
        var result = new System.Text.StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is 'n' or '\\')
                result.Append(text[++i] == 'n' ? '\n' : '\\');
            else result.Append(text[i]);
        }
        return result.ToString();
    }

    private static int RunWindow(GameSession session, int scale, long frames, string? screenshotPath,
        string? typeText, long typeAt, string name, bool scanlines, ControllerSettings controllers,
        StateSlot quickSlot, StateSlot? resumeSlot)
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
            return Fail(SdlError.From(nameof(SDL_Init)).Message);
        try
        {
            return WindowMode.Run(session, scale, frames, screenshotPath, typeText, typeAt, name, scanlines, controllers,
                quickSlot, resumeSlot);
        }
        catch (Exception ex)
        {
            return Crash(ex);
        }
        finally
        {
            SDL_Quit();
        }
    }

    private static int RunSdlTest(int scale, long frames)
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
            return Fail(SdlError.From(nameof(SDL_Init)).Message);

        try
        {
            return SdlTestMode.Run(scale, frames, LoadSettings().Controllers);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>The ROM notice, then a check of each bundled ROM against the catalogue.</summary>
    private static int ShowAbout()
    {
        Console.WriteLine(RomNotice);
        string romDir = Path.Combine(AppContext.BaseDirectory, "roms");
        int problems = 0;
        foreach (var rom in RomCatalogue.All)
        {
            string path = Path.Combine(romDir, rom.FileName);
            string status;
            if (!File.Exists(path)) { status = "MISSING"; problems++; }
            else if (RomCatalogue.Identify(File.ReadAllBytes(path)) != rom) { status = "NOT RECOGNISED (damaged or replaced?)"; problems++; }
            else status = "ok";
            Console.WriteLine($"  {rom.FileName,-16} {rom.Description,-34} {status}");
        }
        return problems == 0 ? 0 : 1;
    }

    /// <summary>
    /// Prints the usage, or shows it in a message box when nothing would see the
    /// console (on Windows, double-clicked or started by a launcher).
    /// </summary>
    private static int ShowUsage()
    {
        if (WindowsConsole.HasOutput) Console.WriteLine(Usage);
        else SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_INFORMATION, "CPCRaku", Usage, null);
        return 0;
    }

    /// <summary>on/off (also yes/no, true/false, 1/0), or null for anything else.</summary>
    private static bool? ParseOnOff(string text) => text.ToLowerInvariant() switch
    {
        "on" or "yes" or "true" or "1" => true,
        "off" or "no" or "false" or "0" => false,
        _ => null,
    };

    private static CpcModel? ParseModel(string text) => text switch
    {
        "6128" => CpcModel.Cpc6128,
        "464" => CpcModel.Cpc464,
        "464ddi1" or "464+ddi1" or "464-ddi1" => CpcModel.Cpc464Ddi1,
        _ => null,
    };

    private static bool TryValue(string arg, string prefix, out string value)
    {
        bool match = arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        value = match ? arg[prefix.Length..] : "";
        return match;
    }

    /// <summary>
    /// Reports an error on the console and in a message box: when the emulator is
    /// started by a launcher, nobody sees the console. Console-only runs, and
    /// SDL's dummy or offscreen video driver (as CI uses), skip the box so nothing
    /// waits for a click.
    /// </summary>
    /// <param name="details">What to print instead of the message, if more.</param>
    private static int Fail(string message, string? details = null)
    {
        Console.Error.WriteLine(details ?? message);
        if (RunLog.Path is { } log) message += $"\n\nThe log of this run is {log}";
        string? driver = Environment.GetEnvironmentVariable("SDL_VIDEO_DRIVER");
        if (!_consoleOnly && driver is not ("dummy" or "offscreen"))
            SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, "CPCRaku", message, null);
        return 1;
    }

    /// <summary>Something went wrong that shouldn't: the details go in the log, the gist in the box.</summary>
    private static int Crash(Exception ex)
    {
        const string Stopped = "CPCRaku stopped with an error: ";
        return Fail(Stopped + ex.Message, Stopped + ex);
    }
}
