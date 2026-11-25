# Tapes

How CPCRaku reads CDT tape images and plays them to the CPC: the signal
for software that reads the tape itself, and instant reads for records in
the firmware's own format.

## CDT images

A CDT file is a TZX file (the ZX Spectrum's tape format) holding a CPC
tape. Timings are in T-states of the Spectrum's 3.5 MHz clock, whatever
the machine. `CdtImage` keeps the blocks, and also plays them once, at
load, into the whole tape's signal: a list of `TapePulse`s, each a level
held for a number of T-states.

| Block | What it plays |
|---|---|
| &10 standard speed data | Pilot tone (8063 pulses before a header, 3223 before data), two sync pulses, the data, a pause |
| &11 turbo speed data | The same, with the timings given in the block. Almost every CPC tape uses this. |
| &12 pure tone | A number of pulses of one length |
| &13 pulse sequence | Pulses of the lengths given |
| &14 pure data | Data with no pilot or sync |
| &15 direct recording | The level, sample by sample (Elite's loader) |
| &20 pause | Silence. A pause of 0 ("stop the tape") is nothing: on a CPC the motor relay stops the tape. |
| &24 and &25, loop start and end | The blocks between, repeated |
| &2B signal level | Sets the level for the next pulse |
| &21, &22, &30 to &35, &5A | Information only, kept (text and group names) but silent |
| &18, &19, &23, &26 to &28 | Skipped, with a warning. None of the sample tapes uses them. |

**Pulses are edges.** Each pulse flips the level and holds it for its
length, starting from low. Each data bit is two pulses: two of the zero
length for a 0, two of the one length for a 1, most significant bit
first. Only the last byte can have fewer than 8 bits.

**Pauses are low.** The last pulse before a pause still ends with an
edge, then the opposite level holds for 1 ms, then the signal is low for
the rest of the pause. (After a high pulse that's just low throughout;
after a low pulse, 1 ms of high and then low.) The edge matters: loaders
time the last bit of a block by it. Getting this wrong (running a high
pulse on into the pause) turned the last bit of each of Booty's blocks
from 0 to 1, failing their checksums. Direct recordings set the level
for each sample, and runs of the same level are joined into one period.

Each block records where its signal starts (`FirstPulse`), so the deck can
be wound to any block.

## The tape deck

`TapeDeck` is a deck with PLAY always pressed. The tape moves while the
motor relay (PPI port C bit 4) is on, and the signal goes to the cassette
input (PPI port B bit 7). When the tape is stopped, ended or absent, the
input reads low.

The motor has inertia: the tape starts or stops only once the relay has
stayed changed for 20 ms. Laser Squad sets the motor bit for a couple of
milliseconds every frame while it waits at its menus. With a motor that
followed the relay instantly, the tape crept on about 6 pulses a frame,
past the start of the scenario the player then chose. The firmware's
keyboard scan also clears the bit for a moment while the tape runs.

A tape at its end with the motor running raises `Ended` (see "Tape
sides"), whether it played there or the instant trap wound it there.

The machine moves the tape on after every instruction, by the
instruction's microseconds. The deck counts in half T-states, so each
microsecond is exactly 7 of them (3.5 T-states). The level software reads
is the level at the start of the instruction that reads it. Every read
by the same instruction is early by the same amount, so the gaps between
edges, which is what loaders measure, are exact to within an instruction.

### Why instruction times matter

Tape loaders time the gaps between edges by counting round a loop that
reads the port, usually with `IN A,(C)`. The firmware's loader measures
the pilot tone first and adapts to it. Many custom loaders compare their
counts with fixed numbers instead, so the CPU has to run each loop at
exactly the CPC's speed. See `CpcTiming`, and "Clocks and timing" in
[system-overview.md](system-overview.md).

## Instant loading: the CAS READ trap

The firmware reads every tape record through one routine: the one that
`CAS READ` (&BCA1) jumps to. `CAS IN OPEN`, `CAS IN DIRECT`, `CAS IN
CHAR` and `CAS CATALOG` call it for each header and data record.
`CassetteTraps` traps that routine. It finds the routine's address from
the jumpblock in RAM, so the trap works with either OS ROM.

When the CPU reaches the routine (with the lower ROM switched in), it has
been asked for `DE` bytes of the record with sync byte `A`, to go at
`HL`. The trap looks along the tape from the deck's position:

- information blocks and pauses are passed over;
- a firmware record with a different sync byte is passed over, as the
  firmware does;
- a firmware record with the right sync byte, and good CRCs for the
  segments asked for, is the answer. Its bytes are written to memory,
  the tape is wound to the end of the block, and the routine returns
  with carry set (success);
- anything else (a custom-format block, a tone, a recording) means the
  firmware wouldn't find the record instantly either. The trap lets the
  routine run, and it reads the signal;
- if the tape runs out first, the next side goes in (as it would once the
  tape played to its end) and the search goes on there. So A.P.B. loads
  both sides instantly, reaching its title screen 2.8 seconds after power
  on.

The trap also skips the wait in `CAS START MOTOR`: the firmware runs the
motor for about 2 seconds before each record, for the tape to get up to
speed, unless the motor's already on. When the next record will be read
instantly, there's nothing to wait for. The wait is found by its code
(`LD BC,&00C8` and a call, 28 bytes into the routine, in both OS ROMs).

A block is missed only once the tape is within 64 pulses of the end of
its pilot tone: the firmware needs very little pilot to catch a record.
(Booty's tape starts with no gap, so the firmware's 2.5 second motor
start plays nine tenths of the first pilot, and the firmware still reads
it.)

So BASIC's `RUN"`, `LOAD`, the "Press PLAY then any key" and "Loading …
block …" messages, and headerless loaders that call `CAS READ` with
their own sync bytes (A.P.B. uses &42, and &80 and &81) all work as
normal, but each record loads at once.

### Firmware records

A record is the sync byte, then the data in 256-byte segments, each with a
2-byte CRC, then a trailer of (normally) four &FF bytes. Header records
(sync &2C) hold one segment, the first 64 bytes of which are the header.
Data records (sync &16) hold up to 2K of a file. The CRC is CCITT
(polynomial &1021), starting at &FFFF, stored inverted, high byte first.

`TapeRecord` decides whether a block is a firmware record by decoding it,
not by its length: the Speedlock tapes' loaders are in records a byte
longer than standard, which the firmware reads. A block also has to be at
a speed the firmware reads: a one's pulses between 1.5 and 2.5 times as
long as a zero's.

## Starting a tape

With no disk in the set, autostart types `RUN"` (after `|TAPE` on the
6128, which otherwise sends file calls to the disk). `--run=NAME` types
`RUN"NAME`.

The machine answers "Press PLAY then any key" itself, by typing a space,
whenever a tape is in the deck: the tape is always ready. It knows the
prompt as KM WAIT KEY called from the cassette manager's prompt routine,
which it finds in the ROM: the one routine that checks the messages flag
(`LD A,(nn)`, `OR A`, `SCF`, `RET NZ`) and then calls KM WAIT KEY (the
call is at &28E1 in OS 3.0, &2771 in OS 1.0). The prompt doesn't count as
the software waiting for a key, so the screen stays blank.

Why not `RUN"!`, which leaves out the prompt and the other messages?
Gauntlet's BASIC loader pokes &BF09 and calls &BF08, in the firmware's
stack: the zeros there run as NOPs up to whatever the loading left behind
on the stack. Loading with the messages on leaves the right code there.
Without them it runs something else and resets the CPC. So tapes load the
way their players loaded them.

The firmware runs the motor for about 2.5 seconds before it reads
anything, to let the tape get up to speed, so a block right at the start
of a tape is missed (as on a real CPC). Real tapes start with a gap.

While starting, a running tape motor counts as loading, as disk activity
does, so the screen stays blank until the game changes the display: for a
custom loader, usually its loading screen.

## Warp

In the window, while the tape motor runs with tape left to play, the
machine runs as fast as the host allows, showing each slice's last
picture but not the sound. Emulated time doesn't change, so loaders can't
tell. Headless runs are always flat out.

## Tape sides

The playlist's tapes (or a zip's, in name order) are in order. When one
plays to its end with the motor on, the next goes in, rewound: what a
player does on "turn the tape over". Karnov and A.P.B. ask for this.
Laser Squad's scenarios 3, 5 and 6 are on side B: it reads on through
side A, which then changes by itself.

A side that goes in this way waits at its start, with PLAY up, until the
CPC reads the cassette input with interrupts off. That's what a loader
does. A game waiting for the frame flyback reads the same port, but with
interrupts on. Gauntlet needs this: it turns the motor on as it shows
"Rewind tape to start of side 2, press space and start the tape", then
waits for SPACE. With PLAY down, side A's last few seconds played, side B
went in, and its first block had gone past before the player pressed
SPACE. Karnov and Laser Squad are already reading when the side changes,
so their side B starts at once.

(When the instant trap turns the tape over, the new side doesn't wait:
the firmware is reading it.)

## Running out

When the last tape has played to its end and the software goes on
reading it, the player is told: the tape image may be missing a side, or
be incomplete. `CpcMachine.TapesRanOut` is raised once, when for 2 seconds
the motor has stayed on at the end, the cassette input has been read with
interrupts off, and no interrupt has been taken. That's a loader waiting
for more. A game that leaves the motor on after loading doesn't set it
off, as it isn't reading the tape with interrupts off. Given all their
sides, no sample tape sets it off. A.P.B. given only side A does, as it
asks for side B, and the session shows a notice saying to put both sides
in a zip or a playlist.

## Not done yet

- Rewinds: the rules in
  [feasibility-and-architecture.md](../feasibility-and-architecture.md#changing-disks-and-tapes-automatically)
  for a game that wants an earlier block again.
- Saving to tape (through the file traps, as files): planned for v0.6, see the [roadmap](../roadmap.md#v06-protection-and-swapping).
