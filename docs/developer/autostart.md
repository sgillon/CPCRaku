# Autostart

Code: `src/CPCRaku.Core/Launch/AutoStart.cs` (choosing the command) and
`AutoStarter.cs` (typing it and noticing the start), with the front end in
`WindowMode` and `HeadlessMode`. Tests: `AutoStartTests`,
`AutoStarterTests`, and `ExampleSoftwareTests`, which checks all 23 example
disk titles (local only).

## Choosing the command

Only user 0's visible, valid files count (see
[amsdos-directory.md](amsdos-directory.md)). Cheat and trainer files are
left out too: names starting `POKE`, `CHEAT`, `TRAIN` or `HACK`, and the
`.POK` and `.BAK` extensions. "Runnable" means a blank extension, `.BAS` or
`.BIN`. The first rule that matches wins:

1. **`--run=`** a file name, `cpm` or `none`.
2. **CP/M** (`|CPM`) for a system format disk with nothing runnable, such
   as an empty directory or only `.COM` and data files. Also for a disk with
   no AMSDOS directory but a CP/M boot sector (&41 on track 0).
3. **`DISC` or `DISK`**, typed without an extension, so AMSDOS tries
   blank, `.BAS` and `.BIN` in turn. A hidden one counts here, as
   `RUN"DISC` runs it anyway (The Shadows of Sergoth's `DISC.BAS` is
   hidden).
4. **The only `.BAS` file.**
5. **A file named like the image:** a name of 4 or more characters that
   starts the normalised image name. To normalise, remove the bracketed and
   parenthesised parts, then everything but letters and digits, then
   upper-case the rest, so "Bruce Lee (1984)(US Gold)[t SJG]" becomes
   `BRUCELEE`. The longest match wins. A name can also leave out the middle:
   at least 4 characters of the start, then the end. Sequels are often
   shortened this way, so `SUMMER2` matches `SUMMERGAMES2` (Summer Games 2).
6. **The only `.BIN` file.**
7. **The only file with a blank extension.**
8. **`CAT`**, to list the files for the player.

The command is `RUN"NAME.EXT`, which runs BASIC and binary files alike.
Inside a zip, the image name is the `.dsk` entry's name.

## Typing it

`AutoStarter` works through these phases. Every time is in emulated frames,
so the result doesn't depend on the host's speed:

| Phase | Until |
|---|---|
| Waiting for the prompt | The firmware enters KM WAIT CHAR, as BASIC does at `Ready` (about frame 51). Gives up after 10 seconds |
| Settling | 10 more frames. A key pressed within 3 frames of the prompt (2 on the 464) is lost |
| Typing | The command is typed through the keyboard matrix (`TypingQueue`, 4 frames a key) |
| Starting | The software changes the display, or waits for a key itself. Failing that, the disk has been idle for 3 seconds, or 30 seconds have passed |
| Running | |

**Finding KM WAIT CHAR.** Its address comes from the firmware's jumpblock
in RAM. The entry at &BB06 is `RST 1` (&CF) followed by the address in the
lower ROM: &1BBF on the 6128 and &1A3C on the 464. `CpcMachine` sets
`HasWaitedForKey` when the PC reaches it. Waiting through the jumpblock
itself isn't enough, because BASIC calls the routine directly.

**A display change** is any of:
- a different screen mode
- a change to CRTC registers 0 to 13
- a pen showing a colour it didn't show during Settling and Typing

The last one matters because the firmware flashes pens 14 and 15 every 10
frames even at the prompt. In practice the trigger is the program's first
`MODE` (the firmware blanks every pen to clear the screen), `INK` or
`BORDER`, or a game setting up its own screen.

**Disk idle** counts disk controller commands and file calls answered by
the traps together (`CpcMachine.DiskActivity`; see
[file-layer.md](file-layer.md)).
A BASIC loader that reads several files before touching the screen
(Switchblade, Mission Genocide) keeps the screen hidden until it does. An
error such as "not found" puts BASIC back at the prompt, which counts as
waiting for a key, so the screen shows at once.

## The front end

While `AutoStarter.Hidden` is true, the window:
- shows black
- runs frames flat out, looking at the window every 15 ms
- throws the sound away
- ignores the player's keys

Ghostbusters is on screen about 0.2 seconds after launch, even in a Debug
build. Headless runs use the same phases without the blanking.

## Results with the example disks

The rules pick the expected program on all 23 titles. Ghostbusters, Elite,
Switchblade and Mission Genocide were checked running. Their screens appear
when the game first sets up its display (Ghostbusters' black border,
Switchblade's blank screen), never at the BASIC prompt. Both CP/M disks
boot through `|CPM`: Hitchhiker's Guide reaches its first prompt, and
Gauntlet's protected CP/M disk reaches its credits.
