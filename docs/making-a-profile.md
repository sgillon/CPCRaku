# Making a game profile

Most games need nothing but CPCRaku itself. A few change disks or save in
their own way, and CPCRaku can't work out what they want by itself. A
**game profile** is a small text file that tells it. This guide walks
through writing one.

(For how profiles work inside CPCRaku, see docs/developer/profiles.md.)

## Does the game need one?

Signs that it does:

- The game asks for another disk, and the wrong one goes in, or nothing
  happens.
- A disk change takes two presses of a key or fire instead of one.
- The game saves to a disk of its own ("insert your save disk"), and the
  save isn't there next time.

If the game simply doesn't start, or crashes, a profile probably won't
help: report it instead (see the testers' guide, TESTING.md).

## Which to try first

A profile is the last thing to reach for, not the first:

1. **CPCRaku's own rules.** Most games need nothing. When one doesn't
   work by itself, report it: a rule that fixes it may fix other games
   too, for everyone, whichever version they have.
2. **A command-line option.** If CPCRaku starts the wrong file, or the
   game needs a 464, `--run=FILE` or `--model=464` may be all it takes.
   To keep the option with the game, put it in a playlist: an `.m3u` file
   beside the images, listing them, with a line such as
   `#CPCRAKU:run=GEOFF`. Say in your report which option worked: games
   that need the same one show where a rule could do it instead.
3. **A profile**, for what no option can do: a game that changes disks or
   saves in a way of its own.

## 1. See what the game does

Run the game with `--log-files` (and `--verbose`, to see it on the
screen too):

```
CPCRaku "Some Game.zip" --log-files --verbose
```

The log (in the `logs` folder) then shows each file the game opens, each
disk change and why CPCRaku made it, and each save. Play up to where it
goes wrong, quit, and look at the end of the log. Note what the game
printed when it asked for the disk, word for word.

## 2. List the game's files

CPCRaku recognises a game by the files on its disks, not by the image's
name, so a profile works whatever a collection calls the images:

```
CPCRaku --files "Some Game.zip" > files.txt
```

`files.txt` lists every file on each disk with its checksum, as lines
ready to copy into a profile:

```
; Disk 1: Some Game (Disk 1 of 2).dsk
GAME.BAS = 5D1F0A3C
GAME.BIN = 0B77E2C1
```

Pick two or three files that only this game is likely to have: the
loader, the main program, a data file. Avoid names many games use, such
as `DISC.BAS` on its own.

Leave the checksums out unless you need them. Other versions of a game
(another release, a budget re-release, a different dump) almost always
have the same files, though their checksums differ. Without checksums,
the profile works for all of them. Add a checksum only when two versions
need different settings, or when the names alone could match another
game.

## 3. Write the profile

Copy `profiles/_template.ini` into `profiles/user/`, and name it after the
game: `profiles/user/Some Game.ini`. The template explains every setting.
Delete the sections you don't need. A profile has up to five:

```ini
[Game]
name = Some Game

[Match]
; Files that must be on the disks. Without a checksum, any version of the
; file matches (usually what's wanted); with one, only that version does.
GAME.BIN
LEVELS.DAT

[Saving]
; "files" (the default): saves go to the saves folder as files.
; "save disk": the game saves to a disk of its own, and gets a blank one.
method = files

[Prompts]
; What the game prints to ask for a disk, and which disk it means: a
; number (the disks in the order they were loaded) or "save".
INSERT SIDE 2 = 2
INSERT SAVE DISK = save

[Disk Changes]
; For games that draw their own "insert disk 2" lettering (see below).
next disk on any press = no
```

### Prompts

A prompt only needs a distinctive part of what the game prints, such as
`SIDE 2` from "PLEASE INSERT SIDE 2 AND PRESS FIRE". Capitals and extra
spaces don't matter. Once the player presses a key or fire after the game
prints a prompt, CPCRaku puts in the disk the prompt names.

CPCRaku only sees text the game prints through the CPC's firmware (as
BASIC's `PRINT` does). Many games draw their own lettering instead. If
a prompt is listed and nothing happens, that's probably why: use
`next disk on any press = yes` instead. Then a key or fire, followed by
the game checking which disk is in, puts in the next disk.

### Two examples

`profiles/Pirates.ini`: Pirates keeps its saves on a disk of its own,
and asks for each disk by name.

```ini
[Game]
name = Pirates!

[Match]
PIRATES.BIN
PICK.BAS
ID.BIN

[Saving]
method = save disk

[Prompts]
GAME SAVE DISK = save
A FORMATTED DISK = save
SIDE 1 = 1
SIDE 2 = 2
```

`profiles/Pawn, The.ini`: The Pawn draws its own "insert side 2" prompt,
so `[Prompts]` can't see it. Its files have checksums, which tie the
profile to the one version it was tried with: that's allowed, but the
names alone are usually enough.

```ini
[Game]
name = The Pawn

[Match]
PAWN.BAS = FE21EE7A
PAWN.BIN = E4ED28F9
COPY.BAS = F2BE1EA9

[Disk Changes]
next disk on any press = yes
```

## 4. Try it

Try the profile directly first:

```
CPCRaku "Some Game.zip" --profile="profiles/user/Some Game.ini" --log-files
```

The log's first lines say which profile is in use, and any line of it
CPCRaku didn't understand, with its line number. Play through the disk
changes or saves that went wrong before.

Then run the game without `--profile`. The log should say
`Profile: Some Game`, showing the `[Match]` files recognised it. If it
doesn't, check the file names and checksums against `files.txt`.

A profile in `profiles/user/` wins over one that comes with CPCRaku with
the same file name, and updates never change that folder.
`--profile=none` runs a game without any profile.

## 5. Share it

Send the profile with your report, saying which images you tried it with.
Profiles that work go into the `profiles` folder that ships with
CPCRaku, so the game works for everyone.
