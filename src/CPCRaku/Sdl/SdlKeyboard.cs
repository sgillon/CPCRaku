using CPCRaku.Core.Input;
using SDL;
using static SDL.SDL3;

namespace CPCRaku.Sdl;

/// <summary>
/// Maps the host keyboard onto the CPC's, by character: whatever a host key
/// types is typed on the CPC, with SHIFT added or taken away as the CPC
/// needs. On a UK keyboard Shift+' is @, which is unshifted on the CPC, so the
/// CPC sees @ alone. Keys that don't type a character are mapped by position.
/// </summary>
/// <remarks>
/// <para>A key held down holds its CPC key down, so games see held keys. When a
/// key goes down, it's bound to the CPC key for its unshifted character; the
/// text SDL reports for it (which follows at once, in the same batch of events)
/// then rebinds it to the CPC key and SHIFT for the character actually typed.
/// Keys that type nothing (with Ctrl, say) keep the first binding.</para>
/// <para>The CPC's SHIFT follows the most recently pressed character key that's
/// still held, or else the host's Shift keys.</para>
/// </remarks>
internal sealed unsafe class SdlKeyboard
{
    /// <summary>Keys mapped by position: the ones with no character, and the numeric keypad.</summary>
    private static readonly Dictionary<SDL_Scancode, CpcKey> Positional = new()
    {
        [SDL_Scancode.SDL_SCANCODE_UP] = CpcKey.CursorUp,
        [SDL_Scancode.SDL_SCANCODE_DOWN] = CpcKey.CursorDown,
        [SDL_Scancode.SDL_SCANCODE_LEFT] = CpcKey.CursorLeft,
        [SDL_Scancode.SDL_SCANCODE_RIGHT] = CpcKey.CursorRight,
        [SDL_Scancode.SDL_SCANCODE_RETURN] = CpcKey.Return,
        [SDL_Scancode.SDL_SCANCODE_KP_ENTER] = CpcKey.Enter,
        [SDL_Scancode.SDL_SCANCODE_BACKSPACE] = CpcKey.Del,
        [SDL_Scancode.SDL_SCANCODE_DELETE] = CpcKey.Clr,
        [SDL_Scancode.SDL_SCANCODE_ESCAPE] = CpcKey.Esc,
        [SDL_Scancode.SDL_SCANCODE_TAB] = CpcKey.Tab,
        [SDL_Scancode.SDL_SCANCODE_CAPSLOCK] = CpcKey.CapsLock,
        [SDL_Scancode.SDL_SCANCODE_LCTRL] = CpcKey.Control,
        [SDL_Scancode.SDL_SCANCODE_RCTRL] = CpcKey.Control,
        [SDL_Scancode.SDL_SCANCODE_LALT] = CpcKey.Copy,
        [SDL_Scancode.SDL_SCANCODE_END] = CpcKey.Copy,
        [SDL_Scancode.SDL_SCANCODE_KP_0] = CpcKey.F0,
        [SDL_Scancode.SDL_SCANCODE_KP_1] = CpcKey.F1,
        [SDL_Scancode.SDL_SCANCODE_KP_2] = CpcKey.F2,
        [SDL_Scancode.SDL_SCANCODE_KP_3] = CpcKey.F3,
        [SDL_Scancode.SDL_SCANCODE_KP_4] = CpcKey.F4,
        [SDL_Scancode.SDL_SCANCODE_KP_5] = CpcKey.F5,
        [SDL_Scancode.SDL_SCANCODE_KP_6] = CpcKey.F6,
        [SDL_Scancode.SDL_SCANCODE_KP_7] = CpcKey.F7,
        [SDL_Scancode.SDL_SCANCODE_KP_8] = CpcKey.F8,
        [SDL_Scancode.SDL_SCANCODE_KP_9] = CpcKey.F9,
        [SDL_Scancode.SDL_SCANCODE_KP_PERIOD] = CpcKey.FDot,
    };

    private readonly Dictionary<SDL_Scancode, CpcKey> _positionalHeld = [];
    private readonly Dictionary<SDL_Scancode, (CpcKey? Key, bool Shift, long Order)> _characterHeld = [];
    private readonly HashSet<SDL_Scancode> _shiftHeld = [];
    private SDL_Scancode? _awaitingText;
    private long _order;

    public void Handle(in SDL_Event e)
    {
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_KEY_DOWN when e.key.repeat:
                _awaitingText = null;    // the CPC repeats keys itself
                break;
            case SDL_EventType.SDL_EVENT_KEY_DOWN:
                KeyDown(e.key.scancode, (uint)e.key.key);
                break;
            case SDL_EventType.SDL_EVENT_KEY_UP:
                _positionalHeld.Remove(e.key.scancode);
                _characterHeld.Remove(e.key.scancode);
                _shiftHeld.Remove(e.key.scancode);
                break;
            case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                Text(PtrToStringUTF8(e.text.text) ?? "");
                break;
            case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                ReleaseAll();
                break;
        }
    }

    /// <summary>Lets go of everything (when the window loses focus, key-ups go elsewhere).</summary>
    public void ReleaseAll()
    {
        _positionalHeld.Clear();
        _characterHeld.Clear();
        _shiftHeld.Clear();
        _awaitingText = null;
    }

    /// <summary>Sets the CPC keyboard to the keys held now.</summary>
    public void Apply(Keyboard keyboard)
    {
        keyboard.ReleaseAll();
        foreach (var key in _positionalHeld.Values) keyboard.Press(key);

        (CpcKey? Key, bool Shift, long Order) latest = (null, false, -1);
        foreach (var held in _characterHeld.Values)
        {
            if (held.Key is not CpcKey key) continue;
            keyboard.Press(key);
            if (held.Order > latest.Order) latest = held;
        }
        bool shift = latest.Key is not null ? latest.Shift : _shiftHeld.Count > 0;
        keyboard.Set(CpcKey.Shift, shift);
    }

    private void KeyDown(SDL_Scancode scancode, uint keycode)
    {
        _awaitingText = null;
        if (scancode is SDL_Scancode.SDL_SCANCODE_LSHIFT or SDL_Scancode.SDL_SCANCODE_RSHIFT)
        {
            _shiftHeld.Add(scancode);
            return;
        }
        if (Positional.TryGetValue(scancode, out var positional))
        {
            _positionalHeld[scancode] = positional;
            return;
        }

        // Printable keycodes are the key's unshifted character in the host layout.
        CpcKey? key = null;
        bool shift = _shiftHeld.Count > 0;
        if (keycode is >= 0x20 and < 0x10000 && KeyboardLayout.TryGetKey((char)keycode, out var k, out bool needsShift))
        {
            key = k;
            shift |= needsShift;
        }
        _characterHeld[scancode] = (key, shift, ++_order);
        _awaitingText = scancode;
    }

    private void Text(string text)
    {
        if (_awaitingText is not SDL_Scancode scancode) return;
        _awaitingText = null;
        if (text.Length == 1 && _characterHeld.ContainsKey(scancode) &&
            KeyboardLayout.TryGetKey(text[0], out var key, out bool shift))
            _characterHeld[scancode] = (key, shift, _characterHeld[scancode].Order);
    }
}
