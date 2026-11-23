# CPCRaku

An emulator for the Amstrad CPC 6128 and CPC 464, written in C# / .NET 10
with SDL3, for Windows and Linux.

Like its siblings [MZRaku](https://github.com/sgillon/MZRaku) and APVSRaku,
the aim is not to be the most accurate CPC emulator, but the easiest one to
launch games from, especially from a front end such as LaunchBox:

- Give it a disk or tape image (or a `.zip`, or an `.m3u` playlist of
  several), and the game starts with no typing and no disk or tape
  handling.
- Every file on every disk and tape in the set is held in memory, and the
  firmware's file calls are answered from there. Multiload games load
  instantly, and there's no disk swapping or tape rewinding.
- Software that drives the disk drive or tape directly (custom loaders, copy
  protection) runs on a properly emulated disk controller and tape signal,
  with disks and tape sides changed automatically wherever possible.

## Status

**Early development: CPCRaku starts the software on a disk by itself and
loads its files instantly from any of its disks, but can't use tapes
yet.** Give it a `.dsk`, a `.zip` or an `.m3u` playlist, and it picks the
program, types the command behind a black screen, and shows the game as it
starts. Saved games go in `saves\` next to CPCRaku, whether the game saves
files, writes to the disk itself, or (with a game profile) asks for a save
disk of its own. Gamepads are
the CPC's joysticks. The plan is in [docs/roadmap.md](docs/roadmap.md), and the
reasoning behind it in
[docs/feasibility-and-architecture.md](docs/feasibility-and-architecture.md).

```
CPCRaku                    the CPC 6128 at the BASIC prompt
CPCRaku game.dsk           start the software on game.dsk (or game.zip)
CPCRaku side1.dsk side2.dsk   both disks, side 1 in drive A
CPCRaku game.m3u           the disks the playlist lists
CPCRaku game.dsk --run=none   just boot, with game.dsk in drive A
CPCRaku --model=464        the CPC 464
CPCRaku --sdl-test         check the window, sound, keyboard and gamepads
CPCRaku --about            ROM copyright notice and ROM check
CPCRaku --help             every option
```

A playlist lists images one per line, relative to itself. Lines starting
`#CPCRAKU:` give settings, which the command line overrides:

```
#CPCRAKU:run=PIRATES.BIN
Pirates (1987)(Microprose Software)(Disk 1 of 2).dsk
Pirates (1987)(Microprose Software)(Disk 2 of 2).dsk
```

A `.zip` holding several disks loads them all, in name order, or in the
order of an `.m3u` inside it.

A few games change disks or save in their own way. **Game profiles**, in
`profiles\` next to CPCRaku, describe them. Pirates' profile gives it a
save disk and tells CPCRaku which disk each of its prompts asks for. Put
your own profiles in `profiles\user\`, where they win over the ones that
come with CPCRaku. Start from `profiles\_template.ini`, and use
`CPCRaku --files game.dsk` to see the files a profile can match on.

Keys are mapped by character: whatever a key types on the PC, it types on
the CPC. The numeric keypad is the CPC's f0 to f9, Alt or End is COPY,
Delete is CLR, and F11 or Alt+Enter toggles full screen. Esc is the CPC's
ESC key, so close the window (or hold Back + Start on a gamepad) to quit.

The first two gamepads are CPC joysticks 0 and 1: the d-pad or left stick
to move, A to fire, and B for the second fire button. (A is the CPC's
"fire 2", where a one-button joystick's button is wired, so it's the one
most games read.)

## Building

```
git clone --recurse-submodules https://github.com/sgillon/CPCRaku.git
cd CPCRaku
dotnet build
dotnet test
```

The Z80 CPU is [Z80Core](https://github.com/sgillon/Z80Core), included as a
git submodule. If you cloned without `--recurse-submodules`, run
`git submodule update --init`.

## ROMs

The CPC system ROMs are copyright Amstrad plc and Locomotive Software Ltd.
Amstrad have kindly given their permission for the redistribution of their
copyrighted material but retain that copyright. The ROMs are in
[`roms/`](roms/), unaltered. See [roms/README.md](roms/README.md).

## Licence

MIT. See [LICENSE](LICENSE). The licence covers CPCRaku's own code, not the
CPC system ROMs.
