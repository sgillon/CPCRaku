using SDL;
using static SDL.SDL3;

namespace CPCRaku.Sdl;

/// <summary>
/// Tracks connected controllers as they are plugged in and removed, in
/// connection order. Most are gamepads: SDL's built-in controller database
/// gives them a standard layout (south/east/west/north face buttons, Back,
/// Start, d-pad, two sticks). A controller SDL has no mapping for, such as a
/// Speedlink Competition Pro in its PC mode, is a plain joystick: its first
/// two axes are the left stick, its first hat the d-pad, and its buttons 1
/// to 4 the south, east, west and north buttons. It has no Back or Start.
/// </summary>
internal sealed unsafe class SdlGamepads : IDisposable
{
    /// <summary>SDL_Gamepad* or SDL_Joystick*, in connection order.</summary>
    private readonly List<(nint Handle, bool IsGamepad)> _pads = [];

    // SDL_HAT_UP, _RIGHT, _DOWN and _LEFT.
    private const byte HatUp = 1, HatRight = 2, HatDown = 4, HatLeft = 8;

    public int Count => _pads.Count;

    /// <summary>Feeds an SDL event in; returns a message when a controller comes or goes.</summary>
    public string? Handle(in SDL_Event e)
    {
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
            {
                SDL_Gamepad* pad = SDL_OpenGamepad(e.gdevice.which);
                if (pad == null) return $"A gamepad could not be opened: {SDL_GetError()}";
                _pads.Add(((nint)pad, true));
                return $"Gamepad connected: {Name(_pads.Count - 1)}{Use(_pads.Count - 1)}.";
            }
            case SDL_EventType.SDL_EVENT_JOYSTICK_ADDED when !SDL_IsGamepad(e.jdevice.which):
            {
                // A gamepad also arrives as a joystick first; only one SDL
                // can't map is used as a plain joystick.
                SDL_Joystick* stick = SDL_OpenJoystick(e.jdevice.which);
                if (stick == null) return $"A joystick could not be opened: {SDL_GetError()}";
                int axes = SDL_GetNumJoystickAxes(stick), buttons = SDL_GetNumJoystickButtons(stick),
                    hats = SDL_GetNumJoystickHats(stick);
                string name = SDL_GetJoystickName(stick) ?? "(unnamed)";
                string id = $"{SDL_GetJoystickVendor(stick):x4}:{SDL_GetJoystickProduct(stick):x4}";
                string layout = $"{axes} axes, {buttons} buttons, {hats} hats";
                if ((axes < 2 && hats < 1) || buttons < 1)
                {
                    SDL_CloseJoystick(stick);
                    return $"Joystick ignored: {name} ({id}, {layout}): it can't steer and fire.";
                }
                _pads.Add(((nint)stick, false));
                return $"Joystick connected: {name} ({id}, {layout}; SDL has no gamepad mapping for it, " +
                       $"so its stick moves and its first buttons fire){Use(_pads.Count - 1)}.";
            }
            case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                return Remove(e.gdevice.which, gamepad: true);
            case SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED:
                return Remove(e.jdevice.which, gamepad: false);
            default:
                return null;
        }
    }

    private static string Use(int index) =>
        index < 2 ? $": CPC joystick {index}" : ": not used, as the CPC has only joysticks 0 and 1";

    private string? Remove(SDL_JoystickID which, bool gamepad)
    {
        for (int i = 0; i < _pads.Count; i++)
        {
            var (handle, isGamepad) = _pads[i];
            if (isGamepad != gamepad) continue;
            if ((isGamepad ? SDL_GetGamepadID((SDL_Gamepad*)handle) : SDL_GetJoystickID((SDL_Joystick*)handle)) != which)
                continue;
            string name = Name(i);
            Close(_pads[i]);
            _pads.RemoveAt(i);
            return $"{(gamepad ? "Gamepad" : "Joystick")} disconnected: {name}.";
        }
        return null;
    }

    public string Name(int index)
    {
        var (handle, isGamepad) = _pads[index];
        return (isGamepad ? SDL_GetGamepadName((SDL_Gamepad*)handle) : SDL_GetJoystickName((SDL_Joystick*)handle))
            ?? "(unnamed)";
    }

    public bool Button(int index, SDL_GamepadButton button)
    {
        var (handle, isGamepad) = _pads[index];
        if (isGamepad) return SDL_GetGamepadButton((SDL_Gamepad*)handle, button);

        var stick = (SDL_Joystick*)handle;
        return button switch
        {
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH => JoystickButton(stick, 0),
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST => JoystickButton(stick, 1),
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST => JoystickButton(stick, 2),
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH => JoystickButton(stick, 3),
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP => (Hat(stick) & HatUp) != 0,
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT => (Hat(stick) & HatRight) != 0,
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN => (Hat(stick) & HatDown) != 0,
            SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT => (Hat(stick) & HatLeft) != 0,
            _ => false,
        };
    }

    /// <summary>Axis position from -1 to 1 (triggers 0 to 1).</summary>
    public float Axis(int index, SDL_GamepadAxis axis)
    {
        var (handle, isGamepad) = _pads[index];
        if (isGamepad) return Math.Max(SDL_GetGamepadAxis((SDL_Gamepad*)handle, axis) / 32767f, -1f);

        var stick = (SDL_Joystick*)handle;
        int number = axis switch
        {
            SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX => 0,
            SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY => 1,
            _ => -1,
        };
        return number >= 0 && number < SDL_GetNumJoystickAxes(stick)
            ? Math.Max(SDL_GetJoystickAxis(stick, number) / 32767f, -1f)
            : 0f;
    }

    private static bool JoystickButton(SDL_Joystick* stick, int button) =>
        button < SDL_GetNumJoystickButtons(stick) && SDL_GetJoystickButton(stick, button);

    private static byte Hat(SDL_Joystick* stick) =>
        SDL_GetNumJoystickHats(stick) > 0 ? SDL_GetJoystickHat(stick, 0) : (byte)0;

    private static void Close((nint Handle, bool IsGamepad) pad)
    {
        if (pad.IsGamepad) SDL_CloseGamepad((SDL_Gamepad*)pad.Handle);
        else SDL_CloseJoystick((SDL_Joystick*)pad.Handle);
    }

    public void Dispose()
    {
        foreach (var pad in _pads) Close(pad);
        _pads.Clear();
    }
}
