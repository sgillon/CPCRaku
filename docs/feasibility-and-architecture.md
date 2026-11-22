# CPCRaku: feasibility and initial architecture

Drafted 2026-11-22, from the project brief in `claude.md` and the answers
to the first round of questions. This document covers whether the project
is feasible, how the emulator would be structured, and the route to a
proof of concept. Like APVSRaku's roadmap, it is the shape, not the
contract. Details marked **⚠ verify** are from memory or documentation and
get checked against the firmware manual, the ROMs, or a reference
emulator before code depends on them.

## Summary

CPCRaku is an emulator for the Amstrad CPC 6128 (default) and CPC 464.
Like MZRaku and APVSRaku, the aim is to be the easiest CPC emulator to
launch games from, especially from a front end such as LaunchBox, rather
than the most accurate one.

**Verdict: feasible.** The hardware is well documented and much simpler
than a modern system, the Z80 core already exists and is proven, and the
SDL3 front end follows a pattern that already works in APVSRaku. The new
and interesting part is the loading system. It has two layers:

1. **A file layer.** The emulator intercepts the firmware's file calls
   and serves files from a store in host memory that holds every file
   from every disk and tape given to it. This gives instant,
   swap-free loading for any software that loads through the firmware.
   It covers most disk releases and many tapes.
2. **A hardware layer.** For software that drives the disk controller or
   tape signal directly (custom tape loaders, copy protection), the
   emulator has a real disk controller and tape signal playback. It plays
   tapes faster than real time and changes disks and tape sides by itself
   where it can tell what the game wants.

The file layer delivers the brief exactly. The hardware layer makes the
experience as seamless as possible for the rest. It can't be perfect for
every title: when a game says "insert disk 2 and press a key" and both
disks look the same to the controller, the emulator may not be able to
tell which disk is wanted. For those cases there is a hotkey, and later
a small database of per-game shims.

## Decisions so far

