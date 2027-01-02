# Save states

A save state is the whole machine, saved exactly, so that a loaded state
carries on as if the machine had never stopped: the same pictures, the
same sound, the same behaviour. The code is `MachineState` in
`src/CPCRaku.Core/State`.

## The file

| Bytes | What |
|---|---|
| 12 | `CPCRakuState` |
| 4 | The format's version (little-endian), `MachineState.Version` |
| the rest | gzip-compressed sections |

Each section is a name (a .NET `BinaryWriter` string) and a block of
bytes (a 32-bit length, then the bytes). Each part of the machine writes
and reads its own section, with `SaveState` and `LoadState` methods next
to the fields they save, so a field added to a chip is easy to add to its
state.

A state from another version of the format is refused with a notice,
never loaded wrongly. **Change `Version` whenever what's saved changes.**

States are about 70K for a 6128 game, and take about 3 ms to save or load.

## What's in it

The sections, in the order they're loaded:

| Section | What |
|---|---|
| `info` | The model, the frame, the disks' and tapes' names, when it was saved |
| `cpc` | `CpcMachine`'s own: time, the frame count, the tape in the deck, whether the last instruction was `EI`, what the notices watch |
| `z80` | Every register, `IFF1`/`IFF2`, the interrupt mode, `HALT`, `WZ` |
| `memory` | All the RAM, the ROM enables, the upper ROM and RAM configuration |
| `gate array` | Inks, the selected pen, the mode (and the one waiting for HSYNC), the interrupt counter |
| `crtc` | The registers and every counter and flag, so the frame carries on from the same character |
| `screen` | Where the beam is, and the picture so far (parts of it may not be drawn again) |
| `ppi` | The ports and control word |
| `ay` | The registers, the tone, noise and envelope generators, and the resampler |
| `keyboard` | The key being typed, and what was last noted for the player's presses |
| `typing` | Keys still to type |
| `model check` | What it has found |
| `disks` | Every disk, track by track (see below) |
| `fdc` | The drives (which disk, the head's place, the motor) and the controller, mid-command if need be |
| `tape` | Which tape is in, the pulse, the motor and relay |
| `cassette traps` | The firmware tape routines' addresses, and a saved tape file being read |
| `files` | The file layer: files open for reading and writing, the disk in drive A, what the disk choices go by |

## What isn't

- **The ROMs and the media.** A state loads into a machine of the same
  model, with the same disks and tapes in (checked by name). `GameSession`
  starts a machine of the state's model if need be.
- **The keys and joysticks the player is holding**: they come from the
  player, as they are when the state is loaded.
- **Sound waiting to be played.** A loaded state starts with none.
- **The autostart.** A loaded state carries on from wherever it was.
- **Files the game saved to the saves folder**, and tape saves: they stay
  as they are.
- **Copies of tape routines in memory** are found again as the state is
  loaded.

## Disks

Disks are saved whole, every sector and every copy of a weak sector, with
which copy is read next. They're put back in place, into the same
`DskImage`, so the file layer, the drives and the disk saves all see the
change; if anything differs, it counts as a write, so the file layer
reads the disk again and the change is kept as any write is. A disk put
in a drive from outside the machine's disk list is saved too, and made
afresh on loading.

## Tests

`SaveStateTests` saves in the middle of something (a BASIC program with
sound, typing, a disk read mid-sector, a disk being written, a file read
through the file layer, a tape playing through the signal), runs on,
loads the state into a fresh machine, and runs that as far. Every frame's
picture and sound must match, and the two machines' states must end the
same, section by section; a failure names the sections that differ. A part
of a chip left out of the state shows up straight away.

## Using a state from an F8 dump

Every F8 dump holds `machine.state`. Run CPCRaku with the same disks or
tapes and `--state=<dump>/machine.state` to carry on from that moment; with
`--headless`, `--frames` counts from the state's frame.
