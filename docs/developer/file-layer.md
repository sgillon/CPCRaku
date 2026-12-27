# The file layer

Code: `src/CPCRaku.Core/Files/` (`FileStore`, `AmsdosTraps`,
`AmsdosHeader`, `AmsdosName`, `AmsdosProtection`) and
`src/CPCRaku.Core/Media/MediaLoader.cs`. Tests: `FileLayerTests.cs`.

The file layer holds every file from every disk in memory and answers the
firmware's file calls from there. Files load instantly from whichever disk
has them, so there's no disk swapping. Software that drives the disk
controller itself still gets the emulated drive, with the disk the file
layer thinks is in it.

## What gets loaded

`MediaLoader.Load` takes the files named on the command line, in order:

| File | What it gives |
|---|---|
| `.dsk` | that disk |
| `.zip` | the disks its own `.m3u` names, if it has one; otherwise every `.dsk` in it, in name order |
| `.m3u` | the images it lists, one per line, relative to the playlist. A playlist can name zips, but not other playlists |

In a playlist:
- Blank lines and lines starting `#` are skipped.
- `#CPCRAKU:name=value` lines give settings, such as `#CPCRAKU:run=PIRATES.BIN` or `#CPCRAKU:model=6128`. The first line for a name wins, and the command line wins over any playlist.
- The front end knows `run` and `model`. It warns about any other setting and ignores it.

The first disk starts in drive A. The saves folder is named after the
first file given, without its extension.