| Decision | Choice |
|---|---|
| Machines | CPC 6128 by default. CPC 464 as an option, with the DDI-1 disk interface added automatically when a disk is loaded. The 664, the Plus range and the GX4000 are out of scope for now. |
| Tech stack | C# on .NET 10. One SDL3 window through the `ppy.SDL3-CS` binding, `settings.ini`, command-line flags and hotkeys. No menus. Same structure as APVSRaku. |
| CPU | Z80Core (`sgillon/Z80Core`), included as a git submodule, as MZRaku does. |
| Platforms | Windows and Linux. macOS will probably work as a side effect of SDL3 and .NET, but isn't a target. |
| Media formats | `.dsk` (standard and extended), `.cdt`, `.zip` holding any of these, and `.m3u` playlists. |
| Multiple disks or tapes | An `.m3u` playlist, given on the command line in place of an image. |
| Protected and custom-loader software | In scope (option C): full disk controller and tape signal emulation, with automatic disk and tape changes. Per-game shims are expected eventually but are kept out of the first design. |
| Starting games | Without user input when there is an obvious program to run, or when one is named on the command line. Otherwise the emulator waits at the BASIC prompt. |
| Saving | Everything a game writes goes to a `saves\` folder. Original images are never modified. |
| Keyboard | Mapped by character: a PC `+` types a CPC `+`. |
| Game controllers | Mapped to the CPC joysticks. |
| Accuracy | "Works well enough" for the classic era of commercial games. Demo-level video accuracy is a low priority for later. |
| ROMs | Bundled, with Amstrad's redistribution wording. The ROM files are never changed on disk. Any interception happens at run time. |
| Repository | Git, private on GitHub at first. Files and folders whose names start with `_` stay out of git, as in APVSRaku. |

## The CPC in brief

What has to be emulated, and how accurately.

| Part | What it does | Accuracy target |
|---|---|---|
| **Z80A at 4 MHz** | The CPU. | Z80Core as it stands, plus CPC timing (below). |
| **Gate array** (40007/40010) | Video modes 0, 1 and 2, the 27-colour palette (16 pens plus border), lower and upper ROM enable, the 300 Hz interrupt (every 52 lines), and screen mode changes that take effect at the next line. | Per character (1 µs), so mid-line palette changes (rasters) work. |
| **6845 CRTC** | Screen timing and addressing: registers R0 to R17, HSYNC and VSYNC. | One CRTC type to begin with. Mid-frame register changes (split screens, scrolling tricks) are supported because the screen is drawn per character. Differences between CRTC types matter mostly for demos, so they come later. |
| **8255 PPI** | Port A: data bus to the sound chip. Port B (inputs): VSYNC, manufacturer name, 50 Hz link, tape input. Port C (outputs): keyboard row, tape motor, tape output, sound chip control. | Complete. It's small. |
| **AY-3-8912 sound chip** at 1 MHz | 3 tone channels, noise and envelope. Its I/O port reads the keyboard columns. | Complete, resampled to 48 kHz. |
| **Keyboard matrix** | 10 rows × 8 columns. Joystick 0 is row 9. Joystick 1 shares row 6 with keys. | Complete. |
| **Memory** | 64K (464) or 128K (6128). The 6128 RAM configurations &C0 to &C7, the OS ROM at &0000, and the upper ROM at &C000 (BASIC = ROM 0, AMSDOS = ROM 7). Writes always go to RAM. | Complete. |
| **µPD765A disk controller** | Ports &FB7E and &FB7F, motor at &FA7E. Polled transfers with no DMA. Up to two drives. | All commands, with the result codes copy protections depend on: missing sectors, CRC errors, deleted data, odd sector sizes, and weak sectors (multiple copies in extended DSK). |
| **Tape** | One input bit (PPI port B bit 7) and motor control (PPI port C bit 4). | Pulse-accurate playback of every common CDT block type. |

**CPU timing.** The gate array shares memory between the CPU and the
video, so every instruction is stretched to a whole number of
microseconds. For example, `PUSH` is 11 T-states on a plain Z80 but takes
4 µs (16 T-states) on the CPC. Timing tables for this are well
documented **⚠ verify against cpcwiki's CPC instruction timing table**.
Z80Core reports the plain Z80 T-states for each instruction, so CPCRaku
needs the CPC figures on top. There are two options:

- **Host only (preferred).** Look at the opcode at PC before each step,
  then use the plain T-states that Z80Core returns to tell a taken branch
  from an untaken one. This needs no change to Z80Core.
- **Additive Z80Core hook.** Let a host supply its own timing table.
  This is cleaner, but it changes a shared library, so it would happen
  only if the host-only approach turns out to be messy.

**Interrupt acknowledge.** The gate array clears part of its interrupt
counter when the CPU accepts an interrupt. Z80Core's
`HandleInterruptIfPending()` is public, so the host can call it before
each `Step()` and see that an interrupt was accepted when it returns
more than zero. No core change is needed.

## What the sample software shows

From parsing the images in `_example-software`:

| Image | Contents | Layer that handles it |
|---|---|---|
| Ghostbusters `.dsk` | Standard data-format disk: `GHOST.BAS`, `.BIN` and `.SCR`. | File layer. |
| Footballer of the Year `.dsk` | Standard data format: `FOTY.BIN` and `.BI1` to `.BI3`. | File layer, very likely. |
| Gauntlet `.dsk` | Standard data format: `GAUNTLET.BAS`, `.CSM`, `GAUNT2` to `GAUNT14.BIN` and `GAUNT128.OK`. | File layer, very likely. This is the multiload case. |
| Gauntlet [cpm version] `.dsk` | System format (sector IDs &41 to &49 on track 0). Tracks 1 to 39 use sector IDs &11 to &18 with one ID repeated on every track, and the directory is empty. | Hardware layer: booted with `|CPM`. The format looks like copy protection. |
| Football Manager `.cdt` | Firmware-format blocks at standard speed: sync byte &2C (header) or &16 (data), and 258-byte segments. | File layer. These loads can be instant. |
| Gauntlet tape, side A | A firmware header and data block (the loader), then large blocks with sync bytes &82, &83, ... at a different speed. Their sizes don't fit the firmware's segment layout. | File layer for the loader, then the hardware layer for the custom loader. |
| Gauntlet tape, side B | 31 headerless blocks with sync bytes &80 and &C0, in the same custom format. | Hardware layer. These are the multiload levels. |

These seven images become the first test set. They stay out of git (in
`_example-software`), so tests that need them are skipped when the folder
is missing.

## The loading system

### Media and the file store

When the emulator starts, it reads every image it was given (directly,
from a `.zip`, or from an `.m3u` playlist) into memory:

- **Disk images** are parsed into tracks and sectors, keeping
  everything extended DSK can describe. The AMSDOS directory is read
  for data-format and system-format disks, including user numbers and
  hidden files, and each file's 128-byte AMSDOS header (type, load
  address, run address, length) is decoded where it has one.
- **Tape images** are parsed into blocks. Each block is also converted
  to a stream of pulses for the hardware layer. Blocks that decode as
  firmware format are reassembled into named files, using the header
  blocks, so the file layer can serve them.

The **virtual file store** is the union of all these files, each
tagged with where it came from (image, side, position on tape). Files
written by the game sit on top of it (see [Saving](#saving)).

### Firmware traps

All well-behaved CPC software reads and writes files through the
firmware's cassette jumpblock in RAM. AMSDOS redirects these same entries
to itself when `|DISC` is active, which is the default on the 6128:

| Entry | Address | Use |
|---|---|---|
| CAS IN OPEN / CLOSE / ABANDON | &BC77, &BC7A, &BC7D | Open a file for reading. |
| CAS IN CHAR / DIRECT | &BC80, &BC83 | Read a byte, or load a whole file at its address. |
| CAS TEST EOF / RETURN | &BC89, &BC86 | |
| CAS OUT OPEN / CLOSE / ABANDON / CHAR / DIRECT | &BC8C to &BC98 | Writing files. |
| CAS CATALOG | &BC9B | `CAT`. |
| CAS READ / CAS CHECK | &BCA1, &BCA4 | Raw firmware-format tape blocks, used by many "headerless" tape loaders. |

CPCRaku traps these with Z80Core's `PreStep` hook, the same mechanism
MZRaku uses for the MZ-700's tape routines. When PC reaches an entry, the
hook does the work in C# against the file store, sets the registers and
flags the firmware would have returned, and simulates the `RET`. The
ROM bytes are never changed, so ROM checksums and software that copies
ROM code still see the real contents. This counts as a run-time patch
under the brief.

Safeguards:
- A trap fires only if the jumpblock entry still holds what the firmware
  or AMSDOS put there. A game that has overwritten that RAM isn't
  intercepted.
- The trap addresses for each ROM are kept in a table chosen by the
  ROM's hash, so OS 1.0 (464), OS 3.0 (6128) and AMSDOS 0.5 each get
  the right entries.
- AMSDOS's name rules apply: no extension means try a blank extension,
  then `.BAS`, then `.BIN`. Drive letters and user numbers are honoured.

What this gives:
- **Disk:** `RUN"GAUNT5` finds `GAUNT5.BIN` whichever disk it's on, with
  no swap and no seek time.
