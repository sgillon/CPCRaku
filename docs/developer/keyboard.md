# Keyboard

Code: `src/CPCRaku.Core/Input/` (`CpcKey`, `Keyboard`, `KeyboardLayout`,
`TypingQueue`) and `src/CPCRaku/Sdl/SdlKeyboard.cs`.

## The matrix

10 rows × 8 bits, a pressed key reading 0. A key's number (the firmware's
key number) is row × 8 + bit.

| Row | Bit 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
|---|---|---|---|---|---|---|---|---|
| 0 | ↑ | → | ↓ | f9 | f6 | f3 | ENTER | f. |
| 1 | ← | COPY | f7 | f8 | f5 | f1 | f2 | f0 |
| 2 | CLR | [ { | RETURN | ] } | f4 | SHIFT | \ ` | CONTROL |
| 3 | ^ £ | - = | @ \| | P | ; + | : * | / ? | . > |
| 4 | 0 _ | 9 ) | O | I | L | K | M | , < |
| 5 | 8 ( | 7 ' | U | Y | H | J | N | SPACE |
| 6 | 6 & | 5 % | R | T | G | F | B | V |
| 7 | 4 $ | 3 # | E | W | S | D | C | X |
| 8 | 1 ! | 2 " | ESC | Q | TAB | A | CAPS LOCK | Z |
| 9 | Joy 0 up | down | left | right | fire 2 | fire 1 | fire 3 | DEL |

This is the firmware's own key translation table, at OS ROM &1EEF (6128)
and &1D69 (464), 80 bytes each for normal, shifted and control.
`KeyboardLayout` holds the normal and shifted tables, and a test checks them
against both ROMs. In row 9, the table calls fire 2 "X" and fire 1 "Z".

Joystick 1 shares row 6, with its bits in the same order as joystick 0's:
up, down, left, right, fire 2 and fire 1 on keys 6, 5, R, T, G and F.
**⚠ verify** with a two-player game and two gamepads, though it's low
priority. The CPC has one joystick port, and a second stick had to
daisy-chain through the first (which few sticks supported), so few games
use joystick 1.

## Joysticks (SdlJoysticks)

- The first controller connected is joystick 0, and the second is
  joystick 1. `SdlGamepads` takes both kinds SDL offers:
  - **Gamepads**, which SDL's controller database maps to a standard
    layout.
  - **Plain joysticks**, which SDL has no mapping for. Axes 0 and 1 are the
    left stick, hat 0 the d-pad, and buttons 0 to 3 the south, east, west
    and north buttons, so the rest of the code sees a gamepad. One that
    can't steer and fire (under two axes and no hat, or no buttons) is
    ignored. The USB Competition Pro replica is one of these in its PC mode
    (`0738:2217`, "SPEEDLINK COMPETITION PRO"). In its Android mode
    (`0079:181C`) SDL knows it as the gamepad "STK-7024X". The stick
    chooses its mode when it's plugged in, so the same stick can arrive
    either way.
  - Each controller is logged as it connects, by name, with its USB IDs and
    layout for a plain joystick.
- Directions come from the d-pad or the left stick (pushed past halfway).
  A or X is fire 2, and B or Y is fire 1. A one-button joystick's button is
  wired to fire 2 (pin 6, row 9 bit 4), so that's the fire most games read,
  and it goes on the main button. Pirates and Killed Until Dead read only
  fire 2.
- `Keyboard.SetJoystick` keeps the joysticks as a layer of their own
  (`JoystickState`, bits as in the row). So the keys and the pad can be used
  together, and pressing joystick 1 is the same as pressing its keys.

## Typing by character

`KeyboardLayout.TryGetKey` gives, for any character, the CPC key that types
it and whether SHIFT is needed. The unshifted table is searched first, then
the shifted one, and row 9 is skipped. ASCII maps directly, and £ is the
CPC's &A3. Characters the CPC can't type (`~`, `€`, tab) have no key.

## Host keys (SdlKeyboard)

- **Character keys.** When a key goes down, it's bound to the CPC key for
  its unshifted character in the host layout (SDL's keycode). Then SDL's
  text event, which follows straight after in the same batch of events,
  rebinds it to the character actually typed. The CPC key stays down while
  the host key is held, so games see held keys. Key repeats are ignored,
  because the CPC firmware repeats keys itself.
- **SHIFT** follows the most recently pressed character key still held.
  For example, on a UK keyboard Shift+' types @, so the CPC sees @ without
  SHIFT. With no character key held, SHIFT follows the host's Shift keys,
  so Shift+cursor works.
- **Mapped by position:**

  | Host key | CPC key |
  |---|---|
  | Cursor keys | Cursor keys |
  | Return | RETURN |
  | Keypad Enter | ENTER |
  | Backspace | DEL |
  | Delete | CLR |
  | Esc | ESC |
  | Tab | TAB |
  | Caps Lock | CAPS LOCK |
  | Ctrl | CONTROL |
  | Left Alt, End | COPY |
  | Keypad 0 to 9 and . | f0 to f9 and f. |

- F11 and Alt+Enter toggle full screen, and never reach the CPC. Esc
  belongs to the CPC, so quitting is by closing the window or holding
  Back + Start on a gamepad.
- Losing window focus releases everything.

## Typed input (TypingQueue)

For `--type` and, later, autostart commands:

- Each key is held for 2 frames, then released for 2.
- The firmware scans the keyboard every 1/50 s, so it sees every press and
  every release, even of the same key twice.
- This layer is separate from the player's keys (`Keyboard.SetTyped`), and
  the two are combined when the row is read.
- At 4 frames a character, typing is slow (12.5 characters a second).
  Autostart types behind a black screen at full speed, so the player
  doesn't wait (see [autostart.md](autostart.md)).
