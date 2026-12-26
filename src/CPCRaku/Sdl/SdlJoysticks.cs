using CPCRaku.Core.Input;
using CPCRaku.Profiles;
using SDL;

namespace CPCRaku.Sdl;

/// <summary>
/// The first two controllers as CPC joysticks 0 and 1: the d-pad or left stick
/// for directions, A (or X) for fire 2, B (or Y) for fire 1. On a plain
/// joystick (one SDL has no gamepad mapping for), its stick or hat moves, its
/// first button (or third) is fire 2 and its second (or fourth) fire 1.
/// <c>settings.ini</c> can put the fire buttons elsewhere for a controller
/// (see <see cref="SdlGamepads"/>).
/// </summary>
/// <remarks>
/// A is fire 2 because that's where a one-button joystick's button is wired
/// (pin 6, row 9 bit 4), so it's the fire most games read. Pirates and Killed
/// Until Dead read nothing else.
/// </remarks>
internal static class SdlJoysticks
{
    private const float StickThreshold = 0.5f;

    public static void Apply(SdlGamepads pads, Keyboard keyboard)
    {
        for (int stick = 0; stick < 2; stick++)
            keyboard.SetJoystick(stick, stick < pads.Count ? Read(pads, stick) : JoystickState.None);
    }

    private static JoystickState Read(SdlGamepads pads, int index)
    {
        float x = pads.Axis(index, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
        float y = pads.Axis(index, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
        var state = JoystickState.None;
        if (y < -StickThreshold || pads.Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP)) state |= JoystickState.Up;
        if (y > StickThreshold || pads.Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN)) state |= JoystickState.Down;
        if (x < -StickThreshold || pads.Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT)) state |= JoystickState.Left;
        if (x > StickThreshold || pads.Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT)) state |= JoystickState.Right;
        if (pads.Pressed(index, ControllerButton.Fire2)) state |= JoystickState.Fire2;
        if (pads.Pressed(index, ControllerButton.Fire1)) state |= JoystickState.Fire1;
        return state;
    }
}