- **Tape:** `RUN"` (next file) and named loads come from the tape
  instantly. The tape position moves past the blocks served, so if a
  custom loader takes over afterwards, the pulse playback carries on
  from the right place. If a named file isn't further along the current
  tape, the other tapes and sides in the playlist are searched.
- A trap only answers if it can. For example, CAS READ with a block that
  isn't in firmware format falls through to the real ROM routine, which
  then reads the pulses from the hardware layer.

### The hardware layer

The disk controller and tape signal are emulated properly underneath
the traps, using the same images:

- **Disk.** Two drives with the µPD765A. Software that uses AMSDOS's
  sector-level BIOS (the `&84 READ SECTOR` command), or programs the
  controller directly, works as on real hardware.
- **Tape.** The pulse stream feeds PPI bit 7 in step with the CPU clock.
  The tape plays while the motor is on and pauses when it's off. When a
  side ends with the motor still on, playback moves to the next side or
  tape in the playlist.
- **Warp.** While loading (tape motor on or disk motor running), the
  emulator can run as fast as the host allows. Emulated timing doesn't
  change, so loaders and protections see normal timing. It's on by
  default and can be turned off in `settings.ini`.

### Changing disks and tapes automatically

| Situation | What CPCRaku does |
|---|---|
| A file is opened through the firmware | The file store serves it from whichever disk holds it. No swap is needed. |
| The controller asks for a sector ID that isn't on the inserted disk but is on exactly one other disk in the set, at that track | Swap to that disk and answer the request. This works well where disks have different formats or protection. |
| A tape side ends while the motor is on | Move to the next side or tape. |
| The motor starts again after the last side has ended | Rewind to the start of the side the multiload data is on (a heuristic for games like Gauntlet that read levels in order). |
| Anything ambiguous, such as two data-format disks read by sector | No automatic action. Hotkeys: next disk, previous disk, next tape side, rewind. Per-game shims come later. |

