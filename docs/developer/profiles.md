# Game profiles

Code: `src/CPCRaku.Profiles/` (`IniFile`, `GameProfile`, `ProfileLibrary`,
`ProfileDiskChooser`). Profiles: `profiles/`. Tests: `ProfileTests.cs`.

Most games need nothing beyond the file layer's standard rules (see
[file-layer.md](file-layer.md)). A few change disks or save in ways that
need knowing about. Pirates keeps its saves on a disk of its own, and asks
for each disk by name. A **game profile** says what CPCRaku needs to know
about one such game.

## Where things live

Game-specific knowledge is kept out of the emulation:

- **CPCRaku.Core** does what it's told. The traps answer AMSDOS's calls, the
  store holds the files, and the drive holds a disk. Which disk is in comes
  from the store's disk choosers (`IDiskChooser`), through one hook. The core
  has only `StandardDiskChooser`, with the rules that are safe for every
  game. The core doesn't know profiles exist.
- **CPCRaku.Profiles** reads profiles, picks the one that matches the disks,
  and turns it into a `ProfileDiskChooser`, which goes in front of the
  standard one.
- **The front end** (`Program.cs`) connects the two. It finds the profile,
  adds a save disk if the profile asks for one, and puts the profile's
  chooser in front.

Tapes (v0.5) will use the same hook for tape sides.

## Profile files

Profiles are .ini files, chosen because they're easy to read and edit.
[`profiles/_template.ini`](../../profiles/_template.ini) describes every
setting, with examples. It's tested, so it can't drift from what the code
reads.

| Section | Setting | Meaning |
|---|---|---|
| `[Game]` | `name = Pirates!` | The name CPCRaku reports |
| `[Match]` | `PICK.BAS` or `PICK.BAS = 5D1F0A3C` | A file that must be on the disks, with or without a checksum |
| `[Saving]` | `method = files` or `save disk` | Saves to files of its own (the default), or to a disk of its own |
| `[Prompts]` | `GAME SAVE DISK = save`, `SIDE 2 = 2` | Text the game prints to ask for a disk, and which disk it means |
| `[Disk Changes]` | `next disk on any press = yes` | For games that draw their own prompts |

The rules of the format:
- `[Sections]`, then `setting = value` lines.
- Comments are lines of their own starting `;` or `#`.
- Capitals don't matter.
- `IniFile` reads the lines. `GameProfile.Parse` reports anything it
  doesn't understand by file and line, and skips it.

## Finding the profile

`ProfileLibrary.Load` reads `profiles\*.ini` next to CPCRaku, then
`profiles\user\*.ini`:
- A user's file replaces a shipped one with the same name, so a user's
  edits survive updates.
- Files whose names start with `_` (the template) are skipped.

A profile matches when every `[Match]` file is on the game's disks, with
the right checksum where one is given. The checksum is the CRC-32 of the
file's data, after any header (`GameProfile.Checksum`, using `Crc32`).

Matching goes by the files inside the images, not the image names:
LaunchBox, TOSEC and other collections name images differently, and
images of the same game differ, but the files on them are usually the
same. If several profiles match, a user's own wins, then the one that
names the most files.

`CPCRaku --files game.dsk` lists each disk's files with their checksums,
as `[Match]` lines ready to copy. `--profile=FILE` uses a given profile,
and `--profile=none` none. The console says which profile is in use.

## The profile's rules

`ProfileDiskChooser`:

- **Prompts.** Once the player has pressed a key or fire, the latest of
  the profile's prompts in what the game printed puts in the disk it
  names. "save" means the save disk; a number means that game disk.
  Text is compared with bit 7 dropped (Pirates marks line ends with it),
  control codes as spaces, capitals, and runs of spaces as one. A prompt
  for a disk there isn't (no save disk, say) is ignored. This works when
  the game opens a file for writing too, so a game that asks for its save
  disk and then saves straight away saves to the save disk. It works when
  the game reads or writes a sector with its own disk code, too.

  Only text printed through the firmware (TXT OUTPUT, as BASIC's `PRINT`
  uses) is seen. Many games draw their own lettering, and their prompts
  can't be read this way. The Pawn is one.
- **Otherwise, with prompts listed**, the disk stays in for:
  - a file on it
  - a file being written
  - a disk check: a file on several disks, different on each, and no
    more than a record (128 bytes) long

  The check must read the disk that's in, even a blank save disk with no
  ID.BIN, so the game sees it's the wrong one. A game that asks for disks
  by name checks the same disk again on purpose, so the repeated-open rule
  is off. Other files, only on another disk, go on to the standard rules.
- **Next disk on any press.** A press, then a disk check, puts in the next
  disk. This is for games that draw their own "insert disk 2, press fire"
  prompts, which `[Prompts]` can't see. There are two kinds of check:
  - opening a disk check file: the next disk that has it
  - reading the directory with the game's own disk code (see
    [file-layer.md](file-layer.md), "Sector reads and writes"): the next
    disk, round to the first after the last

With the save disk in, writes go to AMSDOS, which writes them to the save
disk through the emulated drive (see [file-layer.md](file-layer.md),
"Writing").

## Pirates

[`profiles/Pirates.ini`](../../profiles/Pirates.ini) matches PIRATES.BIN,
PICK.BAS and ID.BIN, saves to a save disk, and lists four prompts. Pirates
checks which disk is in by reading ID.BIN: 1 on side 1, 2 on side 2, 3 on
a save disk. Its saves go like this:

- In town, "SAVE GAME" checks ID.BIN with no prompt, so side 2 stays in.
- "INITIALISE DISK" asks for "A FORMATTED DISK", so the save disk goes in.
  It's blank, so AMSDOS finds no ID.BIN. Pirates writes one holding 3,
  then FAME.
- Picking a slot checks ID.BIN again (the save disk stays in), finds 3,
  and saves SGAME*n* and SLDAT*n*. Then "INSERT GAME DISK SIDE 2" puts
  side 2 back.
- "CONTINUE A SAVED GAME" asks for "GAME SAVE DISK", and the hall of fame
  asks for "YOUR GAME SAVE DISK".

Without its profile, Pirates still runs: each disk check takes two presses
(the repeated-open rule), but saving doesn't work.

## The Pawn

The Pawn shows another way of changing disks. Side 1 holds the program,
which AMSDOS loads. Side 2's data is in sectors &71 to &79, which AMSDOS
can't read, so the game reads them with its own disk code. It draws
"Please insert the Pawn disk side 2 and press a key" itself, so a
`[Prompts]` line for it does nothing. After the key, it reads side 2's
directory (track 0, sectors &C1 to &C4), and asks again if the disk is
wrong.

`next disk on any press = yes` covers this: the key, then the directory
read, puts side 2 in. In play the game doesn't read the directory again,
so typed commands don't change the disk. It saves and restores games
through AMSDOS, after "Please insert your saved games disk. Press return.",
so they go to `saves\` like any file and no disk changes.

## Adding a profile

For players, [making-a-profile.md](../making-a-profile.md) walks through
this step by step.

1. Run `CPCRaku --files` on the game, and pick a few files only it has.
2. Copy `_template.ini` to `profiles\user\`, fill it in, and try it with
   `--log-files`, which shows each disk change and why.
3. To ship it with CPCRaku, move it to `profiles\`. A test reads every
   shipped profile and fails on any line it doesn't understand.

New kinds of behaviour (a new setting, say) go in `GameProfile` and
`ProfileDiskChooser`, behind the same hook. The core shouldn't change.
