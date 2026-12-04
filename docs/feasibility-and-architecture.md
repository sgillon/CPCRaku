# CPCRaku: feasibility and initial architecture

Drafted 2026-11-22, from the project brief in `claude.md` and the answers
to the first round of questions. Revised the same day with the answers to
the document's open questions and an analysis of 28 sample disk and tape
images. This document covers whether the project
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
| Machines | CPC 6128 by default, for tapes as well as disks, so 128K software runs. CPC 464 as an option (`--model=464`), with the DDI-1 disk interface added automatically when a disk is loaded. The 664, the Plus range and the GX4000 are out of scope for now. |
| Tech stack | C# on .NET 10. One SDL3 window through the `ppy.SDL3-CS` binding, `settings.ini`, command-line flags and hotkeys. No menus. Same structure as APVSRaku. |
| CPU | Z80Core (`sgillon/Z80Core`), included as a git submodule, as MZRaku does. Changes to it are acceptable if needed. They are made in the Z80Core repository, and MZRaku's regression suite is run against them. |
| Behaviour reference | WinAPE, used to compare behaviour only. No code is ported from any emulator. |
| Licence | MIT. |
| Platforms | Windows and Linux. macOS will probably work as a side effect of SDL3 and .NET, but isn't a target. |
| Media formats | `.dsk` (standard and extended), `.cdt`, `.zip` holding any of these, and `.m3u` playlists. |
| Multiple disks or tapes | An `.m3u` playlist, given on the command line in place of an image. Playlists can also carry settings (see [Command line and playlists](#command-line-and-playlists)). |
| Protected and custom-loader software | In scope (option C): full disk controller and tape signal emulation, with automatic disk and tape changes. Per-game shims are expected eventually but are kept out of the first design. |
| Starting games | Without user input when there is an obvious program to run, or when one is named on the command line. Otherwise the emulator types `CAT` and waits at the BASIC prompt. |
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

- **Host only.** Look at the opcode at PC before each step, then use the
  plain T-states that Z80Core returns to tell a taken branch from an
  untaken one. This needs no change to Z80Core.
- **Additive Z80Core hook.** Let a host supply its own timing table.
  This is cleaner. Changes to Z80Core are acceptable, so the choice
  between the two is made in v0.1 on whichever reads better. Any
  Z80Core change goes in its own commit in the Z80Core repository, with
  a note so MZRaku's regression suite can be run against it.

**Interrupt acknowledge.** The gate array clears part of its interrupt
counter when the CPU accepts an interrupt. Z80Core's
`HandleInterruptIfPending()` is public, so the host can call it before
each `Step()` and see that an interrupt was accepted when it returns
more than zero. No core change is needed.

## What the sample software shows

The 42 images in `_example-software` (23 disk titles, 11 tape titles) were
parsed with a throwaway script: disk formats, directories, AMSDOS headers,
anomalies on each track, and tape block types and encodings. In the
tables, "firmware format" means blocks that fit the firmware's layout: a
sync byte, then 256-byte segments each followed by a 2-byte CRC. The
firmware can read these at any speed, so the file layer can serve them.

### Disks

| Image | What's on it | Layer, and what it tests |
|---|---|---|
| Ghostbusters | Data format: `GHOST.BAS`, `.BIN`, `.SCR` | File layer. Autostart: one `.BAS` file. |
| Footballer of the Year | Data format: `FOTY.BIN`, `.BI1` to `.BI3` | File layer. Autostart: one `.BIN` file (the `.BI1` to `.BI3` files don't count). |
| Gauntlet | Data format: `GAUNTLET.BAS`, `GAUNT2` to `GAUNT14.BIN`, a headerless `GAUNTLET.CSM` | File layer, with multiload. |
| Gauntlet [cpm version] | System format with an empty directory. Tracks 1 to 39 use sector IDs &11 to &18 with one ID repeated. | Hardware layer. Autostart: `\|CPM`. |
| Bruce Lee [t SJG] | Data format: `BRUCE.BAS`, plus the trainer's `INFLIVES.BAS` and `.BAK` | Autostart: two `.BAS` files, so the name match picks `BRUCE.BAS`. |
| Firelord [cr] | Data format: `FIRELORD.BIN`, `FIRELOR2` to `FIRELOR4.BIN`, two of them with run addresses | Autostart: the name match picks `FIRELORD.BIN`. |
| Formula One | Data format: `FORMULA1.BAS` and two `.BIN` files | Autostart: one `.BAS` file. |
| Platoon | Data format: `PLATOON.BAS`, `.1`, `.2`, `.3`, `.LOD`, `.PRG`, `.SCR` | File layer, with non-standard extensions. |
| Road Runner | Data format: a protected `DISC.BAS`, almost everything else hidden | Autostart: `DISC`. Hidden files must still load. |
| Shadow Dancer | Data format: `DISC.BIN` (actually a protected BASIC program), plus junk directory entries (a blank name, and garbage in user 2) | Autostart: `DISC`. The directory reader has to ignore junk entries. |
| Robocop | System format, 45 tracks. The directory holds `M.BAS` and `ROBOCOP.BIN`. Tracks 5 onwards have five 1K sectors (IDs 1 to 5), all with deleted-data marks. | Hardware layer: copy protection and non-standard sector sizes. Autostart: `M.BAS` **⚠ verify against WinAPE**. |
| Rolling Thunder | Data format, 43 tracks. The directory sectors hold text ("To play this game … RUN"DISK" …") and junk `.ALK` entries, plus one real file, `DISK.BIN`. Track 7 has 18 sectors of 256 bytes with random IDs and mismatched cylinder numbers. Tracks 8 onwards are deleted-data sectors. | Hardware layer: protection. The `.ALK` entries suggest Alkatraz **⚠ verify**. Autostart: `DISK`, which the junk-tolerant directory reader still finds. |
| Killed Until Dead, disks 1 and 2 | Data format on both. Disk 1: `KILL.BAS`, a BASIC program named `KILL.BIN`, and a headerless `L2.BIN`. Disk 2: 47 small `.BIN` files. **Five file names appear on both disks** (`AP`, `DK`, `FC`, `RO`, `SV`). | File layer across two disks. Duplicate names decide which copy wins (see below). |
| Pirates, disks 1 and 2 | Data format, 42 tracks. Almost everything is hidden. The only visible file is `PIRATES.BIN` (a BASIC program). **Each disk has its own `ID.BIN`** (1 byte, loaded to &C7D4 on disk 1 and &C7D8 on disk 2), clearly so the game can check which disk is inserted. Disk 1 track 40 has sector IDs &81 to &88 and &79. | The hardest file-layer case: the game asks for disk 2, then checks `ID.BIN`. Also a protection track beyond 40. |
| Summer Games, disks 1 and 2 | Disk 1: `DISK.BIN` only, with the same track 7 and deleted-data protection as Rolling Thunder. Disk 2: empty directory, tracks 2 onwards have 8 sectors with IDs &B1 to &B8. | Hardware layer across two disks. The sector IDs differ between the disks, so the sector-ID swap rule should handle swaps both ways. |
| Elite | Data format: `ELITE.BAS`, `CHEAT.BAS` and seven `.BIN` files | Autostart: the cheat program is ignored, leaving one `.BAS` file. Saves commanders to disk. |
| Laser Squad | Data format, 42 tracks: `LS.BIN` only | Autostart: one `.BIN` file. Saves games to disk. |
| The Lords of Midnight | System format: a visible `DISC.BAS`, plus hidden `LORDS.BAS`, `BOOT.BIN` and `PROTINFO.BIN` | Autostart: `DISC`. A system-format disk can still start from AMSDOS. Saves games to disk. |
| Mission Genocide | Data format: `GENOCIDE.BAS`, a cheat file `GENOCIDE.POK`, two `.BIN` files, and a headerless `FILEINFO.TXT` (an archiver's note) | Autostart: one `.BAS` file. Hardware scrolling and split screen. |
| Switchblade | Data format: `SB.BAS`, `POKES.BAS`, `LOADER.BIN`, `CODE1` to `CODE4.BIN` | Autostart: only works once cheat files are ignored, leaving `SB.BAS`. Hardware scrolling. |
| Super Cauldron, Prehistorik 2 | Data format with **10 sectors per track (&C1 to &CA) on all 42 tracks**. A small `DISC` loader that AMSDOS can read (AMSDOS only sees &C1 to &C9), plus junk directory entries | Autostart: `DISC`. The loader then reads the 10-sector tracks itself. Both games use full-screen (overscan) display, which is at the edge of the video scope. |
| The Hitchhiker's Guide to the Galaxy [cpm version] | System format. CP/M files only (`HITCHHIK.COM`, `.DAT` and others, no AMSDOS headers). The system tracks hold CP/M 2.2 with "Loading the game …" built in. | Autostart: `\|CPM`, and the boot does the rest. |

### Tapes

| Tape | Blocks | Layer, and what it tests |
|---|---|---|
| Football Manager | 15 header and data pairs, all firmware format at standard speed | File layer: instant loading. |
| Karnov, side A | Firmware header and loader, then large firmware-format blocks at about double speed | File layer. |
| Karnov, side B | Named firmware files `level1` to `level10`, each a header and three data blocks at double speed | File layer: **named multiload across a side change**. The emulator should switch sides itself. |
| A.P.B., sides A and B | Firmware loader, then firmware-format blocks with custom sync bytes (&42, and &80/&81 pairs on side B) at double speed | File layer through the CAS READ trap, which has to honour the sync byte the game asks for. Side B is a headerless multiload, served in tape order. |
| Gauntlet, sides A and B | Firmware loader, then blocks in a custom format (sync &82 onwards on side A, &80/&C0 on side B) | Hardware layer: a custom loader with multiload. |
| Deflektor, Blood Brothers | Firmware loader, then large blocks in a custom format with sync &19 at a similar speed. Probably the same loader family. | Hardware layer. A candidate for a loader shim later. |
| Cobra Stallone, Batman, Head Over Heels | All three Ocean tapes have the same structure. A firmware-style loader (header blocks one byte longer or shorter than standard), then 96 or 128 pure tones and pulse sequences in loop groups, then pure data blocks. | Hardware layer: one protected loader family, almost certainly Speedlock **⚠ verify**. The tape decoder needs block types &12, &13, &14, &21 and &22. Three samples of one family make it the obvious first candidate for a loader shim. |
| Booty | Firmware loader (`BOOTY`, `BOOTY1`), then 88 small blocks in a custom format with sync &B2, and a direct-recording block | Hardware layer: a custom loader with many small blocks. |
| Elite | Firmware loader (`ELITE`, `ELITE1`), then 71 direct-recording (sampled) blocks | Hardware layer. The tape decoder needs block type &15 (direct recording). The loader is possibly Bleepload **⚠ verify**. |
| Laser Squad, sides A and B | Firmware loader, then custom-format blocks. Each scenario is a block with its own sync byte (&64 and &65 on side A, &66, &68 and &69 on side B). | Hardware layer: **a multiload that picks blocks by sync byte**. The loader skips forward to the scenario it wants, so the tape may need rewinding or a side change. This is the test for the tape-end rules. |

### What this changes in the design

- **The directory reader must tolerate junk.** Protected disks put text
  and garbage where the directory is. Entries with invalid characters
  or impossible block numbers are ignored for autostart and the file
  store. They are still visible to software that reads the sectors.
- **Autostart rules** gained `DISK` alongside `DISC`, and ignore cheat
  and trainer files. Matching on the image name now comes before the
  single-`.BIN` rule, and system-format disks with only CP/M files boot
  with `|CPM`. The rules below pick the right program for all 23 disk
  titles.
- **"Disk 1" and "disk 2" are usually the two sides of one 3" disk.**
  Throughout this document, "disk" means one image, which is usually
  one side, and "swapping disks" usually means turning the disk over.
- **The file store needs a "current disk", and has to tell shared files
  from disk-specific ones.** Files that appear on both sides are
  normally identical copies, put there to save turning the disk over.
  Killed Until Dead has five, and Pirates has six plus `ID.BIN`. The
  exception is a disk-identity file: Pirates' `ID.BIN` holds `01` on
  side 1 and `02` on side 2. See the next section.
- **The disk controller must handle deleted-data marks, sectors of 256
  bytes and 1K, 10-sector tracks, cylinder numbers that don't match the
  track, and images of up to 45 tracks.** Every protected sample uses at
  least one of these.
- **The CAS READ trap must match the requested sync byte.** A.P.B. shows
  that firmware-format blocks with custom sync bytes are common, and
  can still load instantly.
- **The tape decoder needs the full common block set,** including pure
  tones, pulse sequences, pure data, loop groups and direct recording.
- **Firmware blocks are recognised by decoding, not by length.** The
  Speedlock loaders' first blocks are one byte off the standard length
  but may still be firmware-loadable. A block counts as firmware format
  if its segments decode with good CRCs.

The images stay out of git (in `_example-software`), so tests that need
them are skipped when the folder is missing. A manifest in
`docs/developer/` will list each sample and what it tests.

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

**The current disk.** The store always knows which disk is notionally in
drive A. This is the same disk the hardware layer has inserted, so the
two layers never disagree. A file open is resolved like this:

1. Saved files for this game (from `saves\`).
2. The current disk.
3. The other disks in playlist order. If the file is found on one of
   them, **that disk becomes the current disk**, as if the player had
   swapped. Later opens, and sector reads through the controller, then
   see the disk the game evidently wanted.

This handles most "insert disk 2" moments without any heuristics,
because the first file the game asks for after the prompt usually exists
only on disk 2.

**Shared and disk-specific files.** When the media set is loaded, every
file name that appears on more than one disk is compared byte for byte,
including its AMSDOS header:

- **Identical copies are shared files.** Publishers put them on both
  sides to save turning the disk over. They count as one file that every
  disk has, so opening one never changes the current disk. Killed Until
  Dead's five duplicates are all identical, as are six of Pirates'
  seven.
- **Copies that differ are disk-specific files,** with one copy per
  disk. The usual reason is a disk-identity check: Pirates' `ID.BIN` is
  a 1-byte file holding `01` on side 1 and `02` on side 2 (the load
  addresses differ too). Opening one serves the current disk's copy, and
  the repeated-open rule below applies to them.

**The repeated-open rule.** Pirates asks for the other side, then loads
`ID.BIN`. Under the rules above, the current disk's copy is served, the
check fails, and the game asks again. So: **if the game opens a
disk-specific file again with nothing else opened in between, the next
disk that has it becomes the current disk.** A game polling for the
right disk steps through the set and stops on the right one, within one
retry for a two-sided game. Limiting the rule to disk-specific files
means a game that rereads a shared or single-disk file never causes a
swap. This needs checking against the real game (**⚠ verify with
Pirates in v0.4**). If it isn't enough, a playlist directive can say
outright which file identifies the disk.

A small disk-specific file whose contents differ only in a byte or two
is very likely an identity file. That gives a later option: read which
disk the game wants straight from the request, without stepping through
the set. It isn't needed while the simple rule works.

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
| A file is opened through the firmware | Served from the current disk if it's there. Otherwise from the first other disk that has it, which becomes the current disk (see [the current disk](#media-and-the-file-store)). |
| A disk-specific file (different contents on different disks) is opened again with nothing else opened in between | The next disk with that file becomes the current disk. This is for disk-identity checks such as Pirates' `ID.BIN`. Shared (identical) files never trigger it. |
| The controller asks for a sector ID that isn't on the inserted disk but is on exactly one other disk in the set, at that track | Swap to that disk and answer the request. This works well where disks have different formats or protection, as in Summer Games (&C1 to &C9 on disk 1, &B1 to &B8 on disk 2). |
| A tape side ends while the motor is on | Move to the next side or tape. |
| The motor starts again after the last side has ended | Rewind to the start of the side the multiload data is on (a heuristic for games like Gauntlet that read levels in order). |
| The tape loader skips forward past the end of a side, looking for a block by sync byte (Laser Squad's scenarios) | Move to the next side or tape. If the block was behind the tape position, the rewind rule above brings it round again. |
| Anything ambiguous, such as two data-format disks read by sector | No automatic action. Hotkeys: next disk (which for a two-sided game means turning it over), previous disk, next tape side, rewind. Per-game shims come later. |

The playlist order sets the starting state: the first disk in drive A and
the first tape in the deck. Drive B is empty unless a setting or playlist
directive says otherwise.

### Starting the game

**Choosing what to run (disk):** only visible, valid directory entries
count (no hidden files, no junk). Cheat and trainer files are also left
out: names starting `POKE`, `CHEAT`, `TRAIN` or `HACK`, and the `.POK`
and `.BAK` extensions. The first rule that matches wins.

1. `--run=<file>` on the command line (or a playlist directive),
   `--run=cpm`, or `--run=none` to just boot.
2. A system-format disk with no files AMSDOS can run (none, or only
   CP/M files such as `.COM`): `|CPM`. CP/M game disks carry their own
   boot that starts the game.
3. `DISC` or `DISK`, with a blank extension, `.BAS` or `.BIN`. `DISC` is
   the CPC convention, and some publishers used `DISK`. Even a hidden
   one counts, as AMSDOS runs it anyway.
4. Exactly one `.BAS` file.
5. A file whose name matches the image name. The image name is
   normalised: bracketed and parenthesised parts removed, then
   everything except letters and digits removed, then upper-cased. A
   file matches if its name (at least 4 characters) is the start of that
   normalised name. `BRUCE` matches "Bruce Lee", but `FIRELOR2` doesn't
   match "Firelord".
6. Exactly one `.BIN` file.
7. Exactly one file with a blank extension.
8. Otherwise boot to the `Ready` prompt, type `CAT` so the files are
   listed, and wait.

Against the samples:

| Rule | Picks |
|---|---|
| 2 | Gauntlet [cpm version], Hitchhiker's Guide [cpm version] |
| 3 | Road Runner `DISC.BAS`, Shadow Dancer `DISC.BIN`, Rolling Thunder `DISK.BIN`, Summer Games `DISK.BIN`, Lords of Midnight `DISC.BAS`, Super Cauldron `DISC.BAS`, Prehistorik 2 `DISC` |
| 4 | Ghostbusters, Gauntlet, Formula One, Platoon, Killed Until Dead `KILL.BAS`, Robocop `M.BAS`, Elite `ELITE.BAS`, Mission Genocide `GENOCIDE.BAS`, Switchblade `SB.BAS` |
| 5 | Bruce Lee `BRUCE.BAS`, Firelord `FIRELORD.BIN`, Pirates `PIRATES.BIN` |
| 6 | Footballer of the Year `FOTY.BIN`, Laser Squad `LS.BIN` |

The run command is `RUN"<name>`. It works for both BASIC programs and
binary files, so the file's type doesn't matter.

**Tape:** `RUN"` on the 464. On the 6128 and the 464 + DDI-1, `|TAPE` and
then `RUN"`.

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
playlist. Lines starting `#` are comments, which keeps the files valid
for any other program that reads `.m3u`. Lines starting `#CPCRAKU:`
carry settings. They use the same names as the command-line options,
and the command line wins if both are given:

```
#CPCRAKU:run=PIRATES.BIN
#CPCRAKU:model=6128
Pirates (1987)(Microprose Software)(Disk 1 of 2).dsk
Pirates (1987)(Microprose Software)(Disk 2 of 2).dsk
```

This also gives per-game information somewhere to live at launch, with
no separate database. That will matter when custom-loader and swap
shims arrive, e.g. `#CPCRAKU:idfile=ID.BIN` or
`#CPCRAKU:driveb=2`. Directives the emulator doesn't recognise are
reported in the log and otherwise ignored, so older builds still run
newer playlists.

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
- **Controllers.** The first gamepad or joystick is CPC joystick 0 and the
  second is joystick 1. The stick or d-pad gives the directions, A is
  fire 2 (the one most games read) and B is fire 1. A plain joystick SDL
  has no mapping for uses its first two buttons the same way. Holding
  Back + Start on a gamepad quits, as in APVSRaku.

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
- WinAPE as the behaviour reference, for comparing traces, screens and
  disk controller results through its debugger. Like MAME in APVSRaku,
  it's used only to check behaviour, and no code is ported from it or
  any other emulator (several CPC emulators are GPL).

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
| Automatic disk and tape changes | **High** | This is heuristic by nature. The current-disk rule in the file store removes the need for most swaps. The sector-ID rule handles protected sets whose disks differ, such as Summer Games. Disk-identity checks (Pirates) depend on the repeated-open rule, which is unproven. The rest need hotkeys, playlist directives or per-game shims. |
| Autostart | Low to medium | Rule-based, with a command-line override. |
| SDL3 on Windows and Linux | Low | Already proven in APVSRaku. |

## Route to the proof of concept and beyond

A first outline. The live version, with progress, is
[roadmap.md](roadmap.md).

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
- **v0.4: the file layer.** File store with the current-disk rules,
  AMSDOS traps, `.zip`, `.m3u` with directives, and saves. Done when
  the Gauntlet disk multiload runs with no disk access delays, all 23
  disk titles autostart correctly, Killed Until Dead and Pirates run
  across both sides with no swapping, and Elite, Laser Squad and Lords
  of Midnight save and reload games through `saves\`.
- **v0.5: tape and the 464.** CDT pulse playback with the full common
  block set, motor control, warp, cassette traps (including CAS READ
  with sync bytes), the shared tape position, and the 464 and 464 +
  DDI-1 models. Done when Football Manager, Karnov (both sides) and
  A.P.B. load instantly, and the custom-loader tapes load without
  intervention: Gauntlet, Deflektor, Blood Brothers, the three Ocean
  Speedlock tapes, Booty, Elite, and both sides of Laser Squad.
- **v0.6: protection and swapping.** The sector-ID swap rule, `|CPM`
  boot, and the protected-disk edge cases. Done when the two CP/M
  titles, Robocop, Rolling Thunder, Super Cauldron and Prehistorik 2
  boot, and Summer Games changes disks by itself. Mission Genocide,
  Switchblade, Super Cauldron and Prehistorik 2 also serve as the video
  checks against WinAPE from v0.2 onwards.
- **v1.0.0:** first public release, launching cleanly from LaunchBox on
  Windows and Linux.
- **Later:** per-game shims and key profiles, CRTC type selection, demo
  compatibility, snapshots, and the 664 and Plus range.

## Questions answered

All the questions from the first draft are settled and folded into the
[decisions](#decisions-so-far):

- Z80Core changes are acceptable if needed.
- WinAPE is the behaviour reference.
- Tapes default to the 6128 too.
- Type `CAT` when there's nothing obvious to run.
- Playlists carry settings.
- The licence is MIT.

The one open item is Locomotive Software's position on the ROMs (below).

## ROM notice

The CPC system ROMs are copyright Amstrad plc and Locomotive Software
Ltd. The notice to include in the README and the program's `--about`
output, per Cliff Lawson's 1999 statement (`amstrad-rom-permissions.txt`):

> Amstrad have kindly given their permission for the redistribution of
> their copyrighted material but retain that copyright.

The ROMs are distributed unaltered and free of charge, with a Locomotive
Software credit alongside. The working assumption is that Cliff Lawson's
statement covers the Locomotive parts of the ROMs. That is being
confirmed. If a separate Locomotive statement turns up, it goes in
`roms/` with the Amstrad one.
