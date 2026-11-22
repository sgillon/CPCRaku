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

**Early development: CPCRaku reads disks, but doesn't start software by
itself yet.** v0.1 is done: the CPC 6128 and 464 boot to the `Ready` prompt,
and BASIC can be typed and run. v0.2 adds the disk drive and sound: give it
a `.dsk` and type `CAT` and `RUN"NAME` to load from it. The plan is in [docs/roadmap.md](docs/roadmap.md), and the
reasoning behind it in
[docs/feasibility-and-architecture.md](docs/feasibility-and-architecture.md).

```
CPCRaku                    the CPC 6128 at the BASIC prompt
CPCRaku game.dsk           the same, with game.dsk in drive A
CPCRaku --model=464        the CPC 464
CPCRaku --sdl-test         check the window, sound, keyboard and gamepads
CPCRaku --about            ROM copyright notice and ROM check
CPCRaku --help             every option
```

Keys are mapped by character: whatever a key types on the PC, it types on
the CPC. The numeric keypad is the CPC's f0 to f9, Alt or End is COPY,
Delete is CLR, and F11 or Alt+Enter toggles full screen. Esc is the CPC's
ESC key, so close the window (or hold Back + Start on a gamepad) to quit.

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
