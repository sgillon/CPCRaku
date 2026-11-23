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

After the game's disks comes a **save disk**, a blank disk in AMSDOS's data
format (`DskImage.BlankData`), for games that keep saved games on a disk of
their own. It isn't listed with the others. Once written to, it's kept as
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

`Open` looks for a file in this order:

1. a file the game saved, unless the save disk is in and has the file
2. a shared file, or one on the current disk
3. one on another disk, which then becomes the current disk. Not for a
   disk-identity file when the save disk is in, or a prompt has just named
   the disk: a blank save disk has no ID.BIN, and the game must see that

The log says "Disk 2 (name) is now in drive A" when step 3 swaps disks.

A name without an extension tries a blank extension, then BAS, then BIN,
at each step, as AMSDOS does.

### Disk checks

Some games check which disk is in the drive by reading a small file that
differs between disks, and ask for the other disk if it's the wrong one.
Pirates prints "INSERT GAME DISK SIDE 2 THEN PRESS TRIGGER", waits for
fire, and reads ID.BIN, which holds 1 on side 1 and 2 on side 2. Its save
disk has an ID.BIN holding 3.

The traps keep the text the game prints through TXT OUTPUT (&BB5A, which
BASIC's `PRINT` uses) since the last file opened. They also count the
player's presses (`Keyboard.PlayerPresses`, frames with a new key or fire;
keys typed by autostart don't count). `DiskPrompt.Read` looks for the last
"insert", "turn", "flip" or "place" in the text, and for what follows:

| Printed | Disk put in |
|---|---|
| "save disk", "saved game disk", "blank", "formatted" | the save disk |
| "side 2", "disk 2", "side B" | game disk 2 |
| none of these | none named |

Bit 7 is ignored (Pirates marks the ends of its lines with it), and so are
control codes. Then, when a file is opened:

- **A prompt the player answered** (a press since the last file opened)
  puts in the disk it names, before the file is looked for. This applies
  to opening a file for writing too, so a game that asks for its save disk
  and then saves without checking it saves to the save disk.
- **The disk-identity rule.** A disk-identity file is on several disks,
  different on each, and no more than a record (128 bytes) long. If one is
  opened after a press, with a prompt that names no disk or with nothing
  printed (a game that draws its own text), it comes from the next disk
  that has it.
- **The repeated-open rule.** If the same disk-specific file is opened
  twice in a row, the second open moves on to the next disk that has it.
  Opening any other file in between resets this. It catches a disk check
  the first rule guessed wrong, or one with no prompt.
- **Menus.** If the game printed text that isn't a prompt, such as Pirates'
  town menu before it checks that side 2 is still in, neither of the last
  two rules applies. If the same file is checked that way after a press
  four times running, the disk moves on anyway, in case a game draws its
  own prompt but prints other text.

Shared files never swap. Of the example disks, only Pirates' ID.BIN is a
disk-identity file.

Pirates' saves, as these rules play them:
- In town, "SAVE GAME" checks ID.BIN with no prompt, so side 2 stays in.
- "INITIALISE DISK" asks for "A FORMATTED DISK", so the save disk goes in.
  It's blank, so AMSDOS finds no ID.BIN, and Pirates writes one holding 3,
  then FAME.
- Picking a slot checks ID.BIN again, finds 3, and saves SGAME*n* and
  SLDAT*n*. Then "INSERT GAME DISK SIDE 2" puts side 2 back.
- "CONTINUE A SAVED GAME" asks for "GAME SAVE DISK", and the hall of fame
  asks for "YOUR GAME SAVE DISK".

### Not yet done

- Swapping by sector ID, for loaders that read sectors from the other
  side without going through AMSDOS.
- Hotkeys to change disk by hand.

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