If the game's profile says it saves to a disk of its own (see
[profiles.md](profiles.md)), a **save disk** comes after the game's disks:
a blank disk in AMSDOS's data format (`DskImage.BlankData`). It isn't
listed with the others. Once written to, it's kept as
`saves\<name>\disks\Save disk.dsk`, like any written disk (see "Sector
writes"), and used from then on.

## The store

`FileStore` reads each disk's AMSDOS directory and keeps every readable
file by user, name and extension. Files that are on more than one disk and
byte-for-byte the same everywhere are **shared**. Killed Until Dead's
AP, DK, FC, RO and SV files are on both disks, for example. Every other
file is **disk-specific**.

The store tracks a **current disk**, the one notionally in drive A. When
that changes, the machine puts that disk in the emulated drive too, so a
loader that then reads sectors directly finds the disk it expects.

When a file is opened, two things happen in turn:

1. **The disk choosers decide which disk is in drive A.** This stands in
   for the player changing disks. See "Changing disks", below.
2. **The store finds the file**, in this order:
   1. the save disk's copy, if the save disk is in and has the file
   2. a file the game saved
   3. a shared file (any disk's copy will do), or the copy on the disk in
      drive A

   If none of these has it, the trap leaves the call to AMSDOS, which looks
   on the disk in drive A and reports "not found".

A name without an extension tries a blank extension, then BAS, then BIN,
at each step, as AMSDOS does.

### Changing disks

The store asks its **disk choosers** (`FileStore.Choosers`, each an
`IDiskChooser`) in turn. Each sees a `DiskRequest`:
- the name asked for, and whether it's being read or written
- the disk in drive A, how many game disks there are, and the save disk
- each disk's copy of the file, whether the copies are shared, and whether
  the file was the last one opened
- whether the game saved the file earlier
- whether the player has pressed a key or fire since the last file opened
  (`Keyboard.PlayerPresses` counts frames with a new press; keys typed by
  autostart don't count)
- what the game printed through TXT OUTPUT (&BB5A, which BASIC's `PRINT`
  uses) since the last file opened. The traps keep this.

Each chooser answers **Insert** (put this disk in), **Keep** (leave the
disk that's in) or **Pass** (no view: ask the next). The first answer that
isn't Pass decides. The log says "Disk 2 (name) is now in drive A" and why.

The core has one chooser, `StandardDiskChooser`, with the rules every game
gets. They're chosen to be safe for any game:

1. A file on the disk that's in comes from that disk. A shared file, a
   file the game saved, or a file being written changes nothing.
2. **The repeated-open rule.** A disk-specific file opened twice in a row
   comes from the next disk that has it the second time. Opening any other
   file in between resets this. Some games check which disk is in by
   reading a small file that differs between disks, and ask again if it's
   the wrong one, so the second try gets the other disk.
3. A file that isn't on the disk that's in puts in the first disk that has
   it. Killed Until Dead changes disks this way.
4. **The read-again rule**, for software reading sectors itself (see
   below).

Anything more particular to a game, such as reading its prompts or giving
it a save disk, comes from its **profile**. A profile's chooser goes in
front of the standard one. See [profiles.md](profiles.md).

#### Sector reads and writes

Some games read their data with disk code of their own, not through
AMSDOS. The Pawn's side 2, for instance, has sectors &71 to &79 that
AMSDOS can't read. Before each read, write or scan of drive A, the disk
controller calls `Fdc765.BeforeTransfer`. The traps pass this on to the
store (`FileStore.ChooseForSector`), which asks the choosers again with a
`SectorRequest`:
- the cylinder, head and sector ID, and whether it's a write
- whether it reads the directory: the first four sectors of the
  directory track (&C1–&C4 on track 0 for a data disk, &41–&44 on track
  2 for a system disk)
- the disks, and the player's presses and printed text since the last file
  opened or sector read
- whether it reads the same sector again: the same cylinder, head and
  sector ID of the same disk as the last sector read, with no file opened
  or sector written in between
- for a read again, which other game disks have a different track there

AMSDOS's own disk access (for calls left to it) goes the same way. Once
the choosers have answered, presses and printed text count afresh.
Without that, one press would change disk again on the next read.

The standard rules keep the disk for every sector request but one: **the
read-again rule**. A sector read again, after the player pressed a key or
fire, puts in the next game disk whose track there is different. Epyx's
games coded by Choice (Summer Games, World Games, California Games) show
why. Each event is a block of tracks starting with a header (`AA`, then a
name such as `EV6`), and the game knows where its block starts. To check
the disk, it reads that track's first sector with READ TRACK and compares
the name with one built into its code. Both disks have the same sector
IDs there, and the name it wants can't be seen from outside, so the first
check can't be answered from the right disk. But a wrong disk brings a
prompt, and after the player's press the same check comes again:

- **Summer Games** checks again straight after the press, so the rule puts
  disk 2 in and the game carries on.
- **World Games** goes back to its menu after the press. The check comes
  again when the player picks the event again, and the rule puts the disk
  in then.
- **California Games** asks "USE SIDE B AGAIN?". Answered with Y, it
  checks again straight away. Answered with fire, it goes back to its
  menu, as World Games does. Its events are loaded with READ TRACK, 8
  tracks each, and unpacked to &2300 (BMX: disk 2, tracks 23 to 16). In
  some copies of disk 2, track 23's sector &B6 is wrong from about byte
  226 and marks no error, so BMX's code stops partway through a routine
  and its first call into what follows crashes. WinAPE does the same: a
  damaged image, not something to fix (found 2026-12-26).

The track must differ, so a disk that would fail the check the same way
is passed over, and the rule never puts in the save disk or moves on from
it (that's a profile's business, as with Pirates). A game that reads the
same sector twice without a press (polling, say) keeps its disk.

### Changing disks by hand

Page Down and Page Up (`GameSession.ChangeMedia`) call
`FileStore.ChangeDiskByHand`, which puts the disk in and sets a flag. The
game's next look at drive A clears the flag without asking the choosers:
a sector request, or a file open when the file is on that disk (or is
being written, or is saved, or isn't on any disk). So a key press, or a
check made again, doesn't move the player's disk straight on. A file
open for a file that's only on another disk goes to the choosers as
usual. Without a store (`--traps=off`), only tapes can be changed by
hand.

### Not yet done

- Swapping by sector ID, for loaders that read sectors from the other
  side without first reading its directory. The feasibility study
  expected Summer Games to need it, but its disks share sector IDs where
  it checks them: the read-again rule covers it instead. No game yet
  needs this.

## The traps

AMSDOS takes over the firmware's cassette jumpblock. Each entry from
&BC77 (CAS IN OPEN) to &BC98 (CAS OUT DIRECT) holds `DF 8B A8`, an `RST 3`
far call through the address at &A88B, which points into ROM 7.

`AmsdosTraps.TryHandle` runs before every instruction (`Z80Cpu.PreStep`).
When the CPU reaches one of these entries and the entry still holds an
`RST 3` to an address in ROM 7, the trap does the call's work, sets the
registers AMSDOS would return, and pops the return address. If a game has
put its own code in the jumpblock, or switched to tape with `|TAPE`, the
entry no longer matches and nothing is trapped. No ROM byte changes.

Registers follow the firmware manual. Success is Carry true and Zero false.
Failure is Carry false, with an error number in A:

| A | Meaning |
|---|---|
| &0E | the file isn't open as this call expects |
| &0F | hard end of file |
| &1A | soft end of file (a Ctrl+Z in an ASCII file) |

### Reading

CAS IN OPEN parses the name (B characters at HL). It leaves the call to
AMSDOS when:
- B is 0 (tape's "the next file")
- the name gives drive B, or AMSDOS's current drive is B (AMSDOS's workspace, found at &BE7D, holds the drive then the user)
- the name has wildcards or bad characters
- no disk has the file, so AMSDOS looks and reports "not found" itself

Otherwise it copies the header's first &45 bytes to where AMSDOS keeps
the header of the file being read: its workspace + &55 (&A755). A file
with no header (ASCII) gets a made-up one of type &16. The call returns
HL = the header, DE = the load address, BC = the length, and A = the type.

The 2K buffer at DE is left alone. AMSDOS only fills it when characters
are read, so a game that reads files whole can pass any address for it.
Pirates passes the screen, and its BASIC variables, so writing the header
there garbled the screen and crashed the game. IN CHAR, IN DIRECT, TEST EOF, RETURN, IN CLOSE and IN ABANDON
then work on that file. Calls on a file AMSDOS opened itself go to AMSDOS.

CAS CATALOG always goes to AMSDOS, which reads the real directory.

### Writing

With the save disk in, CAS OUT OPEN goes to AMSDOS, which writes the file
to the save disk through the emulated drive. That takes as long as it does
on a real CPC, a second or two, but the save disk is then an ordinary disk.
`|ERA` and `CAT` work on it, and it opens in other emulators.

Otherwise, CAS OUT OPEN puts a made-up header where AMSDOS keeps the header
of the file being written, its workspace + &9F (&A79F), and returns its address
in HL. BASIC fills in the type and addresses there. The buffer at DE is
left alone, as for reading. OUT CHAR and OUT DIRECT collect the bytes, and
OUT CLOSE writes the file:

- BASIC and binary files get a 128-byte header: type, load and entry
  addresses, length and checksum.
- ASCII files have no header. The last record is padded with Ctrl+Z.
- A name with no extension gets AMSDOS's default: BAS for BASIC, BIN for
  binary, and none for ASCII.
- If nothing was written, no file is made. Many loaders run
  `OPENOUT"d":CLOSEOUT` just to set BASIC's file buffer aside.

Saved files go to `saves\<name>\` next to CPCRaku, as `NAME.EXT`, or
`3_NAME.EXT` for user 3. They're read back in at the next start, and they
come before the disks' own copies.

### Sector writes

Some games save by writing sectors, with their own disk controller code
or AMSDOS's sector routines, rather than through file calls. Laser Squad
and The Lords of Midnight do this. The Lords of Midnight writes game *n*
to whole tracks from track 2*n*. Writes that fall through to AMSDOS (drive B,
say) also end up as sector writes.

`DiskSaves` keeps them:
- `DskImage.Writes` counts sectors written and tracks formatted.
- Once a disk has been written to and the controller has been quiet for a
  second, the whole disk is saved as an extended DSK
  (`DskImage.ToBytes`) in `saves\<name>\disks\`, under the disk's own name.
  The front end saves once more as it closes.
- At the next start, a saved copy is used in place of the original image.
  Delete it to start again from the original.
- The store reads a disk's directory again after it has been written to,
  so a file written by sectors can then be opened through the traps.

The original images never change.

## AMSDOS headers

A header is the first 128 bytes of a BASIC or binary file:

| Offset | Meaning |
|---|---|
| 0 | user |
| 1 to 11 | name and extension, padded with spaces |
| 18 | type: 0 BASIC, 1 protected BASIC, 2 binary, &16 ASCII |
| 21 | load address (2 bytes) |
| 23 | &FF (first block) |
| 24 | length (2 bytes) |
| 26 | entry address (2 bytes) |
| 64 | length (3 bytes) |
| 67 | checksum: the sum of bytes 0 to 66 (2 bytes) |

A file has a header if the checksum matches. ASCII files don't have one.

## Protected files

AMSDOS scrambles files of odd type (protected BASIC is type 1) on disk.
Byte *i* of the data after the header is XORed with
`Table13[j % 13] ^ Table11[j % 11]`, where *j* = *i* mod 128, so the
pattern restarts with each record. The two tables are in the AMSDOS ROM at
&128C (13 bytes) and &1281 (11 bytes). They were found by loading Pirates'
protected PICK.BAS through the real AMSDOS and comparing memory with the
disk. The traps unscramble as they read and scramble as they write.

When a protected program ends, BASIC wipes memory up to HIMEM.

## Timing races

An instant load changes when the software carries on, relative to the
frame. Software with a race in it can then lose where it used to win.

Firelord [cr Mickey] is one. Its loader sets pens 1 to 3 to black, loads
the game, and the game sets its colours with SCR SET INK, which the
firmware applies at the next frame flyback. About 17 ms later, the game
turns interrupts off for good. With the traps, the load starts when the
firmware reads the SPACE press, at the same point in every frame, and the
flyback comes 1.2 ms too late: the menu is drawn in black. With real AMSDOS,
the load ends where the disk's rotation puts it, and the flyback falls in
time. The original release (Firelord (E)) has a different loader and works.

Left alone for now (decided 2026-12-03). If more games turn up with races
like this, one fix is to hand control back from a trapped load at a fixed
point in the frame, such as just after a frame flyback. That would change
the timing for every game, so the whole sample set would need checking
again.

## Checking it

- `--log-files` prints each file opened or saved through the traps, and
  each disk change, with the frame number.
- `--traps=off` loads everything through the emulated drive, as a real CPC
  would, which is useful for comparing.
- `CpcMachine.DiskActivity` counts disk commands and trapped calls
  together. Autostart's "disk idle" uses it, so a trapped loader counts as
  busy, as a slow one does.
- With traps on, 16 of the 23 example titles reach their title screens
  with one or two disk commands, rather than tens or hundreds. Lords of
  Midnight, Rolling Thunder, Summer Games and Super Cauldron open their
  first file through the traps, then read sectors directly. The two CP/M
  disks and Prehistorik 2 make no AMSDOS file calls at all.
