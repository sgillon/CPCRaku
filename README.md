# CPCRaku

An emulator for the Amstrad CPC 6128 and CPC 464, written in C# / .NET 10
with SDL3, for Windows and Linux.

**The objective: to make using the Amstrad CPC as much like using a console
as possible.** It isn't meant to be an authentic CPC experience. It's meant
to just work and take as much friction as possible out of playing your games:

- Games start automatically when the emulator is launched, with no typing.
- Disks and tapes swap automatically when the game asks for them.
- Saving just works, and your save is there next time.
- When something can't work, CPCRaku says why.

Authenticity, exact timing and matching the hardware for its own sake are
not goals. Like its sibling [MZRaku](https://github.com/sgillon/MZRaku), it aims to be an easy way to load and play
your games, especially from a front end such as LaunchBox:

- Give it a disk or tape image (or a `.zip`, or an `.m3u` playlist of
  several), and the game starts with no typing and no disk or tape
  handling.
- Every file on every disk and tape in the set is held in memory, and the
  firmware's file calls are answered from there. Multiload games load
  instantly, and there's no disk swapping or tape rewinding.
- Software that drives the disk drive or tape directly (custom loaders, copy
  protection) runs on a properly emulated disk controller and tape signal,
  with disks and tape sides changed automatically wherever possible.

## Download

The latest test release is on the
[releases page](https://github.com/sgillon/CPCRaku/releases), for Windows
and Linux, in two forms: a small one (about 2 MB) that needs the
[.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
installed, and a `-standalone` one (about 34 MB) with the runtime inside,
so nothing needs installing. Unpack it anywhere you can write to (not
Program Files: CPCRaku keeps its saves and logs beside itself), and drag
a game onto `CPCRaku.exe`, or set it up in LaunchBox.
[docs/testing.md](docs/testing.md) (`TESTING.md` in the download) covers
setting up, the controls, and reporting problems.

## Games tested

**[docs/games-tested.md](docs/games-tested.md) lists every game tried so
far, and how well each works** (it's `GAMES.md` in the download). It
covers disk and tape games, copy-protected disks, CP/M titles, games on
several disks that change them by themselves, and games that save to disk
or tape. Where a game needs something extra, such as `--model=464`, the
note says so. Tried one that isn't there, or one that doesn't work? Please
[report it](https://github.com/sgillon/CPCRaku/issues/new/choose).

## Status

**Experimental test releases: CPCRaku is being widened to more and more
games.** Give it a `.dsk`, a `.cdt`, a `.zip` or an `.m3u` playlist, and
it picks the program, types the command behind a black screen, and shows
the game as it starts. Files load instantly from any of a game's disks,
and from tapes in the firmware's format. Copy-protected disks and CP/M
titles run on the emulated disk controller. Tapes with their own loaders
play at top speed, showing their loading screens, and the next side goes
in by itself when one ends. Saved games go in `saves\` next to CPCRaku,
whether the game saves files, writes to the disk itself, saves to tape,
or (with a game profile) asks for a save disk of its own.

The emulation is checked against demos as well as games: Batman Group's
*Batman Forever* (2011), one of the most demanding productions for the
CPC's hardware, runs correctly.

Not done yet: tapes with their own fast loaders still take their real
time (at top speed), keys can't be mapped, a few games need `--run=` or
`--model=` to start, and the Plus range isn't emulated. The plan is in
[docs/roadmap.md](docs/roadmap.md), and the reasoning behind it in
[docs/feasibility-and-architecture.md](docs/feasibility-and-architecture.md).

## Using it

```
CPCRaku                    the CPC 6128 at the BASIC prompt
CPCRaku game.dsk           start the software on game.dsk (or game.zip)
CPCRaku side1.dsk side2.dsk   both disks, side 1 in drive A
CPCRaku game.cdt           start the tape (or "sideA.cdt sideB.cdt")
CPCRaku game.m3u           the disks the playlist lists
CPCRaku game.dsk --run=none   just boot, with game.dsk in drive A
CPCRaku --model=464        the CPC 464 (given a disk, it gets the DDI-1;
                           a game that needs a 6128 starts again on one)
CPCRaku game.dsk --verbose    show disks, tapes, loads and saves on screen
CPCRaku game.dsk --scanlines  darken every second row, as a monitor's
                              gaps between lines would
CPCRaku game.dsk --resume     offer to carry on where you left off last time
CPCRaku --sdl-test         check the window, sound, keyboard and gamepads
CPCRaku --about            ROM copyright notice and ROM check
CPCRaku --help             every option
```

A playlist lists images one per line, relative to itself. Lines starting
`#CPCRAKU:` give settings, which the command line overrides:

```
#CPCRAKU:run=PIRATES.BIN
#CPCRAKU:scanlines
#CPCRAKU:resume
Pirates (1987)(Microprose Software)(Disk 1 of 2).dsk
Pirates (1987)(Microprose Software)(Disk 2 of 2).dsk
```

A `.zip` holding several disks loads them all, in name order, or in the
order of an `.m3u` inside it.

## Controls

Keys are mapped by character: whatever a key types on the PC, it types on
the CPC. The numeric keypad is the CPC's f0 to f9, Alt or End is COPY,
Delete is CLR, and F11 or Alt+Enter toggles full screen. Esc is the CPC's
ESC key, so close the window (or hold Back + Start on a gamepad) to quit.

| Key | |
|---|---|
| F5 | Save the game as it is, in `saves\<game>\states\` (one save per game: a new one replaces it) |
| F6 | Carry on from the F5 save |
| F7 | Turn scanlines on and off (see `--scanlines`) |
| F8 | Dump the machine's state for a bug report, in `dumps\` |
| F9 | Pause, and carry on |
| F10 | Start the game again from the beginning |
| F12 | Save a screenshot, in `screenshots\` |
| Page Down | Put in the next disk, or the tape's next side |
| Page Up | Put the disk, or tape side, before back in |

With `--resume` (or `#CPCRAKU:resume` in a game's playlist), quitting
saves the game as it is, and next time CPCRaku offers to carry on where
you left off: press F6 (or Start on a gamepad) within 5 seconds (it counts
down) to say yes, or carry on playing to start afresh. `--resume=auto`
carries on without asking. It's off unless you turn it on, for a game as
here or for every game in `settings.ini` (see `settings.example.ini`).

Page Down and Page Up are for a game that asks for another disk or side
when CPCRaku hasn't changed it by itself. The disk light (or tape light)
shows which is in.

The first two gamepads or joysticks are CPC joysticks 0 and 1: the d-pad or left stick
to move, A to fire, and B for the second fire button. (A is the CPC's
"fire 2", where a one-button joystick's button is wired, so it's the one
most games read.) A joystick SDL doesn't know as a gamepad, such as a USB
Competition Pro in its PC mode, works too: its stick moves, its first
button fires, and its second is the second fire button. The log names each
controller as it connects, with its USB IDs.

A controller's fire buttons (and Back and Start) can be moved in
`settings.ini` next to CPCRaku, one `[Controller ...]` section for each
controller, named by its USB IDs. Copy `settings.example.ini`, which
explains how, to `settings.ini` and change it. `CPCRaku --sdl-test` shows
each controller's IDs and the number of each button you press. A
controller that connects as different devices at different times, as some
joysticks do, can have a section for each.

## What you'll see

While a disk or tape is in use, a light in the top right corner says so,
and which disk or tape is in ("Disk 2/3"). When something may not work, a
notice along the bottom says why: a tape that has run out while the game
is still loading, a save that failed, or a disk where CPCRaku couldn't tell
which file to start. With `--verbose`, status lines in the top left also
show each disk or tape going in, and each file loading and saving.

Every run in a window is logged in `logs\` next to CPCRaku (the newest 10
are kept), with the version, what CPCRaku chose to do and why, and any
errors. Report problems with the
[bug-report form](https://github.com/sgillon/CPCRaku/issues/new/choose),
which asks for the log. Testers: see [docs/testing.md](docs/testing.md).

## Game profiles

Most games need nothing but CPCRaku. When one doesn't start or change
disks as it should, try these in turn:

1. **Report it.** A fix to CPCRaku's own rules helps every game like it,
   whichever version you have.
2. **A command-line option**, such as `--run=FILE` or `--model=464`. A
   playlist keeps the option with the game (`#CPCRAKU:run=FILE`).
3. **A game profile**, for a game that changes disks or saves in a way of
   its own.

Profiles, in `profiles\` next to CPCRaku, describe those games. Pirates'
profile gives it a save disk and tells CPCRaku which disk each of its
prompts asks for. Put your own profiles in `profiles\user\`, where they
win over the ones that come with CPCRaku. Start from
`profiles\_template.ini`, and use `CPCRaku --files game.dsk` to see the
files a profile can match on.
[docs/making-a-profile.md](docs/making-a-profile.md) walks through writing
one.

## Building

```
git clone --recurse-submodules https://github.com/sgillon/CPCRaku.git
cd CPCRaku
dotnet build
dotnet test
```

To play games, use a Release build (`dotnet build -c Release`, then
`src\CPCRaku\bin\Release\net10.0\CPCRaku.exe`). It runs about five times
faster than a Debug build, which matters when a tape with its own loader
plays at top speed: Elite's 11 minutes of tape take about 16 seconds.

To make the release archives for Windows and Linux, run
`tools\package.ps1`. They go in `artifacts\`, two for each system: a small
one that needs the .NET 10 runtime installed, and a `-standalone` one with
the runtime inside, so nothing needs installing. The Linux ones are made
in WSL, so the program keeps its execute permission.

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
