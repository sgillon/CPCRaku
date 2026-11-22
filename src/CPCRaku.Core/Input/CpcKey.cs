namespace CPCRaku.Core.Input;

/// <summary>
/// The CPC's keys, numbered by their place in the 10 × 8 keyboard matrix:
/// row × 8 + bit. These are the firmware's key numbers too. F0 to F9 and
/// F-dot are the numeric keypad. Row 9 bits 0 to 6 are joystick 0; joystick 1
/// shares row 6 with keyboard keys.
/// </summary>
public enum CpcKey
{
    CursorUp = 0, CursorRight, CursorDown, F9, F6, F3, Enter, FDot,
    CursorLeft = 8, Copy, F7, F8, F5, F1, F2, F0,
    Clr = 16, LeftBracket, Return, RightBracket, F4, Shift, Backslash, Control,
    Caret = 24, Minus, At, P, Semicolon, Colon, Slash, Dot,
    D0 = 32, D9, O, I, L, K, M, Comma,
    D8 = 40, D7, U, Y, H, J, N, Space,
    D6 = 48, D5, R, T, G, F, B, V,
    D4 = 56, D3, E, W, S, D, C, X,
    D1 = 64, D2, Esc, Q, Tab, A, CapsLock, Z,
    Joy0Up = 72, Joy0Down, Joy0Left, Joy0Right, Joy0Fire2, Joy0Fire1, Joy0Fire3, Del,
}

/// <summary>Joystick 1's directions and buttons, which share row 6 with keys 6, 5, R, T, G and F.</summary>
public static class CpcJoystick1
{
    public const CpcKey Up = CpcKey.D6, Down = CpcKey.D5, Left = CpcKey.R, Right = CpcKey.T, Fire2 = CpcKey.G, Fire1 = CpcKey.F;
}
