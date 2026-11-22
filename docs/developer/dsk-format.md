# DSK disk images

Code: `src/CPCRaku.Core/Media/DskImage.cs`. Tests: `DskImageTests`, with
images built in memory by `tests/CPCRaku.Tests/DiskBuilder.cs`.

Reference: <https://www.cpcwiki.eu/index.php/Format:DSK_disk_image_file_format>.

## Disk header (256 bytes)

| Offset | Standard ("MV - CPC") | Extended ("EXTENDED") |
|---|---|---|
| &00 | `MV - CPCEMU Disk-File\r\nDisk-Info\r\n` (only the first 8 bytes are checked) | `EXTENDED CPC DSK File\r\nDisk-Info\r\n` |
| &22 | Creator, 14 bytes | Creator, 14 bytes |
| &30 | Tracks (cylinders) | Tracks |
| &31 | Sides (1 or 2) | Sides |
| &32 | Track size, 16 bits, the same for every track | Unused |
| &34 | Unused | One byte per track (cylinder 0 side 0, cylinder 0 side 1, ...): its size ÷ 256. 0 means unformatted, with nothing stored |

Tracks follow from &100, side by side within each cylinder.

## Track header (256 bytes, then the sector data)

| Offset | Meaning |
|---|---|
| &00 | `Track-Info\r\n` |
| &10, &11 | Cylinder and side (`DskImage` goes by position, not these) |
| &14 | Sector size code N for the track |
| &15 | Number of sectors |
| &16 | GAP#3 length |
| &17 | Filler byte |
| &18 | 8 bytes per sector: C, H, R, N, ST1, ST2, and (extended only) the stored data length, 16 bits |

The sectors' data follows in the same order, starting at the track header's
offset + &100.

- **Standard:** every sector stores 128 × 2^N bytes, N being the track's
  size code (capped at &1800, as other emulators do).
- **Extended:** each sector stores its own recorded length. That can be:
  - **shorter** than 128 × 2^N. A read pads the missing bytes with zeros.
  - **longer**, by an exact multiple (2 or more) of 128 × 2^N. This is a
    **weak sector**: the copies are separate reads of a sector that reads
    back differently each time. `DskSector.NextRead` returns each copy in
    turn.
  - **anything else** (for example Speedlock's &1800 bytes for an N = 6
    sector). It's kept as one copy, as stored.

## What's kept

`DskImage` keeps everything the extended format describes: each sector's
ID (which needn't match its track or side), its recorded ST1 and ST2 error
flags, odd sizes, weak copies and unformatted tracks. A track beyond the
end of the image reads as unformatted.

The example disks cover all of these:
- deleted data (ST2 &40): Rolling Thunder and Summer Games
- 1K sectors: Robocop
- CRC errors (ST1 &20, ST2 &20): Prehistorik 2 and Super Cauldron
- unformatted tracks at the end: Laser Squad and Pirates

Writes (Write Data, Format Track) change the image in memory only. Saving
to `saves\` comes in v0.4.