The playlist order sets the starting state: the first disk in drive A and
the first tape in the deck. Drive B is empty unless a setting or playlist
directive says otherwise.

### Starting the game

**Choosing what to run (disk):** the first rule that matches wins.

1. `--run=<file>` on the command line (or a playlist directive),
   `--run=cpm`, or `--run=none` to just boot.
2. A system-format disk with no runnable files: `|CPM`.
3. `DISC` (blank extension), `DISC.BAS` or `DISC.BIN`, the CPC
   convention.
4. Exactly one `.BAS` file (`GHOST.BAS`, `GAUNTLET.BAS`).
5. No `.BAS` file and exactly one `.BIN` file with a run address
   (`FOTY.BIN`).
6. A file whose name matches the image name (the first 8 characters,
   ignoring punctuation and words like "disk 1").
7. Exactly one file with a blank extension.
8. Otherwise boot to the `Ready` prompt and wait.

**Tape:** `RUN"` on the 464. On the 6128, `|TAPE` and then `RUN"`.

**How it's typed.** After reset, the emulator runs at full speed until
the firmware is waiting for a key at the `Ready` prompt. It detects this
by PC reaching the key-wait routine, with an address per ROM. It then
types the command through the keyboard matrix, still at full speed. The
window shows a blank screen during this phase, so the player sees the
game start rather than the typing. This is the same approach as MZRaku's
auto-typing and keystroke scripts.

### Saving

Writes go to `saves\<game>\`, where `<game>` is the name of the file
given on the command line (image, zip or playlist):
- **Files** written through the firmware traps (high scores, saved
  positions) are stored as AMSDOS files with headers. They overlay the
  file store, so the game finds them next time.
- **Sector writes** through the disk controller trigger a copy-on-write:
  a modified copy of the image is saved in the folder and used in place
  of the original from then on.
- **Tape saves** go through the traps as files.

## Command line and playlists

```
CPCRaku <image.dsk|image.cdt|archive.zip|list.m3u> [options]

  --model=6128|464      machine (default 6128)
  --run=<file>|cpm|none what to start; default is automatic
  --speed=N             1× to 4×, as in MZRaku
  --fullscreen
  --settings=<ini>      alternative settings file
  --keys=<file>         keystroke script, as in MZRaku
```

An `.m3u` file lists images one per line, with paths relative to the
playlist. Lines starting `#` are comments. A few optional directives
would avoid needing launcher-specific command lines **(proposal)**:

```
#CPCRAKU:run=GAUNTLET.BAS
#CPCRAKU:model=464
Gauntlet (1986)(US Gold) - Disk 1.dsk
Gauntlet (1986)(US Gold) - Disk 2.dsk
```

A `.zip` with several images inside is treated as a playlist in name
order, or follows an `.m3u` inside the zip if there is one.

## Keyboard and controllers

- **Typing by character.** SDL's text input decides which character
  was typed. The CPC key combination that produces it is pressed in the
  matrix, adding or masking SHIFT as needed. This is how MZRaku maps
  keys.
- **Keys with no character** map directly: the cursor keys, Return,
  Enter (keypad), Space, Shift, Ctrl, Esc, Tab, Caps Lock, DEL
  (Backspace), CLR (Delete) and COPY (a setting, End by default). The
  keypad digits map to f0 to f9. All of these can be changed in
  `settings.ini`.
- **Games read keys by position.** Letters, digits, Space, Shift and the
  cursor keys are the same either way, so most game controls work as
  expected. Games that use symbol keys as controls may need a per-game
  key profile later.
