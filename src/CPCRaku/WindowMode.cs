using CPCRaku.Core;
using CPCRaku.Core.Video;
using CPCRaku.Sdl;
using SDL;
using static SDL.SDL3;

namespace CPCRaku;

/// <summary>
/// Runs the machine in a window at the CPC's 50.08 frames a second. F11 or
/// Alt+Enter toggles full screen; closing the window, or Back + Start held on
/// a gamepad for a second, quits. Esc is the CPC's ESC key.
/// </summary>
internal static unsafe class WindowMode
{
    private const long FrameNs = CpcMachine.MicrosecondsPerFrame * 1000L;
    private const int QuitHoldFrames = 50;    // one second

    /// <param name="maxFrames">Stop after this many frames (0 = run until quit).</param>
    public static int Run(CpcMachine machine, int scale, long maxFrames, string? screenshotPath, string? typeText, long typeAt)
    {
        string model = machine.Model == CpcModel.Cpc464 ? "464" : "6128";
        using var video = new SdlVideo($"CPCRaku - CPC {model}", Screen.Width, Screen.Height, Screen.Width, Screen.DisplayHeight, scale);
        using var pads = new SdlGamepads();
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

            if (maxFrames > 0 && machine.Frame >= maxFrames) quit = true;

            // Pace to the CPC's frame rate; if we fall well behind, start afresh
            // rather than racing to catch up.
            nextFrame += FrameNs;
            ulong now = SDL_GetTicksNS();
            if (now < nextFrame) SDL_DelayNS(nextFrame - now);
            else if (now - nextFrame > FrameNs * 5) nextFrame = now;
        }

        if (screenshotPath is not null)
        {
            PngWriter.Write(screenshotPath, machine.Picture, scaleY: 2);
            Console.WriteLine($"Screenshot written to {screenshotPath}.");
        }
        return 0;
    }
}
