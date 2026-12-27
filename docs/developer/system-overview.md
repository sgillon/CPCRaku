# CPC system overview

A working reference for the CPC 464 and 6128 hardware, collected in one
place so later milestones don't need to dig through the manuals and
schematics again. Figures marked **⚠ verify** are from memory or secondary
sources. Each one gets checked against the schematics, the firmware manual
or WinAPE before code depends on it, and the mark is then removed.

The detailed notes for each chip are written as the milestone that needs
them starts (see [the roadmap](../roadmap.md)):

| Note | Written for |
|---|---|
| `gate-array.md`, `crtc-6845.md`, `ppi-8255.md`, `keyboard.md` | v0.1 |
| `fdc-765.md`, `dsk-format.md`, `ay-3-8912.md` | v0.2 |
| `autostart.md`, `amsdos-directory.md` | v0.3 |
| `file-layer.md` | v0.4 |
| [tapes.md](tapes.md) | v0.5 |

## Clocks and timing

- 16 MHz master clock, divided by the gate array.
- **Z80A at 4 MHz.** The gate array gives the video priority over memory,
  so every CPU memory access is aligned to a 1 µs boundary. In practice
  every instruction takes a whole number of microseconds ("NOPs"). For
  example `NOP` is 1 µs, `LD A,(nn)` 4 µs, and `PUSH rr` 4 µs (11 T-states
  on a plain Z80). `CpcTiming` works them out from one model: every memory
  access starts on a 4 T-state boundary, every I/O access one T-state
  before one, and the instruction ends on a boundary. That's the T-states
  rounded up to a multiple of 4 for most instructions. The exceptions are
  `PUSH`, `RST`, `RET cc` taken (4 µs), `DJNZ` not taken (3), `EX (SP),HL`
  (6), `LD (nn),HL` and `LD HL,(nn)` (5), `IN r,(C)` and `OUT (C),r` (4),
  `LDI`, `LDD`, `INI`, `IND`, `OUTI`, `OUTD` (5), the `ED` 16-bit loads
  (6), `LD (IX+d),n` (6) and the indexed bit operations (6, or 7 for the
  ones that write). Tape loaders depend on these, because they time edges
  by counting round an `IN A,(C)` loop. **⚠ verify against the cpcwiki
  timing table.**
- **When a port access happens.** The devices see a port access in a
  particular microsecond of the instruction, not at its start. These were
  measured on CPCs with a gate array (the CRTC Compendium, 4.4.3):
  `OUT (C),r`, `OUT (n),A` and `IN A,(n)` in their 3rd microsecond,
  `IN r,(C)`, `INI` and `IND` in their 4th, and `OUTI` and `OUTD` in
  their 5th. `CpcMachine` runs the video and sound chips up to that
  microsecond before the access (`CpcTiming.IoMicroseconds`), then runs
  the rest after the instruction. Raster effects depend on it. Pinball
  Dreams' split screen rolled until this and the CRTC's comparison timing
  were right.
- **CRTC at 1 MHz.** One character (two bytes of screen memory) per
  microsecond.
- **AY-3-8912 at 1 MHz.** See [ay-3-8912.md](ay-3-8912.md).
- **Frame.** The firmware's CRTC settings give 64 µs lines and 312 lines,
  so 19,968 µs per frame, about 50.08 Hz.

## Memory

| Range | Read | Write |
|---|---|---|
| &0000 to &3FFF | Lower ROM (the OS) when enabled, otherwise RAM | RAM |
| &4000 to &BFFF | RAM | RAM |
| &C000 to &FFFF | The selected upper ROM when enabled, otherwise RAM | RAM |

- Writes always go to RAM, even where a ROM is paged in for reading.
- **Upper ROMs:** BASIC is ROM 0. AMSDOS is ROM 7 (6128, or a 464 with
  the DDI-1). Selecting a ROM number nothing answers gives BASIC.
- **Screen memory** is read by the video hardware straight from the base
  64K, whatever the CPU's RAM configuration. It's normally &C000 to
  &FFFF.

### 6128 RAM configurations

Written through the gate array's port with bits 7 and 6 set (the 6128's PAL
decodes it). Bits 0 to 2 select the configuration. The table shows which
16K bank of the 128K appears in each quarter of the address space. Banks 0
to 3 are the base 64K, and banks 4 to 7 the extra 64K.

| Config | &0000 | &4000 | &8000 | &C000 |
|---|---|---|---|---|
| 0 | 0 | 1 | 2 | 3 |
| 1 | 0 | 1 | 2 | 7 |
| 2 | 4 | 5 | 6 | 7 |
| 3 | 0 | 3 | 2 | 7 |
| 4 | 0 | 4 | 2 | 3 |
| 5 | 0 | 5 | 2 | 3 |
| 6 | 0 | 6 | 2 | 3 |
| 7 | 0 | 7 | 2 | 3 |