- **Controllers.** The first gamepad is CPC joystick 0 and the second is
  joystick 1. The stick or d-pad gives the directions, A is fire 1 and
  B is fire 2. Holding Back + Start quits, as in APVSRaku.

## Architecture

### Solution layout

```
CPCRaku.slnx
Directory.Build.props
external/Z80Core/            git submodule → sgillon/Z80Core
src/CPCRaku.Core/            the machine; pure .NET, no SDL
  Machine/                   CpcMachine, frame loop, timing, model setup
  Memory/                    RAM banking, ROM paging, ROM set and hashes
  Video/                     GateArray, Crtc6845, FrameBuffer, palette
  Io/                        Ppi8255, port decoding
  Audio/                     Ay38912, resampler
  Input/                     KeyboardMatrix, Joysticks, CharacterMapper, AutoType
  Storage/                   Fdc765, FloppyDrive, TapeDeck (pulse playback)
  Media/                     DskImage, CdtImage, ZipSource, Playlist, MediaSet
  Files/                     AmsdosDirectory, AmsdosHeader, TapeFiles, FileStore
  Traps/                     TrapTable (per ROM), CassetteTraps, SaveStore
  Launch/                    AutoStart (choosing and typing the command)
  Swap/                      MediaChanger (automatic swap rules, hotkeys)
src/CPCRaku/                 SDL front end: window, audio, input, settings.ini,
                             command line, headless mode, --sdl-test
tests/CPCRaku.Tests/         unit tests and the regression suite
roms/                        bundled ROMs and the permission notice
docs/                        this document, roadmap, developer notes
```

`CPCRaku.Core` has no platform dependency, so the machine can be tested
without a window, as `APVSRaku.Core` is. ROMs move from `_system-roms`
(which git ignores) into `roms/` so they ship with the program.

### The main loop

The CPU drives everything. For each instruction:

1. If an interrupt was accepted, tell the gate array (it resets part of
   its counter).
2. `PreStep` checks a 64K table of trap addresses. If PC is on one and
   the right ROM is paged in, the trap runs.
3. `Step()` runs the instruction. The plain T-states are converted to CPC
   microseconds.
4. The other devices are advanced by that many microseconds:
   - the CRTC and gate array draw one character (16 mode-2 pixels) per
     microsecond
   - the sound chip runs at 1 MHz
   - the tape advances its pulse position
   - the disk controller advances its timers
5. When the CRTC raises VSYNC, the frame is complete and is handed to the
   front end. A frame is about 19,968 µs (312 lines of 64 µs, about
   50.08 Hz).

The front end paces frames against the audio clock, as in APVSRaku.
During autostart and loading it skips pacing (warp). At around 300,000
instructions per emulated second, the per-instruction device stepping is
cheap enough even at 20× warp.

### Video output

The framebuffer is drawn at mode-2 horizontal resolution (768 pixels for
the visible area) so every mode is exact. Lines are doubled vertically
for the correct aspect ratio, and SDL scales the result to the window,
with integer scaling and aspect correction as in APVSRaku.

### Testing

