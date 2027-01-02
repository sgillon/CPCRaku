# Testing CPCRaku

Thank you for trying CPCRaku. This is a test release: it isn't finished,
and the point of it is to find out what doesn't work yet. Every game that
fails, and every time something is confusing, is worth hearing about.

CPCRaku is an Amstrad CPC emulator meant to feel like a games console. You
give it a disk or tape image (or a zip of them), and it starts the game by
itself. There's no typing, no disk swapping and no tape rewinding. Files
load at once, and saving just works.

## Getting started

Each release comes in two forms for each system:

- `CPCRaku-<version>-win-x64.zip` (or `linux-x64.tar.gz`): small, about
  2 MB. It needs the .NET 10 runtime: on Windows, ".NET Runtime 10" from
  [Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0) (if it's
  missing, Windows offers the download when CPCRaku starts); on Linux, the
  `dotnet-runtime-10.0` package.
- `CPCRaku-<version>-win-x64-standalone.zip` (or
  `linux-x64-standalone.tar.gz`): about 34 MB, with the .NET runtime
  inside, so nothing needs installing.

They work the same way.

**Windows.** Unzip the folder anywhere you can write to, such as your
Documents or Games folder (not Program Files: CPCRaku keeps its logs and
saves beside itself). Then do one of these:

- Drag a disk image, tape image or zip onto `CPCRaku.exe`.
- Run it from a command prompt: `CPCRaku "Some Game.dsk"`.

**Linux.** Unpack the archive with `tar xzf CPCRaku-*-linux-x64.tar.gz`,
then run `./CPCRaku "Some Game.dsk"`. It needs a desktop (X11 or
Wayland). SDL is inside the program, so beyond the .NET runtime (for the
small form) nothing else needs installing.

**LaunchBox.** Add CPCRaku as an emulator for the Amstrad CPC platform:

- Application path: `CPCRaku.exe`.
- Leave "Extract ROM archives before running" off: CPCRaku reads zips
  itself, and a zip can hold every disk or side of a game.
- No command-line parameters are needed. Add `--verbose` to see what
  CPCRaku is doing as it happens (see below).

Run `CPCRaku --help` to see all the options.

## Playing

| Control | What it does |
|---|---|
| The PC keyboard | Types what it says: a key types the same character on the CPC. |
| Esc | The CPC's ESC key. |
| The keypad | The CPC's f0 to f9 keys. |
| Alt or End | COPY. |
| Delete | CLR. |
| Gamepad d-pad or left stick | Joystick directions. The first two pads or joysticks connected are joysticks 0 and 1. |
| Gamepad A (or X) | Fire: the button most games read. |
| Gamepad B (or Y) | The second fire button. |
| A joystick (not a gamepad) | The stick moves, the first button fires, and the second is the second fire button. |
| Buttons in the wrong place? | Move them in `settings.ini`: copy `settings.example.ini`, which explains how. `CPCRaku --sdl-test` shows the button numbers. |
| F11 or Alt+Enter | Full screen. |
| F5 | Save the game as it is, whatever the game itself allows. There's one such save for each game: a new one replaces it. |
| F6 | Carry on from the F5 save, exactly where it was (disks the game wrote to go back to as they were then). With `--resume`, while a game starts and offers to carry on where you left off, F6 (or Start on a gamepad) says yes. |
| F7 | Scanlines on and off: every second row darkened, as on a monitor. |
| F9 | Pause, and carry on. |
| F10 | Start the game again from the beginning (a reset). |
| F12 | Save a screenshot, in the `screenshots` folder. |
| F8 | Save the machine's state for a bug report (see below). |
| Page Down | Put in the next disk, or the tape's next side, if the game asks for it and CPCRaku hasn't changed it by itself. |
| Page Up | Put the disk, or tape side, before back in. |
| Close the window, or hold Back + Start for a second | Quit. |

CPCRaku is a CPC 6128 unless told otherwise. For a 464, add
`--model=464`. A game that needs a 6128 starts again on one by itself.

## What you'll see

- **Disk and tape lights** in the top right corner, while a disk or tape
  is in use, and for a few seconds after one goes in. They say which disk
  or tape is in, such as "Disk 2/3", so a pause while something loads
  shows as a light, not as a hang.
- **Notices** in a box along the bottom, when something may not work:
  for example, when a tape has run out but the game still seems to be
  loading, or when CPCRaku couldn't tell which file starts a game.
- **Status lines** in the top left, but only with `--verbose`: each disk
  or tape going in, each file loading, each save. They're there to help
  with testing, and are off by default to keep the screen clear.

## What doesn't work yet

- Some copy-protected disks, and games that start from CP/M (`|CPM`).
- Some games that ask you to change disks don't yet change by themselves:
  use Page Down, and please report the game.
- Tapes with their own fast loaders load at their real speed, though
  CPCRaku runs flat out while they do.
- There's no way yet to change the keys or gamepad buttons.

A few games change disks or save in their own way, and need a **game
profile**: a small text file telling CPCRaku what they do. If a game asks
for a disk and the wrong one goes in, or its saves don't stick, see
PROFILES.md beside CPCRaku for how to write one. Profiles that work can
ship with CPCRaku for everyone.

## Reporting a problem

Please report problems on GitHub, with the bug-report form:
<https://github.com/sgillon/CPCRaku/issues/new/choose>. It asks for
everything below. Check the open issues first, in case the problem is
already known. The games tried so far, and what works in each, are in
GAMES.md beside CPCRaku (or
[on GitHub](https://github.com/sgillon/CPCRaku/blob/main/docs/games-tested.md)).

The most useful report says:

1. **The game**: the file name of the image, exactly, and where it came
   from if you know.
2. **What happened**, and what you expected. Roughly when: "on the title
   screen", or "about a minute in".
3. **The log.** Every run writes one in the `logs` folder beside
   CPCRaku. The newest is the one with the latest date and time in its
   name. It holds the version, what CPCRaku chose to do and why, and any
   errors. Reports on GitHub are public, so the log leaves your user
   name out of the paths in it: CPCRaku's own folder isn't shown, and
   your home folder is shown as `~`.
4. **A state dump**, if you can. Press **F8** at the moment things go
   wrong. A folder appears in `dumps` holding the machine's state, its
   memory, the picture and the log so far. Zip the folder and send it.
   Its `machine.state` lets CPCRaku carry on from that very moment, with
   the same disks or tapes and `--state=machine.state`, so whoever looks
   into the problem sees it happen.
5. **A screenshot** (F12) if something looks wrong, or a short video if
   it moves (a picture that rolls or flickers). On Windows, Win+Alt+R
   starts and stops recording one.

CPCRaku writes only to folders beside itself: `logs`, `saves` (the
games' saves), `screenshots` and `dumps`. If it can't write there, it uses
a CPCRaku folder in your local application data folder instead.

The CPC system ROMs are copyright Amstrad plc and Locomotive Software Ltd.
Amstrad have kindly given their permission for the redistribution of their
copyrighted material but retain that copyright.
