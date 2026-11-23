using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;
using CPCRaku.Core.Memory;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

internal static unsafe class Program
{
    private const string Usage = """
        CPCRaku - an Amstrad CPC 6128 and 464 emulator.

        Early development: CPCRaku starts the software on a disk by itself and
        loads its files instantly from any of its disks, but can't use tapes
        yet. See docs/roadmap.md.

        Usage:
          CPCRaku <image.dsk|archive.zip|list.m3u>... [options]
              Load the disks (a zip can hold several, or a playlist), put the
              first in drive A, and start the software on it.
          CPCRaku [options]
              Start the CPC at the BASIC prompt.
          CPCRaku --sdl-test [--display=N] [--frames=N]
              Check the window, sound, keyboard and gamepads (no emulation).
          CPCRaku --about
              Show the ROM copyright notice and check the bundled ROMs.
          CPCRaku --help

        Options:
          --model=6128|464      The machine (default 6128).
          --run=FILE|cpm|none   What to start: a file on the disk, CP/M, or
                                nothing (just boot). Chosen automatically if
                                left out.
          --log-files           Print each file the software opens or saves,
                                and each disk change.
          --traps=off           Load files through the emulated disk drive
                                only, as a real CPC would (slower).
          --display=N           Window scale, 1 to 3 (default 1).
          --frames=N            Stop after N frames (50 a second).
          --headless            No window: run --frames frames (default 250) and stop.
          --screenshot=FILE     Save the last frame as a PNG.
          --wav=FILE            With --headless: save the sound as a WAV file.
          --type=TEXT           Type TEXT on the CPC keyboard; \n is RETURN.
          --type-at=N           The frame to start typing at (default 100).

        A playlist (.m3u) lists images one per line, relative to it. Lines
        starting #CPCRAKU: give settings, such as #CPCRAKU:run=PIRATES.BIN or
        #CPCRAKU:model=6128; the command line wins. Files the software saves
        go in the saves folder next to CPCRaku, in a folder named after the
        image or playlist. A disk the software writes sectors to is kept there
        too (in "disks") and used instead of the original next time.

        Keys are mapped by character: what a key types on the PC, it types on
        the CPC. The keypad is the CPC's F0 to F9; Alt or End is COPY; Delete is
        CLR; F11 or Alt+Enter is full screen.
        """;

    /// <summary>The blank disk that comes after the game's own, and its name in <c>saves\&lt;name&gt;\disks</c>.</summary>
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
        bool sdlTest = false, about = false, headless = false, traps = true, modelGiven = false, logFiles = false;
        int scale = 1;
        long frames = -1, typeAt = DefaultTypeAt;
        var model = CpcModel.Cpc6128;
        string? screenshotPath = null, wavPath = null, typeText = null, run = null;
        var mediaPaths = new List<string>();

        foreach (var arg in args)
        {
            if (arg is "--help" or "-h" or "/?") return ShowUsage();
            else if (arg == "--sdl-test") sdlTest = true;
            else if (arg == "--about") about = true;
            else if (TryValue(arg, "--display=", out var d) && int.TryParse(d, out scale) && scale is >= 1 and <= 3) { }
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
            else if (!arg.StartsWith('-')) mediaPaths.Add(arg);
            else return Fail($"Unrecognised option: {arg}\n\n{Usage}");
        }

        if (about) { _consoleOnly = true; return ShowAbout(); }
        if (sdlTest) return RunSdlTest(scale, Math.Max(frames, 0));
        if (headless) _consoleOnly = true;

        MediaSet? media = null;
        AutoStarter? autoStart = null;
        DiskSaves? diskSaves = null;
        string? savesFolder = null;
        if (mediaPaths.Count > 0)
        {
            try
            {
                media = MediaLoader.Load(mediaPaths);
                // A blank disk after the game's own, for games that save to a
                // disk of their own. Kept, once written to, as any disk is.
                var saveDisk = new LoadedDisk(DskImage.BlankData(SaveDiskName), SaveDiskName);
                media = media with { Disks = [.. media.Disks, saveDisk] };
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
                    default:
                        Console.Error.WriteLine($"Ignoring the playlist setting {name}={value}: not one CPCRaku knows.");
                        break;
                }
            }
            if (model == CpcModel.Cpc464)
                return Fail("The CPC 464 has no disk drive, so it can't use a disk image. Leave out --model=464.");

            var first = media.Disks[0];
            if (media.Disks.Count > 2)
                Console.WriteLine($"Disks: {string.Join(", ", media.Disks.SkipLast(1).Select((d, i) => $"{i + 1} {d.Name}"))}.");
            var choice = AutoStart.Choose(first.Disk, first.Name, run);
            Console.WriteLine(choice.Command is null
                ? $"Autostart: nothing ({choice.Reason})."
                : $"Autostart: {choice.Command.TrimEnd()} ({choice.Reason}).");
            if (choice.Command is not null) autoStart = new AutoStarter(choice.Command);
        }

        CpcMachine machine;
        try
        {
            var roms = SystemRoms.Load(Path.Combine(AppContext.BaseDirectory, "roms"), model, Console.Error.WriteLine);
            machine = new CpcMachine(model, roms);
            if (media is not null && traps)
            {
                var store = new FileStore(media.Disks.Select(d => d.Disk).ToList(), savesFolder, saveDisk: media.Disks.Count - 1)
                {
                    Log = Console.WriteLine,
                };
                var files = machine.UseFiles(store);
                files.Warn = Console.Error.WriteLine;
                if (logFiles)
                {
                    var logged = machine;
                    files.Trace = line => Console.WriteLine($"[frame {logged.Frame}] {line}");
                    store.Log = line => Console.WriteLine($"[frame {logged.Frame}] {line}");
                }
            }
            else if (media is not null) machine.InsertDisk(0, media.Disks[0].Disk);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return Fail(ex.Message);
        }

        if (diskSaves is not null) machine.FrameCompleted = () => diskSaves.Update(machine.Fdc?.CommandsExecuted ?? 0);
        int result = headless
            ? HeadlessMode.Run(machine, autoStart, frames < 0 ? 250 : frames, screenshotPath, wavPath, typeText, typeAt)
            : RunWindow(machine, autoStart, scale, Math.Max(frames, 0), screenshotPath, typeText, typeAt);
        diskSaves?.Save();   // anything written in the last second
        return result;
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

    private static int RunWindow(CpcMachine machine, AutoStarter? autoStart, int scale, long frames, string? screenshotPath,
        string? typeText, long typeAt)
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
            return Fail(SdlError.From(nameof(SDL_Init)).Message);
        try
        {
            return WindowMode.Run(machine, autoStart, scale, frames, screenshotPath, typeText, typeAt);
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

    private static int RunSdlTest(int scale, long frames)
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD))
            return Fail(SdlError.From(nameof(SDL_Init)).Message);

        try
        {
            return SdlTestMode.Run(scale, frames);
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

    private static CpcModel? ParseModel(string text) => text switch
    {
        "6128" => CpcModel.Cpc6128,
        "464" => CpcModel.Cpc464,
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
    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        string? driver = Environment.GetEnvironmentVariable("SDL_VIDEO_DRIVER");
        if (!_consoleOnly && driver is not ("dummy" or "offscreen"))
            SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, "CPCRaku", message, null);
        return 1;
    }
}