- Unit tests for the DSK, extended DSK and CDT parsers, the AMSDOS
  directory and headers, the autostart rules (against the sample
  images' directories), the disk controller's command sequences, and
  the sound chip's registers.
- A headless mode (`--frames=N --dump=<png>`), as in APVSRaku, for a
  regression suite of game screenshots.
- A behaviour reference emulator for comparing traces and screens.
  WinAPE is suggested for its debugger. Like MAME in APVSRaku, it's used
  only to check behaviour, and no code is ported (several CPC emulators
  are GPL).

## Feasibility and risk

| Area | Risk | Notes |
|---|---|---|
| Z80 | Low | Z80Core is proven and passes ZEXALL. The CPC timing layer and interrupt acknowledge are host-side. |
| Gate array, CRTC, palette | Medium | Well documented. Game-level accuracy is very achievable, and drawing per character makes rasters work. Demo-level accuracy (CRTC type differences, cycle-exact tricks) is hard, but out of scope. |
| Sound chip | Low | Small, well understood. |
| Keyboard by character | Medium | A known approach from MZRaku. The risk is games that use symbol keys as controls. |
| Disk controller and DSK | Medium | Standard behaviour is straightforward. Copy protections exercise edge cases. A corpus of protected disks is needed for testing. |
| Tape playback | Low to medium | The CDT format is TZX-derived and fully specified. Warp keeps custom loaders quick. |
| Firmware traps and file store | Medium | This is the novel part. The jumpblock interface is documented in the firmware manual (in `_technical-docs`). The return conventions of each entry need care. Trap addresses depend on the ROM. |
| Automatic disk and tape changes | **High** | This is heuristic by nature. The file layer removes the need for most swaps. The sector-ID rule handles many protected multi-disk games. The rest need hotkeys or per-game shims. |
| Autostart | Low to medium | Rule-based, with a command-line override. |
| SDL3 on Windows and Linux | Low | Already proven in APVSRaku. |

## Route to the proof of concept and beyond

A first outline, to become `docs/roadmap.md`.

- **Milestone 0: foundations.** Git, a private GitHub repository, the
  solution layout, the Z80Core submodule, `.gitignore` with the `_`
  rule, CI for Windows and Linux, `--sdl-test`, and developer notes in
  `docs/developer/` (gate array, CRTC, PPI, sound chip, disk controller,
  firmware jumpblock).
- **v0.1: boot to BASIC.** The 6128 memory map and ROM paging, gate
  array, CRTC drawn per character, PPI, keyboard matrix with typing by
  character, and CPC timing. Done when the 6128 boots to `Ready` in a
  window and typed BASIC works.
- **v0.2: disk.** DSK and extended DSK, the disk controller, and the
  sound chip. Done when `CAT` and `RUN"GHOST` typed by hand play
  Ghostbusters with sound.
- **v0.3: the proof of concept.** Autostart and joysticks. Done when
  `CPCRaku "Ghostbusters (1985)(Activision).dsk"` goes straight into the
  game.
- **v0.4: the file layer.** File store, AMSDOS traps, `.zip`, `.m3u`,
  and saves. Done when the Gauntlet disk multiload runs with no disk
  access delays.
- **v0.5: tape and the 464.** CDT pulse playback, motor control, warp,
  cassette traps, the shared tape position, and the 464 and 464 + DDI-1
  models. Done when Football Manager loads instantly and both sides of
  Gauntlet's tape play through without intervention.
- **v0.6: protection and swapping.** The automatic swap rules, `|CPM`
  boot, and a corpus of protected disks. Done when the CP/M Gauntlet
  boots and a protected multi-disk title changes disks by itself.
- **v1.0.0:** first public release, launching cleanly from LaunchBox on
  Windows and Linux.
- **Later:** per-game shims and key profiles, CRTC type selection, demo
  compatibility, snapshots, and the 664 and Plus range.

## Open questions

1. **Z80Core.** The plan needs no changes to Z80Core. If a small
   additive change turns out to be cleaner (a timing-table hook), is it
   acceptable in the shared `sgillon/Z80Core` repository, keeping MZRaku
   unaffected?
2. **Reference emulator.** Is WinAPE acceptable as the behaviour
   reference, or do you prefer another (Caprice32, ACE-DL, Arnold)?
3. **Tapes on the 6128.** Some early tape-only games call 464 ROM
   addresses directly and fail on a 6128. Should tapes still default to
   the 6128 (with `--model=464` and a future per-game list), or should a
   tape-only launch default to the 464?
4. **Nothing to run.** When no program is obvious, should the emulator
   type `CAT` at the `Ready` prompt so the files are listed, or leave
   the prompt untouched?
5. **Playlist directives.** Are the `#CPCRAKU:` lines in `.m3u` files
   useful, or should options stay on the command line only?
6. **Licence.** MIT, as for the sibling projects?

## ROM notice

The CPC system ROMs are copyright Amstrad plc and Locomotive Software
Ltd. The notice to include in the README and the program's `--about`
output, per Cliff Lawson's 1999 statement (`amstrad-rom-permissions.txt`):

> Amstrad have kindly given their permission for the redistribution of
> their copyrighted material but retain that copyright.

The ROMs are distributed unaltered and free of charge. A Locomotive
Software credit is added alongside, pending your confirmation of their
position.