In config 3, the CPU sees bank 3 at &4000 as well as at &C000 being bank
7. The video hardware isn't affected by any configuration: it always reads
the base 64K, so the screen at &C000 is bank 3.

### Software that needs a 6128

On a 464 (with or without the DDI-1), `ModelCheck` looks for two signs
that the software wants a 6128, so the player can be told why it fails:

- **A call from RAM to a firmware entry only the 664 and 6128 have.** The
  664/6128 firmware adds 12 entries at &BD3A to &BD5B (KM SET LOCKS, KM
  FLUSH, TXT ASK STATE, the GRA additions, SCR SET POSITION, MC PRINT
  TRANSLATION and KL BANK SWITCH) and moves EDIT from &BD3A to &BD5E. On a
  464, &BD3D onwards are the maths routines, so a 6128 program's call lands
  in the wrong code. Pirates crashes this way: it pages its extra memory
  in with KL BANK SWITCH (&BD5B). Calls from BASIC's ROM are BASIC 1.0
  doing sums and don't count. &BD3A is left out, because on a 464 it's
  EDIT. This sign is reliable.
- **Choosing one of the 6128's RAM configurations**, which a 64K machine
  ignores. This is only a hint. Gauntlet's disk does it and then says
  "128K only", but Switchblade does it too and may only be checking for
  the extra memory.

A firmware call replaces a hint. `GameSession` (in `Launch`) acts on them:

- **Sure:** the software starts again on a 6128, in the same window, with
  a notice saying why. Whoever chose the 464 chose a machine the game
  can't run on, so CPCRaku does what it needs to run it.
- **Hint:** the 464 carries on, with a notice that the game may need a
  6128.

Notices are drawn over the bottom of the picture in the CPC's own font
(`Notice`, from the firmware ROM at &3800) for 10 seconds, and printed on
the console. The same session (`GameSession`) draws the disk and tape
lights in the top right corner, and with `--verbose` status lines in the
top left (`Overlay`). Its times are the player's in a window, as the CPC's
time races while a tape loads, and the CPC's in headless runs and tests.

## I/O ports

The CPC decodes I/O ports partially, by individual address lines (active
low), so each device answers a wide range of addresses. Software uses the
conventional addresses below. Writing to an address that selects several
devices at once writes to all of them.

| Device | Selected by | Conventional ports |
|---|---|---|
| Gate array | A15 = 0, A14 = 1 | &7Fxx (write) |
| 6128 RAM configuration | as the gate array, data bits 7 and 6 = 11 | &7Fxx (write) |
| CRTC | A14 = 0; A9 and A8 select the function | &BCxx select register, &BDxx write register, &BExx status (type-dependent), &BFxx read register |
| Upper ROM select | A13 = 0 | &DFxx (write the ROM number) |
| Printer port | A12 = 0 | &EFxx |
| PPI 8255 | A11 = 0; A9 and A8 select the port | &F4xx port A, &F5xx port B, &F6xx port C, &F7xx control |
| Floppy disk controller (6128, DDI-1) | A10 = 0, A7 = 0; A8 and A0 select | &FA7E motor (write bit 0), &FB7E main status (read), &FB7F data |

### Gate array (&7Fxx)

Bits 7 and 6 of the value written select the function:

| Bits 7, 6 | Function | Remaining bits |
|---|---|---|
| 00 | Select pen | Bit 4 = 1 selects the border. Otherwise bits 0 to 3 are the pen (0 to 15). |
| 01 | Set the selected pen's colour | Bits 0 to 4: hardware colour number (0 to 31, mapped onto the 27 colours) |
| 10 | Screen mode and ROM enable | Bits 0 and 1: mode. Bit 2 = 1 disables the lower ROM. Bit 3 = 1 disables the upper ROM. Bit 4 = 1 resets the interrupt counter. |
| 11 | RAM configuration (6128 only) | Bits 0 to 2: config, as in the table above |

The mode change takes effect at the next horizontal sync.

### PPI 8255

| Port | Direction | Bits |
|---|---|---|
| A | Both | Data to and from the AY-3-8912 |
| B | Input | 0 VSYNC; 1 to 3 manufacturer name, set by links (7 = Amstrad); 4 refresh rate link (1 = 50 Hz); 5 expansion port /EXP; 6 printer busy; 7 cassette data in |
| C | Output | 0 to 3 keyboard row; 4 cassette motor; 5 cassette data out; 6 and 7 AY-3-8912 BC1 and BDIR |

AY bus control (BDIR, BC1): 00 inactive, 01 read from the AY, 10 write to
the AY, 11 select an AY register.

### Keyboard

A matrix of 10 rows × 8 columns. The row is selected by PPI port C bits 0
to 3, and the columns are read through the AY-3-8912's I/O port (register
14). A pressed key reads as 0. Joystick 0 is row 9. Joystick 1 shares row 6
with keyboard keys, so a second joystick also "presses" those keys. Joystick
0's bit order is confirmed by the firmware's key table. See
[keyboard.md](keyboard.md).

