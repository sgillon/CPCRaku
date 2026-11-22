# Gate array and screen

Code: `src/CPCRaku.Core/Video/GateArray.cs`, `Screen.cs`, `CpcPalette.cs`.

## Registers

One write-only port, &7Fxx (selected by A15 = 0, A14 = 1). Bits 7 and 6 of
the value pick the function:

| Bits 7, 6 | Function |
|---|---|
| 00 | Select pen: bit 4 set selects the border, otherwise bits 0 to 3 are the pen |
| 01 | Bits 0 to 4: the selected pen's hardware colour |
| 10 | Bits 0 and 1 mode (taking effect at the next HSYNC); bit 2 set disables the lower ROM; bit 3 set disables the upper ROM; bit 4 set resets the interrupt counter and clears a pending interrupt |
| 11 | The 6128's RAM configuration (passed to `CpcMemory`; ignored on a 464) |

At reset every pen is hardware colour 0, the mode is 0 and both ROMs are
enabled.

## Hardware colours

The gate array numbers its colours 0 to 31; five are repeats. The firmware's
table of hardware numbers for firmware colours 0 to 26 is at OS ROM &0D99
(6128) and &0D93 (464). `CpcPalette.HardwareToFirmware` is its inverse, and
a test checks it against both ROMs.

| Hardware | Firmware | Hardware | Firmware | Hardware | Firmware | Hardware | Firmware |
|---|---|---|---|---|---|---|---|
| 0 | 13 | 8 | 7 | 16 | 1 | 24 | 4 |
| 1 | 13 | 9 | 25 | 17 | 19 | 25 | 22 |
| 2 | 19 | 10 | 24 | 18 | 18 | 26 | 21 |
| 3 | 25 | 11 | 26 | 19 | 20 | 27 | 23 |
| 4 | 1 | 12 | 6 | 20 | 0 | 28 | 3 |
| 5 | 7 | 13 | 8 | 21 | 2 | 29 | 5 |
| 6 | 10 | 14 | 15 | 22 | 9 | 30 | 12 |
| 7 | 16 | 15 | 17 | 23 | 11 | 31 | 14 |

The RGB levels are WinAPE's (see [Colour levels](#colour-levels)).

## Interrupts

- The counter (R52) counts the ends of the CRTC's HSYNCs. At 52 it goes back
  to 0 and raises the interrupt.
- The interrupt stays raised until the CPU accepts it. Accepting it clears
  bit 5 of the counter, so the next interrupt is at least 32 lines later.
- Two HSYNCs after VSYNC starts, the counter is reset to 0, and an interrupt
  is raised first if it had reached 32. This keeps the six interrupts a
  frame in fixed places.
- A test checks that a booted machine takes exactly 300 interrupts in 50
  frames.

Z80Core latches interrupt requests, but the CPC's interrupt is
level-triggered. So `CpcMachine.Step` only requests one when the CPU will
take it (IFF1 set, and not straight after an `EI`), and takes it at once
through `HandleInterruptIfPending()`, acknowledging the gate array in the
same step. No Z80Core change was needed.

## Pixels

The screen address of each character comes from the CRTC (see
[crtc-6845.md](crtc-6845.md)), and the two bytes there are decoded by mode:

| Mode | Pixels a byte | Pen bits, first pixel to last |
|---|---|---|
| 0 | 2 | pixel 0: byte bits 7, 3, 5, 1 (pen bit 0 first); pixel 1: bits 6, 2, 4, 0 |
| 1 | 4 | pixel *p*: bits 7−*p* and 3−*p* |
| 2 | 8 | pixel *p*: bit 7−*p* |
| 3 | 2 | as mode 0, pens 0 to 3 only |

`Screen` precomputes, for each mode and byte, the pen at each of the byte's
eight mode 2 pixel positions, so drawing a character is 16 table lookups.

## The monitor and the visible window

`Screen` behaves like a monitor rather than drawing at fixed CRTC
positions:

- The beam moves one character (1 µs, 16 pixels) a tick.
- HSYNC sends it back to the left and down a line. VSYNC sends it to the
  top and completes a frame.
- With no syncs (a program can stop them) it free-runs: a new line after
  80 µs, and a new frame after 340 lines.
- During either sync the output is black. Otherwise it's the border colour
  outside the CRTC's display area.

The frame is **768 × 270**: 48 characters of mode 2 pixels by 270 lines,
one row per line. It's shown, and saved by `--screenshot`, with the rows
doubled (768 × 540), the same size as WinAPE's screenshots. The window
starts 14 µs after HSYNC starts and 31 lines after VSYNC starts. With the
firmware's CRTC settings that gives 4 characters of border left and right,
41 lines above and 29 below the 40 × 25 screen. That matches WinAPE's
screenshot of the 6128 boot screen line for line, and to the pixel across
(`_reference/screenshots/6128-boot-screen.png`, local only).

WinAPE smooths its picture horizontally, so its screenshots have blended
pixels at colour edges and a darker left-hand column. They can't be compared
pixel for pixel with ours unless that smoothing is turned off.

## Colour levels

The levels are WinAPE's, read from its screenshots of all 27 colours. They
are regular, with one channel slightly different:

| Level | Red, blue | Green |
|---|---|---|
| Off | `00` | `00` |
| Half | `63` | `61` |
| Full | `F7` | `F7` |

The screenshot suite draws the same two colour charts
(`colours-0-15`, `colours-11-26`: 16 full-width bands each, firmware
colours top to bottom, black border). `WinApeReferenceTests` checks them
against WinAPE's screenshots (`_reference/screenshots/palette-1.png` and
`palette-2.png`, local only) pixel for pixel, inside the bands. The BASIC
that draws them:

```
MODE 0:BORDER 0:FOR p=0 TO 15:INK p,p:NEXT:FOR p=0 TO 15:PAPER p:PRINT SPACE$(20);:NEXT
MODE 0:BORDER 0:FOR p=0 TO 15:INK p,p+11:NEXT:FOR p=0 TO 15:PAPER p:PRINT SPACE$(20);:NEXT
```
