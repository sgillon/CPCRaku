using CPCRaku.Core;
using CPCRaku.Core.Video;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

/// <summary>
/// Runs the machine in a window at the CPC's 50.08 frames a second, with
/// sound. F11 or Alt+Enter toggles full screen; closing the window, or
/// Back + Start held on a gamepad for a second, quits. Esc is the CPC's ESC
/// key.
/// </summary>
/// <remarks>
/// The sound card sets the pace: each frame's samples are queued, then the
/// loop waits until the queue is down to two frames. With no sound device it
/// paces by the clock instead.
/// </remarks>
internal static unsafe class WindowMode
{
    private const long FrameNs = CpcMachine.MicrosecondsPerFrame * 1000L;
    private const int QuitHoldFrames = 50;    // one second
    private const int SamplesPerFrame = SdlAudio.SampleRate * CpcMachine.MicrosecondsPerFrame / 1_000_000;
    private const int QueueTarget = SamplesPerFrame * 2;

    /// <param name="maxFrames">Stop after this many frames (0 = run until quit).</param>
    public static int Run(CpcMachine machine, int scale, long maxFrames, string? screenshotPath, string? typeText, long typeAt)
    {
        string model = machine.Model == CpcModel.Cpc464 ? "464" : "6128";
        using var video = new SdlVideo($"CPCRaku - CPC {model}", Screen.Width, Screen.Height, Screen.Width, Screen.DisplayHeight, scale);
        using var pads = new SdlGamepads();
        using var audio = OpenAudio();
        var samples = new float[SamplesPerFrame * 4 * SdlAudio.Channels];
        var keyboard = new SdlKeyboard();
        SDL_StartTextInput(video.Window);

        bool quit = false;
        int quitHeld = 0;
        ulong nextFrame = SDL_GetTicksNS();
        while (!quit)
        {
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                pads.Handle(e);
                switch (e.Type)
                {
                    case SDL_EventType.SDL_EVENT_QUIT:
                        quit = true;
                        continue;
                    case SDL_EventType.SDL_EVENT_KEY_DOWN when !e.key.repeat &&
                        (e.key.scancode == SDL_Scancode.SDL_SCANCODE_F11 ||
                         (e.key.scancode == SDL_Scancode.SDL_SCANCODE_RETURN && (e.key.mod & SDL_Keymod.SDL_KMOD_ALT) != 0)):
                        video.ToggleFullscreen();
                        continue;
                }
                keyboard.Handle(e);
            }

            // Back + Start held on any pad: the launcher-friendly way out.
            bool comboDown = false;
            for (int i = 0; i < pads.Count; i++)
                comboDown |= pads.Button(i, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK) &&
                             pads.Button(i, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START);
            quitHeld = comboDown ? quitHeld + 1 : 0;
            if (quitHeld >= QuitHoldFrames) quit = true;

            if (typeText is not null && machine.Frame == typeAt) Program.Type(machine, typeText);
            keyboard.Apply(machine.Keyboard);
            machine.RunFrame();
            video.Present(machine.Picture);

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

        if (screenshotPath is not null)
        {
            PngWriter.Write(screenshotPath, machine.Picture, scaleY: 2);
            Console.WriteLine($"Screenshot written to {screenshotPath}.");
        }
        return 0;
    }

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