## Video

- The CRTC generates 14-bit memory addresses (MA) and a 3-bit row address
  (RA). The gate array combines them into the screen address:

  | Screen address bits | From |
  |---|---|
  | 15, 14 | MA13, MA12 (the 16K bank, normally &C000) |
  | 13 to 11 | RA2 to RA0 (the line within the character row) |
  | 10 to 1 | MA9 to MA0 |
  | 0 | Which of the character's two bytes |

  This is why each pixel line of a character row is &800 bytes after the
  one above.
- **Modes:** mode 0 is 160 × 200 in 16 colours, mode 1 is 320 × 200 in 4
  colours, and mode 2 is 640 × 200 in 2 colours. Mode 3 (undocumented)
  is 160 × 200 in 4 colours.
- **Firmware CRTC settings**, checked against both OS ROMs (see
  [crtc-6845.md](crtc-6845.md)):

  | Register | Value | Meaning |
  |---|---|---|
  | R0 | 63 | 64 characters per line (64 µs) |
  | R1 | 40 | 40 characters displayed |
  | R2 | 46 | Horizontal sync position |
  | R3 | &8E | Sync widths: HSYNC 14 µs, VSYNC 8 lines |
  | R4 | 38 | 39 character rows per frame |
  | R6 | 25 | 25 rows displayed |
  | R7 | 30 | Vertical sync position |
  | R9 | 7 | 8 lines per character row |
  | R12, R13 | &30, &00 | Screen at &C000 |

- **Palette:** 16 pens plus the border, each set to one of 27 colours. The
  firmware numbers colours 0 to 26 as 9 × green + 3 × red + blue, with
  each level 0 to 2 (see `CpcPalette`). The gate array uses its own
  hardware numbers, written up in [gate-array.md](gate-array.md).

## Interrupts

- The gate array raises an interrupt every 52 horizontal syncs: 300 times
  a second, 6 per frame. The firmware runs the Z80 in interrupt mode 1
  (RST &38).
- The interrupt stays raised until the CPU accepts it. Accepting it clears
  bit 5 of the gate array's line counter, so the next interrupt can't come
  less than 32 lines later.
- The counter is also brought into step with the vertical sync, 2 lines
  after VSYNC starts, so the interrupts keep a fixed position in the frame.
  As modelled, this gives exactly 300 interrupts a second (a test checks
  it). See [gate-array.md](gate-array.md).
- Z80Core latches interrupt requests, but the CPC's interrupt is a level.
  So the machine requests one only when the CPU will take it, and takes it
  at once with the public `HandleInterruptIfPending()`. The instruction
  after `EI` isn't interrupted.
- An interrupt that ends a `HALT` returns to the instruction after it.
  Z80Core used to skip one more byte, which broke The Lords of Midnight's
  loader and upset Rolling Thunder's palette. It's fixed in the submodule,
  and `CpuTests` checks it.
- `CpcTiming` works from the T-states Z80Core reports, so they must be
  right. Until 2026-12-27, Z80Core gave `LD r,(HL)` and `LD (HL),r` 4
  T-states instead of 7, so 1 µs instead of 2, and charged the DD/FD
  prefix twice on most IX and IY instructions (`LD r,(IX+d)` came to 6 µs,
  not 5). Barry McGuigan's Boxing (issue #2), which redraws its boxers just
  behind the beam, ran ahead of it and its boxers' heads flickered. Fixed
  in the submodule; `TimingTests` runs each kind of instruction on the
  emulated CPU and checks its time against the CRTC Compendium's table
  (chapter 26, measured on real CPCs).

## Disk

- 6128: µPD765A floppy disk controller, one built-in 3" drive (drive A).
  An optional second drive is drive B.
- 464: the same controller in the DDI-1 interface, with AMSDOS in its ROM.
- The controller is written up in [fdc-765.md](fdc-765.md), and the image
  format in [dsk-format.md](dsk-format.md).
- The motor control (&FA7E bit 0) drives all drives together.
- Disk formats seen in the samples: data format (sector IDs &C1 to &C9, 9 ×
  512-byte sectors, 40 tracks, no reserved tracks) and system or vendor
  format (IDs &41 to &49, 2 reserved tracks holding the CP/M boot). Plus
  everything copy protection does on top. See
  [feasibility-and-architecture.md](../feasibility-and-architecture.md#what-the-sample-software-shows).
- Normally the firmware's file calls never reach the controller: the file
  layer answers them from memory. See [file-layer.md](file-layer.md).

## Tape

- One input bit (PPI port B bit 7) and one output bit (PPI port C bit 5),
  with motor control on PPI port C bit 4.
- The 6128 has no built-in tape deck but has the socket. `|TAPE` switches
  the firmware's file calls from AMSDOS to the tape routines.
