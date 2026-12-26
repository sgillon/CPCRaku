using CPCRaku.Profiles;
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
/// <remarks>
/// <c>settings.ini</c> can set a controller's fire, Back and Start buttons
/// (see <see cref="ControllerSettings"/>), by the controller's own button
/// numbers, which SDL's gamepad layout doesn't change. The settings are
/// looked up as each controller connects, so a controller that comes back
/// as something else gets that one's buttons.
/// </remarks>
internal sealed unsafe class SdlGamepads(ControllerSettings settings) : IDisposable
{
    /// <summary>SDL_Gamepad* or SDL_Joystick*, in connection order, with the buttons settings.ini gives it.</summary>
    private readonly List<(nint Handle, bool IsGamepad, ButtonMap? Map)> _pads = [];

    public SdlGamepads() : this(ControllerSettings.None) { }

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
                string name = SDL_GetGamepadName(pad) ?? "(unnamed)";
                ushort vendor = SDL_GetGamepadVendor(pad), product = SDL_GetGamepadProduct(pad);
                var map = settings.Find(vendor, product, name);
                _pads.Add(((nint)pad, true, map));
                return $"Gamepad connected: {name} ({Id(vendor, product)}; {Buttons(map)}){Use(_pads.Count - 1)}.";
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
                ushort vendor = SDL_GetJoystickVendor(stick), product = SDL_GetJoystickProduct(stick);
                string id = Id(vendor, product);
                string layout = $"{axes} axes, {buttons} buttons, {hats} hats";
                if ((axes < 2 && hats < 1) || buttons < 1)
                {
                    SDL_CloseJoystick(stick);
                    return $"Joystick ignored: {name} ({id}, {layout}): it can't steer and fire.";
                }
                var map = settings.Find(vendor, product, name);
                _pads.Add(((nint)stick, false, map));
                return $"Joystick connected: {name} ({id}, {layout}; SDL has no gamepad mapping for it, " +
                       $"so its stick moves; {Buttons(map)}){Use(_pads.Count - 1)}.";
            }
            case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                return Remove(e.gdevice.which, gamepad: true);
            case SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED:
                return Remove(e.jdevice.which, gamepad: false);
            default:
                return null;
        }
    }

    private static string Id(ushort vendor, ushort product) => $"{vendor:X4}:{product:X4}";

    private static string Buttons(ButtonMap? map) =>
        map is null ? "usual buttons" : $"buttons from settings.ini [{map.Section}]";

    private static string Use(int index) =>
        index < 2 ? $": CPC joystick {index}" : ": not used, as the CPC has only joysticks 0 and 1";

    private string? Remove(SDL_JoystickID which, bool gamepad)
    {
        for (int i = 0; i < _pads.Count; i++)
        {
            var (handle, isGamepad, _) = _pads[i];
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
        var (handle, isGamepad, _) = _pads[index];
        return (isGamepad ? SDL_GetGamepadName((SDL_Gamepad*)handle) : SDL_GetJoystickName((SDL_Joystick*)handle))
            ?? "(unnamed)";
    }

    /// <summary>The controller's USB vendor and product IDs, as settings.ini names them.</summary>
    public string Id(int index)
    {
        var (handle, isGamepad, _) = _pads[index];
        return isGamepad
            ? Id(SDL_GetGamepadVendor((SDL_Gamepad*)handle), SDL_GetGamepadProduct((SDL_Gamepad*)handle))
            : Id(SDL_GetJoystickVendor((SDL_Joystick*)handle), SDL_GetJoystickProduct((SDL_Joystick*)handle));
    }

    /// <summary>
    /// Whether a CPC button (or Back or Start) is held: by the buttons
    /// settings.ini gives the controller, or else where it usually is (fire 2
    /// on A or X, fire 1 on B or Y).
    /// </summary>
    public bool Pressed(int index, ControllerButton button)
    {
        if (_pads[index].Map?.For(button) is { } numbers)
        {
            foreach (int number in numbers)
                if (RawButton(index, number)) return true;
            return false;
        }
        return button switch
        {
            ControllerButton.Fire2 => Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH) ||
                                      Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST),
            ControllerButton.Fire1 => Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST) ||
                                      Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH),
            ControllerButton.Back => Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK),
            ControllerButton.Start => Button(index, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START),
            _ => false,
        };
    }

    /// <summary>The controller's buttons by its own numbers (from 0), as settings.ini uses them.</summary>
    public int RawButtonCount(int index) => SDL_GetNumJoystickButtons(Joystick(index));

    /// <summary>Whether the controller's own button <paramref name="number"/> is held, whatever SDL's gamepad layout calls it.</summary>
    public bool RawButton(int index, int number) => JoystickButton(Joystick(index), number);

    private SDL_Joystick* Joystick(int index)
    {
        var (handle, isGamepad, _) = _pads[index];
        return isGamepad ? SDL_GetGamepadJoystick((SDL_Gamepad*)handle) : (SDL_Joystick*)handle;
    }

    public bool Button(int index, SDL_GamepadButton button)
    {
        var (handle, isGamepad, _) = _pads[index];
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
        var (handle, isGamepad, _) = _pads[index];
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
        stick != null && button < SDL_GetNumJoystickButtons(stick) && SDL_GetJoystickButton(stick, button);

    private static byte Hat(SDL_Joystick* stick) =>
        SDL_GetNumJoystickHats(stick) > 0 ? SDL_GetJoystickHat(stick, 0) : (byte)0;

    private static void Close((nint Handle, bool IsGamepad, ButtonMap? Map) pad)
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
