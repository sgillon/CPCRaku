using CPCRaku.Core.Video;
using CPCRaku.Profiles;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

/// <summary>
/// <c>--sdl-test</c>: checks the window, sound, keyboard and gamepads on this
/// computer without any emulation. Shows the CPC's 27 colours with a moving
/// marker, plays a tone on request, reports the characters typed (the emulator
/// maps keys by character, so this shows what it will receive) and reports
/// gamepad input in the title bar: the controller's IDs, and the buttons held
/// by SDL's names and by the controller's own numbers, as settings.ini uses
/// them.
/// </summary>
internal static unsafe class SdlTestMode
{
    // The emulator's own frame: mode 2 pixels across, one row per line, shown
    // with the rows doubled.
    private const int FrameWidth = Screen.Width, FrameHeight = Screen.Height, FramesPerSecond = 50;
    private const long FrameNs = 1_000_000_000L / FramesPerSecond;
    private const int SamplesPerFrame = SdlAudio.SampleRate / FramesPerSecond;
    private const float ToneHz = 440f, ToneVolume = 0.15f;
    private static readonly TimeSpan QuitHold = TimeSpan.FromSeconds(1);

    /// <param name="maxFrames">Stop after this many frames (0 = run until quit).</param>
    /// <param name="controllers">Controllers' buttons from settings.ini.</param>
    public static int Run(int scale, long maxFrames, ControllerSettings controllers)
    {
        using var video = new SdlVideo("CPCRaku SDL test", FrameWidth, FrameHeight, Screen.Width, Screen.DisplayHeight, scale);
        using var audio = new SdlAudio();
        using var pads = new SdlGamepads(controllers);
        SDL_StartTextInput(video.Window);

        var frame = new FrameBuffer(FrameWidth, FrameHeight);
        var samples = new float[SamplesPerFrame * 4 * SdlAudio.Channels];
        double tonePhase = 0;
        bool toneOn = false, quit = false;
        long frameNumber = 0, lateFrames = 0;
        string typed = "";
        TimeSpan quitHeld = TimeSpan.Zero;

        Console.WriteLine("SDL test: type to see the characters received. F1 or gamepad A toggles the tone,");
        Console.WriteLine("F11 or Alt+Enter toggles full screen. Esc quits, or hold Back + Start on a gamepad for one second.");

        ulong nextFrame = SDL_GetTicksNS();
        while (!quit)
        {
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                if (pads.Handle(e) is { } message) Console.WriteLine(message);
                switch (e.Type)
                {
                    case SDL_EventType.SDL_EVENT_QUIT:
                        quit = true;
                        break;
                    case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                        string text = PtrToStringUTF8(e.text.text) ?? "";
                        Console.WriteLine($"Typed: {text}");
                        typed = (typed + text)[Math.Max(0, typed.Length + text.Length - 20)..];
                        break;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat:
                        if (e.key.scancode == SDL_Scancode.SDL_SCANCODE_ESCAPE) quit = true;
                        else if (e.key.scancode == SDL_Scancode.SDL_SCANCODE_F1) toneOn = !toneOn;
                        else if (e.key.scancode == SDL_Scancode.SDL_SCANCODE_F11 ||
                                 (e.key.scancode == SDL_Scancode.SDL_SCANCODE_RETURN && (e.key.mod & SDL_Keymod.SDL_KMOD_ALT) != 0))
                            video.ToggleFullscreen();
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN
                        when (SDL_GamepadButton)e.gbutton.button == SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH:
                    case SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN
                        when e.jbutton.button == 0 && !SDL_IsGamepad(e.jbutton.which):
                        toneOn = !toneOn;
                        break;
                }
            }

            // Back + Start held on any pad: the launcher-friendly way out.
            bool comboDown = false;
            for (int i = 0; i < pads.Count; i++)
                comboDown |= pads.Pressed(i, ControllerButton.Back) && pads.Pressed(i, ControllerButton.Start);
            quitHeld = comboDown ? quitHeld + TimeSpan.FromSeconds(1.0 / FramesPerSecond) : TimeSpan.Zero;
            if (quitHeld >= QuitHold) quit = true;

            TestPattern.Draw(frame, frameNumber);
            video.Present(frame);

            // Keep about three frames of sound queued.
            int wanted = Math.Clamp(SamplesPerFrame * 3 - audio.QueuedSamples, 0, samples.Length / SdlAudio.Channels);
            for (int i = 0; i < wanted; i++)
            {
                samples[i * 2] = samples[i * 2 + 1] = toneOn ? (tonePhase < 0.5 ? ToneVolume : -ToneVolume) : 0f;
                tonePhase = (tonePhase + ToneHz / SdlAudio.SampleRate) % 1.0;
            }
            audio.Queue(samples.AsSpan(0, wanted * SdlAudio.Channels));

            if (frameNumber % 10 == 0) video.SetTitle(Status(pads, toneOn, typed));

            frameNumber++;
            if (maxFrames > 0 && frameNumber >= maxFrames) quit = true;

            // Pace to 50 frames a second; if we fall well behind, start afresh
            // rather than racing to catch up.
            nextFrame += FrameNs;
            ulong now = SDL_GetTicksNS();
            if (now < nextFrame) SDL_DelayNS(nextFrame - now);
            else if (now - nextFrame > FrameNs * 5) { nextFrame = now; lateFrames++; }
        }

        SDL_StopTextInput(video.Window);
        Console.WriteLine($"SDL test finished after {frameNumber} frames ({lateFrames} timing resyncs).");
        return 0;
    }

    private static string Status(SdlGamepads pads, bool toneOn, string typed)
    {
        string tone = toneOn ? "tone ON" : "tone off";
        string keys = typed.Length > 0 ? $" | typed: {typed}" : "";
        if (pads.Count == 0) return $"CPCRaku SDL test | {tone} | no gamepad or joystick{keys}";

        var held = new List<string>();
        foreach (var button in Enum.GetValues<SDL_GamepadButton>())
            if (button is > SDL_GamepadButton.SDL_GAMEPAD_BUTTON_INVALID and < SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT &&
                pads.Button(0, button))
                held.Add(button.ToString().Replace("SDL_GAMEPAD_BUTTON_", ""));

        var numbers = new List<int>();
        for (int number = 0; number < pads.RawButtonCount(0); number++)
            if (pads.RawButton(0, number)) numbers.Add(number);
        string raw = numbers.Count > 0 ? $" | button {string.Join(' ', numbers)}" : "";

        float x = pads.Axis(0, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
        float y = pads.Axis(0, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
        return $"CPCRaku SDL test | {tone} | {pads.Name(0)} ({pads.Id(0)}) | stick {x:+0.00;-0.00} {y:+0.00;-0.00} | " +
               $"{string.Join(' ', held)}{raw}{keys}";
    }
}
