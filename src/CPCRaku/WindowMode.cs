using CPCRaku.Core;
using CPCRaku.Core.Launch;
using CPCRaku.Core.State;
using CPCRaku.Core.Video;
using CPCRaku.Profiles;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

/// <summary>
/// Runs the machine in a window at the CPC's 50.08 frames a second, with
/// sound. F11 or Alt+Enter toggles full screen; closing the window, or
/// Back + Start held on a gamepad for a second, quits. Esc is the CPC's ESC
/// key. F5 saves the game's state and F6 carries on from it, F7 turns scanlines on and off, F8 dumps
/// the machine's state, F9 pauses, F10 starts the software again, and F12 saves a screenshot. Page Down puts in the next disk (or
/// tape side) and Page Up the one before, for disk changes CPCRaku misses.
/// Quitting saves the game's state, and while the offer to carry on from it
/// is showing at the next start, F6 (or Start on a pad) takes it up.
/// </summary>
/// <remarks>
/// <para>The sound card sets the pace: each frame's samples are queued, then
/// the loop waits until the queue is down to two frames. With no sound device
/// it paces by the clock instead.</para>
/// <para>While autostart is typing the command and the software is starting,
/// the screen stays black and the machine runs as fast as it can (emulated
/// time is unchanged, so the software can't tell). While the tape motor runs,
/// it also runs as fast as it can, showing the picture but not playing the
/// sound.</para>
/// <para>If the software has to start again on a 6128 (see
/// <see cref="GameSession"/>), the new machine takes over in the same
/// window, and any notice for the player is drawn over the picture.</para>
/// </remarks>
internal static unsafe class WindowMode
{
    private const long FrameNs = CpcMachine.MicrosecondsPerFrame * 1000L;
    private const int QuitHoldFrames = 50;    // one second
    private const int SamplesPerFrame = SdlAudio.SampleRate * CpcMachine.MicrosecondsPerFrame / 1_000_000;
    private const int QueueTarget = SamplesPerFrame * 2;

    /// <summary>While hidden, run frames for this long between looks at the window.</summary>
    private const ulong WarpSliceNs = 15_000_000;

