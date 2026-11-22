using SDL;
using static SDL.SDL3;

namespace CPCRaku.Sdl;

/// <summary>
/// Tracks connected gamepads as they are plugged in and removed. SDL's built-in
/// controller database means most pads report the same standard layout
/// (south/east/west/north face buttons, Back, Start, d-pad, two sticks).
/// </summary>
internal sealed unsafe class SdlGamepads : IDisposable
{
    private readonly List<nint> _pads = []; // SDL_Gamepad*, in connection order

    public int Count => _pads.Count;

    /// <summary>Feeds an SDL event in; returns a message when a pad comes or goes.</summary>
    public string? Handle(in SDL_Event e)
    {
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
            {
                SDL_Gamepad* pad = SDL_OpenGamepad(e.gdevice.which);
                if (pad == null) return $"Gamepad could not be opened: {SDL_GetError()}";
                _pads.Add((nint)pad);
                return $"Gamepad {_pads.Count} connected: {SDL_GetGamepadName(pad)}";
            }
            case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
            {
                for (int i = 0; i < _pads.Count; i++)
                {
                    var pad = (SDL_Gamepad*)_pads[i];
                    if (SDL_GetGamepadID(pad) != e.gdevice.which) continue;
                    string name = SDL_GetGamepadName(pad) ?? "gamepad";
                    SDL_CloseGamepad(pad);
                    _pads.RemoveAt(i);
                    return $"Gamepad disconnected: {name}";
                }
                return null;
            }
            default:
                return null;
        }
    }

    public string Name(int index) => SDL_GetGamepadName((SDL_Gamepad*)_pads[index]) ?? "(unnamed)";

    public bool Button(int index, SDL_GamepadButton button) =>
        SDL_GetGamepadButton((SDL_Gamepad*)_pads[index], button);

    /// <summary>Axis position from -1 to 1 (triggers 0 to 1).</summary>
    public float Axis(int index, SDL_GamepadAxis axis) =>
        Math.Max(SDL_GetGamepadAxis((SDL_Gamepad*)_pads[index], axis) / 32767f, -1f);

    public void Dispose()
    {
        foreach (var pad in _pads) SDL_CloseGamepad((SDL_Gamepad*)pad);
        _pads.Clear();
    }
}
