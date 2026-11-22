using CPCRaku.Core.Memory;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

internal static unsafe class Program
{
    private const string Usage = """
        CPCRaku - an Amstrad CPC 6128 and 464 emulator.

        Early development: CPCRaku can't run CPC software yet. See docs/roadmap.md.

        Usage:
          CPCRaku --sdl-test [--display=N] [--frames=N]
              Check the window, sound, keyboard and gamepads (no emulation).
          CPCRaku --about
              Show the ROM copyright notice and check the bundled ROMs.
          CPCRaku --help

        Options:
          --display=N           Window scale, 1 to 3 (default 1).
          --frames=N            Stop after N frames.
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
        bool sdlTest = false, about = false;
        int scale = 1;
        long frames = 0;
        string? mediaPath = null;

        foreach (var arg in args)
        {
            if (arg is "--help" or "-h" or "/?") return ShowUsage();
            else if (arg == "--sdl-test") sdlTest = true;
            else if (arg == "--about") about = true;
            else if (TryValue(arg, "--display=", out var d) && int.TryParse(d, out scale) && scale is >= 1 and <= 3) { }
            else if (TryValue(arg, "--frames=", out var f) && long.TryParse(f, out frames) && frames >= 0) { }
            else if (!arg.StartsWith('-') && mediaPath is null) mediaPath = arg;
            else return Fail($"Unrecognised option: {arg}\n\n{Usage}");
        }

        if (about) { _consoleOnly = true; return ShowAbout(); }
        if (sdlTest) return RunSdlTest(scale, frames);
        if (mediaPath is not null)
            return Fail($"CPCRaku can't run CPC software yet, so it can't open {Path.GetFileName(mediaPath)}.\n" +
                        "This is an early development build: see docs/roadmap.md.");
        return ShowUsage();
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