    /// <param name="maxFrames">Stop after this many frames (0 = run until quit).</param>
    /// <param name="name">What's running (the image or playlist), for the names of screenshots and dumps.</param>
    /// <param name="scanlines">True to darken every second row of the picture (see <see cref="SdlVideo.Scanlines"/>).</param>
    /// <param name="controllers">Controllers' buttons from settings.ini.</param>
    /// <param name="quickSlot">Where F5 saves the game's state and F6 loads it from.</param>
    /// <param name="resumeSlot">Where quitting saves the game's state, to carry on from next time; null not to.</param>
    public static int Run(GameSession session, int scale, long maxFrames, string? screenshotPath,
        string? typeText, long typeAt, string name, bool scanlines, ControllerSettings controllers,
        StateSlot quickSlot, StateSlot? resumeSlot)
    {
        var machine = session.Machine;
        var autoStart = session.AutoStart;
        // Frames count from the save state's, if it started from one.
        if (maxFrames > 0) maxFrames += machine.Frame;
        typeAt += machine.Frame;
        using var video = new SdlVideo(Title(machine), Screen.Width, Screen.Height, Screen.Width, Screen.DisplayHeight, scale)
        {
            Scanlines = scanlines,
        };
        using var pads = new SdlGamepads(controllers);
        using var audio = OpenAudio();
        var samples = new float[SamplesPerFrame * 4 * SdlAudio.Channels];
        var keyboard = new SdlKeyboard();
        var black = new FrameBuffer(Screen.Width, Screen.Height);
        Array.Fill(black.Pixels, 0xFF000000u);
        var withNotice = new FrameBuffer(Screen.Width, Screen.Height);
        SDL_StartTextInput(video.Window);

        bool quit = false, playerQuit = false, restart = false, loadState = false, startWasDown = false;
        int quitHeld = 0;
        ulong nextFrame = SDL_GetTicksNS();
        while (!quit)
        {
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                if (pads.Handle(e) is { } padMessage) Console.WriteLine($"[frame {machine.Frame}] {padMessage}");
                switch (e.Type)
                {
                    case SDL_EventType.SDL_EVENT_QUIT:
                        quit = playerQuit = true;
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat &&
                        (e.key.scancode == SDL_Scancode.SDL_SCANCODE_F11 ||
                         (e.key.scancode == SDL_Scancode.SDL_SCANCODE_RETURN && (e.key.mod & SDL_Keymod.SDL_KMOD_ALT) != 0)):
                        video.ToggleFullscreen();
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F5:
                        session.SaveState(quickSlot);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F6:
                        loadState = true;
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F7:
                        video.Scanlines = !video.Scanlines;
                        Console.WriteLine($"[frame {machine.Frame}] Scanlines {(video.Scanlines ? "on" : "off")}.");
                        session.Status($"Scanlines {(video.Scanlines ? "on" : "off")}", always: true);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F8:
                        Dump(session, name);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F9:
                        session.Paused = !session.Paused;
                        Console.WriteLine($"[frame {machine.Frame}] {(session.Paused ? "Paused" : "Carrying on")}.");
                        nextFrame = SDL_GetTicksNS();
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F10:
                        restart = true;
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_F12:
                        Screenshot(session, name);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_PAGEDOWN:
                        session.ChangeMedia(+1);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat && e.key.scancode == SDL_Scancode.SDL_SCANCODE_PAGEUP:
                        session.ChangeMedia(-1);
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN or SDL_EventType.SDL_EVENT_KEY_UP when e.key.scancode is
                        SDL_Scancode.SDL_SCANCODE_F5 or SDL_Scancode.SDL_SCANCODE_F6 or
                        SDL_Scancode.SDL_SCANCODE_F7 or SDL_Scancode.SDL_SCANCODE_F8 or SDL_Scancode.SDL_SCANCODE_F9 or
                        SDL_Scancode.SDL_SCANCODE_F10 or SDL_Scancode.SDL_SCANCODE_F12 or
                        SDL_Scancode.SDL_SCANCODE_PAGEUP or SDL_Scancode.SDL_SCANCODE_PAGEDOWN:
                        continue;
                }
                keyboard.Handle(e);
            }

            // Back + Start held on any pad: the launcher-friendly way out.
            // Start alone takes up the offer to carry on, as F6 does.
            bool comboDown = false, startDown = false;
            for (int i = 0; i < pads.Count; i++)
            {
                bool start = pads.Pressed(i, ControllerButton.Start), back = pads.Pressed(i, ControllerButton.Back);
                comboDown |= start && back;
                startDown |= start && !back;
            }
            quitHeld = comboDown ? quitHeld + 1 : 0;
            if (quitHeld >= QuitHoldFrames) quit = playerQuit = true;
            if (startDown && !startWasDown && session.ResumeOffered) loadState = true;
            startWasDown = startDown;

            bool changed = loadState ? (session.ResumeOffered ? session.AcceptResume() : session.LoadState(quickSlot))
                : restart ? session.Restart() : session.RestartIfNeeded();
            if (changed)
            {
                machine = session.Machine;
                autoStart = session.AutoStart;
                video.SetTitle(Title(machine));
                machine.Keyboard.ReleaseAll();
                nextFrame = SDL_GetTicksNS();
            }
            restart = loadState = false;

            if (session.Paused)
            {
                // Paused: keep showing the picture (and the lights, notices
                // and status lines), but run nothing and play nothing.
                video.Present(session.Picture(autoStart?.Hidden == true ? black : machine.Picture, withNotice));
                SDL_DelayNS((ulong)FrameNs);
                nextFrame = SDL_GetTicksNS();
                continue;
            }

            if (autoStart?.Hidden == true)
            {
                // Starting: run flat out behind a black screen, ignoring the
                // player's keys and throwing the sound away.
                machine.Keyboard.ReleaseAll();
                ulong sliceEnd = SDL_GetTicksNS() + WarpSliceNs;
                do
                {
                    autoStart.BeforeFrame(machine);
                    machine.RunFrame();
                    machine.Ay.ReadSamples(samples);
                }
                while (autoStart.Hidden && SDL_GetTicksNS() < sliceEnd && !(maxFrames > 0 && machine.Frame >= maxFrames));
                video.Present(session.Picture(autoStart.Hidden ? black : machine.Picture, withNotice));
                if (!autoStart.Hidden) nextFrame = SDL_GetTicksNS();
                if (maxFrames > 0 && machine.Frame >= maxFrames) quit = true;
                continue;
            }

            if (typeText is not null && machine.Frame == typeAt) Program.Type(machine, typeText);
            keyboard.Apply(machine.Keyboard);
            SdlJoysticks.Apply(pads, machine.Keyboard);

            if (TapeLoading(machine))
            {
                // Warp: the tape is loading, so run flat out, showing the
                // picture (the loading screen) but not the sound.
                ulong sliceEnd = SDL_GetTicksNS() + WarpSliceNs;
                do
                {
                    machine.RunFrame();
                    machine.Ay.ReadSamples(samples);
                }
                while (TapeLoading(machine) && SDL_GetTicksNS() < sliceEnd && !(maxFrames > 0 && machine.Frame >= maxFrames));
                video.Present(session.Picture(machine.Picture, withNotice));
                nextFrame = SDL_GetTicksNS();
                if (maxFrames > 0 && machine.Frame >= maxFrames) quit = true;
                continue;
            }

            machine.RunFrame();
            video.Present(session.Picture(machine.Picture, withNotice));

            int count = machine.Ay.ReadSamples(samples);
            audio?.Queue(samples.AsSpan(0, count));

            if (maxFrames > 0 && machine.Frame >= maxFrames) quit = true;

            if (audio is not null)
            {
                // Wait for the sound card to work through the queue.
                ulong giveUp = SDL_GetTicksNS() + (ulong)FrameNs * 4;
                while (audio.QueuedSamples > QueueTarget && SDL_GetTicksNS() < giveUp) SDL_DelayNS(500_000);
            }
            else
            {
                // Pace to the CPC's frame rate; if we fall well behind, start
                // afresh rather than racing to catch up.
                nextFrame += FrameNs;
                ulong now = SDL_GetTicksNS();
                if (now < nextFrame) SDL_DelayNS(nextFrame - now);
                else if (now - nextFrame > FrameNs * 5) nextFrame = now;
            }
        }

