# AMSDOS directory

Code: `src/CPCRaku.Core/Files/AmsdosDirectory.cs`. Tests:
`AmsdosDirectoryTests`.

## Formats

AMSDOS tells its two formats apart by the sector IDs on track 0:

| Format | Sector IDs | Reserved tracks | Directory |
|---|---|---|---|
| Data | &C1 to &C9 | none | track 0, sectors &C1 to &C4 |
| System (and "vendor") | &41 to &49 | 2 (the CP/M boot and system) | track 2, sectors &41 to &44 |

Anything else (IBM format, sector IDs &01 to &08, or a protected first
track) is `DiskFormat.Unknown`, with no directory.

Both formats have 512-byte sectors, 9 to a track, and 1K blocks. Blocks 0
and 1 hold the directory, and the highest block is 179 (data) or 170
(system). AMSDOS's disk parameters assume 40 tracks, whatever the image
holds.

## Entries

64 entries of 32 bytes (the CP/M 2.2 layout):

| Offset | Meaning |
|---|---|
| 0 | User number, 0 to 15. &E5 marks an unused entry |
| 1 to 8 | Name, padded with spaces |
| 9 to 11 | Extension. Bit 7 of byte 9 is read-only, and bit 7 of byte 10 is system (hidden from `CAT`) |
| 12 | Extent number (low bits) |
| 14 | Extent number (high bits) × 32 |
| 15 | Records (128 bytes each) in this extent, up to 128 |
| 16 to 31 | Block numbers, one byte each; 0 means unused |

A file over 16K has several entries (extents). `AmsdosDirectory` sorts them
by extent number and joins them: the records come to 128 for each full
extent plus the last extent's count, and the blocks are joined in order.

## Junk

Protected disks often put text or garbage in the directory sectors. Rolling
Thunder has its instructions there, and Shadow Dancer has a blank name and
nonsense in user 2. An entry is skipped if:
- its user number is above 15
- its name is empty, has a space in the middle, or has a character
  outside `!` to `~`
- its name has a lower-case letter, or one of `" * , . : ; < = > ? [ ] |`
- it has more than 128 records
- it uses block 0 or 1 (the directory itself) or a block beyond the disk

Skipped entries only stop autostart and the file store from seeing the
entry. Software that reads the directory sectors itself still sees them as
they are.
