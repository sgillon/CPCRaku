using CPCRaku.Core;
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

        Early development: CPCRaku starts the software on a disk by itself, but
        can't use tapes or several disks yet. See docs/roadmap.md.

        Usage:
          CPCRaku <image.dsk|archive.zip> [options]
              Put the disk in drive A and start the software on it.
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
          --display=N           Window scale, 1 to 3 (default 1).
          --frames=N            Stop after N frames (50 a second).
          --headless            No window: run --frames frames (default 250) and stop.
          --screenshot=FILE     Save the last frame as a PNG.
          --wav=FILE            With --headless: save the sound as a WAV file.
          --type=TEXT           Type TEXT on the CPC keyboard; \n is RETURN.
          --type-at=N           The frame to start typing at (default 100).

        Keys are mapped by character: what a key types on the PC, it types on
        the CPC. The keypad is the CPC's F0 to F9; Alt or End is COPY; Delete is
        CLR; F11 or Alt+Enter is full screen.
        """;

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
        bool sdlTest = false, about = false, headless = false;
        int scale = 1;
        long frames = -1, typeAt = DefaultTypeAt;
        var model = CpcModel.Cpc6128;
        string? mediaPath = null, screenshotPath = null, wavPath = null, typeText = null, run = null;

        foreach (var arg in args)
        {
            if (arg is "--help" or "-h" or "/?") return ShowUsage();
            else if (arg == "--sdl-test") sdlTest = true;
            else if (arg == "--about") about = true;
            else if (TryValue(arg, "--display=", out var d) && int.TryParse(d, out scale) && scale is >= 1 and <= 3) { }
            else if (TryValue(arg, "--frames=", out var f) && long.TryParse(f, out frames) && frames >= 0) { }
            else if (arg == "--headless") headless = true;
            else if (TryValue(arg, "--model=", out var m) && m is "6128" or "464")
                model = m == "464" ? CpcModel.Cpc464 : CpcModel.Cpc6128;
            else if (TryValue(arg, "--screenshot=", out var shot) && shot.Length > 0) screenshotPath = shot;
            else if (TryValue(arg, "--wav=", out var wav) && wav.Length > 0) wavPath = wav;
            else if (TryValue(arg, "--run=", out var r) && r.Length > 0) run = r;
            else if (TryValue(arg, "--type=", out var text)) typeText = Unescape(text);
            else if (TryValue(arg, "--type-at=", out var at) && long.TryParse(at, out typeAt) && typeAt >= 0) { }
            else if (!arg.StartsWith('-') && mediaPath is null) mediaPath = arg;
            else return Fail($"Unrecognised option: {arg}\n\n{Usage}");
        }

        if (about) { _consoleOnly = true; return ShowAbout(); }
        if (sdlTest) return RunSdlTest(scale, Math.Max(frames, 0));
        if (headless) _consoleOnly = true;

        LoadedDisk? disk = null;
        AutoStarter? autoStart = null;
        if (mediaPath is not null)
        {
            if (model == CpcModel.Cpc464)
                return Fail("The CPC 464 has no disk drive, so it can't use a disk image. Leave out --model=464.");
            try
            {
                disk = MediaLoader.LoadDisk(mediaPath, Console.Error.WriteLine);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Fail($"Can't open {Path.GetFileName(mediaPath)}: {ex.Message}");
            }

            var choice = AutoStart.Choose(disk.Disk, disk.Name, run);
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
            if (disk is not null) machine.InsertDisk(0, disk.Disk);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return Fail(ex.Message);
        }

        if (headless) return HeadlessMode.Run(machine, autoStart, frames < 0 ? 250 : frames, screenshotPath, wavPath, typeText, typeAt);
        return RunWindow(machine, autoStart, scale, Math.Max(frames, 0), screenshotPath, typeText, typeAt);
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