        if (playerQuit && resumeSlot is not null) session.SaveOnQuit(resumeSlot);
        if (screenshotPath is not null)
        {
            PngWriter.Write(screenshotPath, machine.Picture, scaleY: 2);
            Console.WriteLine($"Screenshot written to {screenshotPath}.");
        }
        return 0;
    }

    private static string Title(CpcMachine machine) => $"CPCRaku {RunLog.Version} - CPC {machine.Model.DisplayName()}";

    /// <summary>F12: the picture as a PNG in the screenshots folder.</summary>
    private static void Screenshot(GameSession session, string name)
    {
        try
        {
            string path = Path.Combine(AppFolders.Writable("screenshots"), $"{AppFolders.SafeName(name)}-{AppFolders.Stamp()}.png");
            PngWriter.Write(path, session.Machine.Picture, scaleY: 2);
            Console.WriteLine($"[frame {session.Machine.Frame}] Screenshot saved as {path}.");
            session.Status($"Screenshot saved: {Path.GetFileName(path)}", always: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't save a screenshot: {ex.Message}");
            session.Status("Couldn't save a screenshot (see the log)", always: true);
        }
    }

    /// <summary>
    /// F8: the machine's state (see <see cref="StateDump"/>) in a folder of
    /// its own in the dumps folder, with a copy of the log so far, ready to
    /// send with a bug report.
    /// </summary>
    private static void Dump(GameSession session, string name)
    {
        try
        {
            string folder = Path.Combine(AppFolders.Writable("dumps"), $"{AppFolders.SafeName(name)}-{AppFolders.Stamp()}");
            Console.WriteLine($"[frame {session.Machine.Frame}] Machine state dumped to {folder}.");
            StateDump.Write(session.Machine, folder);
            if (RunLog.Path is { } log)
            {
                using var from = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var to = File.Create(Path.Combine(folder, "log.txt"));
                from.CopyTo(to);
            }
            session.Status($"Machine state dumped: {Path.GetFileName(folder)}", always: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't dump the machine's state: {ex.Message}");
            session.Status("Couldn't dump the machine's state (see the log)", always: true);
        }
    }

    /// <summary>True while the tape motor runs with tape left to play.</summary>
    private static bool TapeLoading(CpcMachine machine) =>
        machine.Tape.Moving && machine.Tape.Tape is not null && !machine.Tape.AtEnd;

    private static SdlAudio? OpenAudio()
    {
        try
        {
            return new SdlAudio();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"No sound: {ex.Message}");
            return null;
        }
    }
}
