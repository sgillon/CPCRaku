# Project roadmap

The plan for CPCRaku, from an empty folder to a release that can be
launched from LaunchBox. Drafted 2026-11-22 from the route in
[feasibility-and-architecture.md](feasibility-and-architecture.md), which
holds the decisions, the design and the reasoning. Every placement is
expected to move as reality lands. This document is the shape, not the
contract.

## The shape

- **v0.x**: internal milestones. Each one ends with something that can be
  run and checked against WinAPE. No public releases, but test releases
  for a wider circle of testers (the first is v0.5.1).
- **v1.0.0**: first public release. The sample library plays, and the
  emulator launches cleanly from LaunchBox on Windows and Linux.
- **Later**: unscheduled ideas, listed at the end.

The sample software in `_example-software` (local only, not in git) is
the test set. Each milestone's "done when" names the samples that prove it.

## Milestone 0: foundations

Nothing for a player to see. It sets up the project so every later
milestone builds and tests on both platforms from day one.

- **Repository.** Git, private on GitHub (`sgillon/CPCRaku`), MIT
  licence, and a `.gitignore` whose first rule keeps every `_`-prefixed
  file and folder out of git.
- **Solution layout.**
  - `src/CPCRaku.Core`: the machine. Pure .NET, no SDL.
  - `src/CPCRaku`: the SDL3 front end.
  - `tests/CPCRaku.Tests`: xUnit tests.
  - `external/Z80Core`: the CPU, as a git submodule. An empty
    `external/Directory.Build.props` keeps CPCRaku's build settings off
    the submodule.
- **ROMs.** The five system ROMs and Amstrad's permission statement in
  `roms/`, copied next to the program at build and publish time. A
  catalogue identifies each ROM by SHA-1, and later chooses the firmware
  trap addresses. `CPCRaku --about` shows the copyright notice and checks
  the files.
- **SDL trial.** `CPCRaku --sdl-test`, a permanent diagnostic: the 27
  CPC colours with a moving marker, a tone (F1 or gamepad A), the typed
  characters (the emulator maps keys by character, so this shows exactly
  what it will receive), and gamepad state in the title bar.
- **CI.** GitHub Actions on every push, for Windows x64 and Linux x64:
  build, test, the ROM check, an SDL smoke test using SDL's dummy video
  and audio drivers, and a self-contained publish uploaded as a build
  artifact.
- **Reference notes.** [`docs/developer/system-overview.md`](developer/system-overview.md):
  clocks, memory map, RAM configurations, I/O decoding, the gate array,
  PPI, video addressing and interrupts. The detailed notes for each chip
  are written as the milestone that needs them starts, from the manuals
  and schematics in `_technical-docs`, so they're checked against the
  code that uses them.

**Done when** CI passes on both platforms and the SDL trial runs on each.

**Progress (2026-11-22):** done, apart from gamepads on Linux.
- Done: CI passes on Windows x64 and Linux x64. That covers the build, 20
  tests, the ROM check, the SDL smoke test and a self-contained publish.
- Done: `--sdl-test` checked with a real window on Windows.
- Done: checked by hand on Ubuntu 26.04 under WSLg. The build, all tests
  (screenshots identical to Windows), `--sdl-test` with its window and tone,
  and the emulator's window and keyboard all work. It needs
  `dotnet-sdk-10.0` and `libpulse0` (for sound); `libdecor-0-0` gives the
  window a title bar under Wayland.
- Waiting: gamepads on Linux. WSL has no USB input devices, so this waits
  for a check on real Linux hardware.

## v0.1: boot to BASIC

The 6128 in a window, at the `Ready` prompt, with typing.

- **Memory.** The 128K, the RAM configurations, lower and upper ROM
  paging, and writes always going to RAM.
- **CPU timing.** The CPC's stretched instruction timing on top of
  Z80Core, and interrupt acknowledge through
  `HandleInterruptIfPending()`. If either reads badly from the host side,
  a small additive Z80Core change is allowed (in its own repository, with
  MZRaku's regression suite run against it).
- **Gate array.** Pens, the hardware colour numbers, modes 0 to 3, ROM
  enables, the interrupt counter, and mode changes at the next line.
- **CRTC.** Registers R0 to R17, drawn one character (1 µs) at a time, so
  mid-frame changes work. One CRTC type for now.
- **PPI and keyboard.** The full matrix, typing by character with SHIFT
  added or masked, and the keys that have no character.
- **Frame and window.** The visible area settled, scaled up in whole
  steps with aspect correction.
- **Headless mode.** `--headless --frames=N --screenshot=<png>`, and a
  regression suite of approved screenshots, as in MZRaku and APVSRaku.

**Done when** the 6128 boots to `Ready` and typed BASIC programs run,
matching WinAPE's screen.

**Progress (2026-11-22):** done. The picture matches WinAPE's framing and
colours.
- Done: both models boot to `Ready`. BASIC typed in the window runs (checked
  by hand), and so does BASIC typed by `--type`.
- Done: the memory, the CPU timing (T-states rounded up to whole
  microseconds), the interrupt, the gate array, the CRTC (type 0, per
  character), the PPI and keyboard, and the AY registers.
- Done: no Z80Core change was needed.
- Done: the frame is 768 × 270, one row per line, shown and saved with the
  rows doubled (768 × 540). Its framing matches WinAPE's screenshot of the
  6128 boot screen.
- Done: `--headless`, `--screenshot`, `--type` and `--type-at`.
- Done: 70 tests. They include:
  - tables checked against the ROMs (keyboard, colours, CRTC)
  - frame timing, 300 interrupts a second, and the RAM configurations
  - eight approved screenshots: both boot screens, modes 0, 1 and 2, and two
    colour charts
  - comparisons with WinAPE screenshots, kept locally in `_reference`. The
    boot screen's framing matches, and all 27 colours match exactly.
- Done: a CI step boots the emulator in its window on SDL's dummy drivers.
- Done: chip notes [gate-array.md](developer/gate-array.md),
  [crtc-6845.md](developer/crtc-6845.md),
  [ppi-8255.md](developer/ppi-8255.md) and
  [keyboard.md](developer/keyboard.md).
- Done: WinAPE's colour levels (see
  [gate-array.md](developer/gate-array.md#colour-levels)).
- Done: the window and keyboard checked by hand on Linux (WSLg).
- Simplified for later: exact instruction timings, other CRTC types, and
  aspect correction beyond doubling the rows. Typing runs at 4 frames a
  character, so v0.3's autostart needs it faster.

## v0.2: disk

- DSK and extended DSK parsing, keeping everything extended DSK can
  describe.
- The µPD765A with two drives: all commands, with the result codes
  protections depend on.
- The AY-3-8912, resampled to 48 kHz.

**Done when** `CAT` and `RUN"GHOST` typed by hand play Ghostbusters with
sound. Mission Genocide and Switchblade, loaded by hand, also become the
first video checks against WinAPE.

**Progress (2026-11-22):** done.
- Done: DSK and extended DSK, keeping odd IDs and sizes, recorded errors,
  weak sectors and unformatted tracks. See
  [dsk-format.md](developer/dsk-format.md).
- Done: the µPD765A with two drives: every command, with the result codes
  for missing sectors, wrong cylinders, deleted data, CRC errors and the
  CPC's "end of cylinder". See [fdc-765.md](developer/fdc-765.md).
- Done: the AY-3-8912 at 1 MHz (tone, noise, envelope), in stereo as the
  CPC's socket wires it, at 48 kHz. The window paces itself by the sound
  card. See [ay-3-8912.md](developer/ay-3-8912.md).
- Done: `CPCRaku image.dsk` boots with the disk in drive A.
  `--headless --wav=FILE` records the sound.
- Done: `CAT` and `RUN"GHOST` (typed by `--type`) load Ghostbusters, and it
  plays its music. A local test checks this.
- Done: 113 tests, including the controller's result codes, every envelope
  shape, and `CAT` and `RUN` from a disk built in memory.
- Done: checked by hand in the window: `CAT` and `RUN"GHOST` typed, the
  game plays with its music and sampled speech, at the right speed.
- Done: Mission Genocide and Switchblade, unzipped and loaded by hand,
  match WinAPE's graphics and sound (checked by eye and ear).
- Simplified for later: disk timing (bytes are ready at once, seeks are
  instant) and a mono mix option.

## v0.3: the proof of concept

- Autostart: the rules from the feasibility document, the typed command
  at full speed, and a blank screen until the game starts.
- Joysticks on gamepads.
- `.zip` support for single images.

**Done when** `CPCRaku "Ghostbusters (1985)(Activision).dsk"` goes
straight into the game.

**Progress (2026-11-22):** done.
- Done: the AMSDOS directory, skipping junk entries. See
  [amsdos-directory.md](developer/amsdos-directory.md).
- Done: the autostart rules, which pick the expected program on all 23
  example disk titles. `--run=FILE|cpm|none` overrides them.
- Done: the command is typed once the firmware is waiting at `Ready`
  (found from its own jumpblock), behind a black screen at full speed. The
  screen appears when the software changes the display, waits for a key,
  or has left the disk idle for 3 seconds. See
  [autostart.md](developer/autostart.md).
- Done: in headless runs, Ghostbusters, Elite, Switchblade and Mission
  Genocide start by themselves, and both CP/M disks boot through `|CPM`.
- Done: the first two gamepads are joysticks 0 and 1.
- Done: `.zip` files holding a disk image (the first, if there are
  several).
- Done: 162 tests, including the rules, the directory's junk handling,
  autostart in a running machine, and (locally) all 23 titles' choices.
- Done: checked by hand in the window: games go straight into the game,
  with no typing seen.
- Done: joystick 0 checked by hand with a USB Competition Pro replica.
- Low priority: checking joystick 1's bit order. The CPC has one joystick
  port, and a second stick had to daisy-chain through the first (which few
  sticks supported), so few games use it.

## v0.4: the file layer

The file store with the current-disk rules (shared and disk-specific
files, the repeated-open rule), the AMSDOS traps, `.m3u` playlists with
`#CPCRAKU:` settings, multi-image `.zip` files, and saves to `saves\`.

**Done when:**
- the Gauntlet disk multiload runs with no disk access delays
- all 23 disk titles autostart correctly
- Killed Until Dead and Pirates run across both sides with no swapping
- Elite, Laser Squad and Lords of Midnight save and reload games through
  `saves\`

**Progress (2026-11-23):** done. Every check above passed by hand, and
so did Pirates' save disk. Game profiles (below) now hold what's particular
to a game.
- Done: the file store, holding every readable file from every disk. It
  covers shared and disk-specific files, the current disk, the extension
  order, the repeated-open rule and saves first. See
  [file-layer.md](developer/file-layer.md).
- Done: traps on the AMSDOS jumpblock entries, found by their `RST 3` into
  ROM 7, so no ROM byte changes. Files load from any disk with no disk
  access, and protected BASIC is unscrambled. Drive B, wildcards and `CAT`
  go to AMSDOS. `--traps=off` turns the traps off.
- Done: saves go to `saves\<name>\` next to CPCRaku, with headers as AMSDOS
  writes them, and are read back at the next start. `OPENOUT"d"` with
  nothing written saves nothing.
- Done: several images on the command line; `.zip` files with several
  disks, or their own `.m3u`; `.m3u` playlists with `#CPCRAKU:run=` and
  `#CPCRAKU:model=`.
- Done: a Z80Core fault. An interrupt that ended a `HALT` skipped the next
  byte. That broke The Lords of Midnight's loader ("Syntax error in 10")
  and Rolling Thunder's title palette. Both now match WinAPE.
- Done: in headless runs, all 23 titles reach their own screens. Loads are
  near-instant: Ghostbusters starts at frame 123 rather than 208.
- Done: 255 tests, including the store's rules, the traps in a running
  machine (load, `RUN` of ASCII and protected BASIC, save and reload, a
  missing file, a save disk), saving written disks, playlists and zips,
  profiles, and the `HALT` fix.
- Done: checked by hand. Gauntlet's levels load instantly. Killed Until
  Dead moves past its story screen on fire and changes disk by itself.
  Elite saves to `saves\` and loads back.
- Done: the disk-identity rule. Pirates asks "INSERT GAME DISK SIDE 2 THEN
  PRESS TRIGGER" and reads ID.BIN, which holds 1 or 2. It took two presses
  (the repeated-open rule). Now a small file that differs between disks,
  opened just after the player pressed something, comes from the next disk.
  (Later moved into profiles, as `next disk on any press`: see below.)
- Done: the gamepad's A button is fire 2. A one-button joystick's button is
  wired there, and Pirates and Killed Until Dead read only fire 2.
- Done: sector writes are kept. Laser Squad and The Lords of Midnight save
  by writing sectors with their own disk code, so nothing reached
  `saves\`. A written disk is now saved whole in `saves\<name>\disks\` and
  used in place of the original from then on. In a headless run, Lords of
  Midnight saved game 05 and loaded it back in a new run.
- Note: Lords of Midnight asks for a two-digit game number (00 to 19) and
  waits for the second digit, which looked like a freeze. Its yes key is G
  and its no key is J.
- Done: `--log-files` prints each file opened or saved, and each disk
  change.
- Done: checked by hand. Laser Squad and Lords of Midnight save and load
  back through `saves\<name>\disks\`. Pirates changes to side 2 and plays
  on.
- Done: Pirates' freeze after side 2. The open trap wrote the file's
  header into the caller's 2K buffer. Pirates passes the screen (&C000) or
  its BASIC variables (&0985) as that buffer, because it reads files whole,
  so the screen was garbled and BASIC crashed after SHIPS.SPR. The header
  now goes where AMSDOS keeps it, in its workspace (&A755 for reading,
  &A79F for writing), and the buffer is left alone. In a headless run
  (with the opening duel patched out of PICK.BAS in memory) the game now
  loads TOWN.BAS from side 2 and reaches Port Royale.
- Done: checked by hand. Pirates' save disk. Pirates keeps saved games on
  a disk of their own, which it marks with an ID.BIN holding 3. It writes
  that file when the player picks "INITIALISE DISK", then asks for the save
  disk by name before each save or load. It gets a blank save disk after
  its own, kept in `saves\<name>\disks\` once written to. AMSDOS writes to
  the save disk itself, so `|ERA` and `CAT` work there too.
- Done: game profiles. What's particular to a game is now kept out of the
  emulation. The core decides which disk is in through one hook
  (`IDiskChooser`), with only the rules that are safe for every game. A new
  project, CPCRaku.Profiles, reads .ini profiles from `profiles\` and
  `profiles\user\` (which wins). It matches them by the files on the
  disks, not the image names, and puts the profile's rules in front.
  Pirates' profile gives it a save disk and lists the prompts it prints
  ("GAME SAVE DISK", "A FORMATTED DISK", "SIDE 1", "SIDE 2"). A
  self-documenting template, `--files` (each file's checksum, for
  `[Match]`) and `--profile=FILE|none` go with it. See
  [profiles.md](developer/profiles.md).
- Done: checked by hand. Disk changes for games with their own disk code.
  The Pawn reads side 2 (sectors &71 to &79) itself, and draws its "insert
  side 2" prompt itself, so neither the traps nor `[Prompts]` saw anything.
  The disk controller now asks the disk choosers before each sector read
  or write, saying whether it's a directory read. With `next disk on any
  press`, a press and then a directory read puts in the next disk. The
  Pawn's profile (shipped) changes to side 2 on one key, and the game
  saves and restores through `saves\`.
- Not done (later, if games need them): swapping disks by sector ID for
  loaders that bypass AMSDOS (now under Later). (Disk hotkeys came in v0.6.)

## v0.5: tape and the 464

CDT pulse playback with the full common block set, motor control, warp,
the cassette traps (including CAS READ with sync bytes), the shared tape
position, side changes and rewinds, and the 464 and 464 + DDI-1 models.

**Done when:**
- Football Manager, Karnov (both sides) and A.P.B. load instantly
- the custom-loader tapes load without intervention: Gauntlet,
  Deflektor, Blood Brothers, the three Ocean Speedlock tapes, Booty,
  Elite, and both sides of Laser Squad

**Progress (2026-11-24):** most of it. See
[tapes.md](developer/tapes.md).
- Done: the CDT parser (every block type the samples use, plus loops and
  signal level), the tape deck on PPI port B bit 7 and the motor relay,
  `.cdt` files in zips and playlists, autostart (`|TAPE` then `RUN"` on
  the 6128, `RUN"` on the 464, with "Press PLAY then any key" answered by
  the machine), warp in the window while the motor runs, a motor with
  20 ms of inertia, and the next tape or side going in when one ends with
  the motor on.
- Done: the instant trap on the firmware's record reader (behind CAS
  READ, so `RUN"`, `LOAD` and headerless loaders all use it), with any
  sync byte, turning the tape over when a side runs out. It also skips
  the firmware's 2 second motor start when the next record is instant.
  Football Manager loads completely by frame 183 (3.7 seconds after power
  on), and A.P.B., both sides, by frame 138.
- Done: exact CPC instruction times (`CpcTiming`) in place of T-states
  rounded up.
- Done: every first side among the 16 sample tapes loads, the custom
  loaders from the signal (headless runs and screenshots): Gauntlet,
  Deflektor, Blood Brothers, Batman, Cobra Stallone, Head Over Heels,
  Booty, Elite, Karnov, A.P.B. and Laser Squad. Karnov changes to side B
  after its "turn tape over" prompt and loads level 1.
- Fixed on the way: pauses. The last pulse before a pause must still end
  with an edge. Without it, the last bit of every block before a pause
  read wrong, which failed Booty's checksums and stopped all three
  Speedlock loaders.
- Checked by hand (2026-11-24): Football Manager, Batman (its loading
  screen as expected) and Karnov. That check found three problems, all
  fixed:
  - Gauntlet reset to BASIC. Its loader runs code left on the stack by
    loading with the tape messages on, so tapes start with `RUN"` now,
    not `RUN"!`.
  - A.P.B. stopped at "turn tape over". The deck didn't report the end of
    a tape the instant trap had wound to its end.
  - Laser Squad missed scenario 1. Its menus pulse the motor bit, which
    crept the tape on.
- Done: the second sides. Gauntlet reaches level 1, A.P.B. its title
  screen, Karnov level 1, and Laser Squad loads scenario 1 from side A
  and scenario 5 from side B.
- Checked by hand: A.P.B. and Laser Squad. That found that Gauntlet never
  loaded its level from side B. It turns the motor on as it asks for
  side 2, then waits for SPACE, by which time side B had played past its
  first block. Now a side that goes in by itself waits until the CPC reads
  the tape with interrupts off.
- Checked by hand: Gauntlet loads its level from side B.
- Done: the 464 + DDI-1 (`--model=464ddi1`): the 464 with AMSDOS and the
  6128's disk controller, but 64K. A plain 464 given a disk gets one.
  Tapes on it start with `|TAPE`, as on the 6128. Headless runs of ten
  sample disks: nine reach their title screens, and Gauntlet's disk says
  "128K only", as it should. Pirates needs a 6128 too. Football Manager
  and both sides of A.P.B. load from tape.
- Done: noticing software on a 464 that needs a 6128 (see
  [system-overview.md](developer/system-overview.md#software-that-needs-a-6128)).
  A call to a 6128-only firmware routine is a sure sign; switching in the
  extra memory is a hint. Pirates is caught by the first, and Gauntlet's
  disk and Switchblade by the second. When it's sure, the game starts
  again on the 6128 by itself; when it's a hint, a notice in the window
  says the game may need a 6128. No sample tape (all 464 games) sets
  either off. Notices are the start of the clearer messages.
- Checked by hand: the 464 + DDI-1, and the 6128 restart and notices.
- To do: rewinds, if a game needs one. None of the samples has.
- Tests: 340.

## v0.5.1: the test release

A build to hand to testers, to find what doesn't work across many more
games than the samples. Decided 2026-11-25: it needs to feel finished
enough to use, and to make a bug report easy to write. Controls (global
and per-game key and gamepad mapping) wait: the defaults work well.

- Done: a log of every run in a window, in `logs` next to CPCRaku (the
  newest 10 kept): the version and commit, the OS, the command line, and
  everything printed, each line timed from the start. Crashes go in it
  with their stack traces, and the error box says where it is. If the
  folder can't be written to, the user's local application data folder
  is used.
- Done: the version (0.5.1-experimental) in the window title and `--version`.
- Done: disk and tape lights in the top right corner, while one is in use
  and for 4 seconds after one goes in, saying which ("Disk 2/3", "Tape
  1/2", "Save disk"). Each stays lit for at least 0.3 seconds of the
  player's time, so even an instant load shows.
- Done: status lines in the top left with `--verbose` only (they could
  clutter the screen): disks and tapes going in, files loading (from disk
  or tape) and saving, a file the software asked for that no disk has.
- Done: notices for when something can't work: a tape that runs out while
  the software is still reading it (with interrupts off, for 2 seconds),
  a save that fails, and a disk where autostart couldn't tell what to run.
  No sample tape sets off the first when given all its sides; A.P.B. with
  only side A does, as it asks for side B.
- Done: hotkeys. F8 dumps the machine's state to a folder in `dumps`
  (`state.txt` with the registers, chips, disk, tape, the code at PC and
  the stack; the RAM; the 64K as the CPU sees it; the picture; the log so
  far). F9 pauses, F10 starts the software again from the beginning (on
  the same model), and F12 saves a screenshot in `screenshots`.
- Done: `tools\package.ps1` makes self-contained single-file builds for
  Windows (zip) and Linux (tar.gz, made in WSL so the program stays
  executable), with the ROMs, profiles, README, licence and the testers'
  guide, [testing.md](testing.md).
- Done: a guide to writing a game profile for players,
  [making-a-profile.md](making-a-profile.md), shipped as `PROFILES.md`.
- Checked: both packages unpack and run (the version, the ROM check, a
  headless run of Ghostbusters, and on Linux a window on SDL's dummy
  driver, in WSL).
- Checked by hand: the Linux build in a window under WSLg, as on Windows.
- Released 2026-11-25 as v0.5.1-experimental, a GitHub pre-release with
  both archives.
- Tests: 352.

## v0.5.2: the second test release

What testing 0.5.1 brought, and what going public needs (2026-12-04):

- Page Down and Page Up change disks and tape sides by hand, for the
  changes CPCRaku doesn't see (see v0.6).
- Plain joysticks are CPC joysticks, such as a USB Competition Pro in its
  PC mode. Each controller is logged as it connects.
- Autostart runs a hidden `DISC` or `DISK` (The Shadows of Sergoth), and
  Sergoth's profile ships.
- A bug-report form on GitHub, which the testing guide points to. The list
  of games tested ships as `GAMES.md`.
- The log leaves the user's name out of its paths, and a build with
  changes not yet committed says so in its version.
- Tests: 361.

## v0.6: protection and swapping

Complete (2026-12-26), released for testing as 0.6.0-experimental.
Protected disks and CP/M titles boot, the disk changes CPCRaku couldn't
see are made by the read-again rule or by hand, files saved to tape are
kept, and the picture holds through CRTC tricks such as Pinball Dreams'.
Also scanlines, an icon, and each controller's buttons in `settings.ini`.

The plan began with a sector-ID swap rule and "the protected-disk edge
cases". Neither was needed: the read-again rule made the disk changes the
games needed (Pinball Dreams' two disks have the same sector IDs, so
swapping by ID couldn't have told them apart), and every protected game
tried so far plays. Swapping by sector ID moves to Later, for when a game
needs it. `|CPM` boot was done earlier.

- Done: **saving to tape** (2026-12-26). A tape save used to be lost
  without a word. Now the record writer under CAS WRITE is trapped, as
  the reader is, and each file the firmware saves is kept as a CDT of its
  own in `saves\<game>\tape\`, at the firmware's speed so other emulators
  load it too. When the software opens a file by a name that was saved,
  the saved copy is read ahead of the tape's own. "Press REC and PLAY" is
  answered for the player, and the motor's start wait skipped. A game
  with its own tape save routine gets a notice saying the save can't be
  kept. It works with no tape in, for disk games that save to tape
  (Footballer of the Year's disk version). Tested from BASIC on the 464
  and the 6128 (`|TAPE`): a program and a three-block binary file saved,
  then loaded at the next start. Games that save with a copy of a
  well-known routine are kept too (2026-12-26): a copy of the firmware's
  CAS WRITE moved into RAM (Elite), or the ZX Spectrum ROM's SA-BYTES
  converted for the CPC (Footballer of the Year). They're found by their
  instructions, and each save is kept as a block, found again by the
  registers the game loads it with. Elite's commander and Footballer of
  the Year's save both go round, headless and by hand (the user checked
  them, with Football Manager and Level 9's Silicon Dreams). See
  [tapes.md](developer/tapes.md#saving-to-tape).
- Done: **changing disks and tapes by hand** (2026-12-03, the user's
  idea and keys). However hard we try, not every game's changes can be
  seen. Page Down puts in the next game disk, or the next tape side,
  rewound, and Page Up the one before. It stops at the first and last
  (the save disk is left out, as the game asks for that). A status line
  always says what happened, and the light shows which is in. The disk
  the player puts in stays for the game's next look at drive A: neither
  a key press nor a check made again moves it on, so the automatic rules
  don't undo it. Only a file that isn't on it still puts in the disk that
  has it. These keys aren't CPC keys. They're kept apart from the F-key
  hotkeys because they work the emulated machine, not the host. Ctrl and
  the cursor keys were considered, but both are CPC keys that games use.
  A gamepad button combination for this comes with the controls work.
- Done: **plain joysticks** (2026-12-04). The user's USB Competition Pro
  stopped working: it picks a mode when plugged in, and only its Android
  mode is a gamepad SDL knows ("STK-7024X"). In its PC mode it's a
  joystick SDL has no mapping for, which CPCRaku ignored. Now any joystick
  that can steer and fire is a CPC joystick, and the log names each
  controller as it connects.
- Done: **each controller's buttons** (the user's request, 2026-12-26).
  The user's Competition Pro connects as either of two devices, and its
  buttons came out in different places in each. Now `settings.ini` next
  to CPCRaku can set the fire buttons, and Back and Start, for each
  controller: a `[Controller 0079:181C]` section, named by the USB IDs
  (or by the name in the log), with the controller's own button numbers.
  They're looked up as each controller connects, so a joystick that comes
  back as the other device gets that one's buttons. `settings.example.ini`
  ships, explaining it, so a new version never overwrites anyone's
  `settings.ini`. `--sdl-test` shows the IDs and button numbers. This is
  the start of `settings.ini` (planned for v1.0.0); per-game controls and
  key mapping are still to come.
- Done: **Pinball Dreams (2019, BG Games)** (the user's testing,
  2026-12-03; works since 2026-12-25).
  - Done: **the picture rolled once a table had loaded** (2026-12-25,
    checked by the user). The table is a split screen of three CRTC
    frames, rebuilt every frame from the interrupts. After each VSYNC the
    game writes R4, R9, R5 and R7 at set moments, and uses R0 for a run of
    4 µs lines. Restarted from the issue's state dump and traced, the
    frames came out 7 lines too long. So the game's "after VSYNC" writes
    landed before the frame ended. R7 moved away before VSYNC came, the
    interrupts lost their anchor, and the picture rolled. Two things were
    wrong, both now as the CRTC Compendium measured them:
    - Port writes reached the chips at the start of the instruction. Now
      `OUT (C),r` lands in its 3rd microsecond, and so on.
    - The CRTC compared at the end of each line. On type 0, the frame's
      last line is settled as the line starts, and a line's last character
      as it starts. The vertical adjust and VSYNC follow the measured
      rules too.

    Headless, from the dump, VSYNC now comes every 19,968 µs (±2) and the
    table is steady. See [crtc-6845.md](developer/crtc-6845.md).
  - Done: **its disk change** (2026-12-05): it now changes to disk 2 by
    itself, with the read-again rule (the user's testing). Before, it was
    done by hand with Page Down: it never changed by itself, even with
    `next disk on any press`, so the user removed its profile. Only `DISC.BIN` loads through AMSDOS.
    Everything after that comes through the game's own disk code, and disk
    2 has no AMSDOS files. Both disks have the same layout: tracks 0 and 1
    have IDs &C1 to &C9, and tracks 2 to 39 have 10 sectors (IDs 1 to 10,
    staggered). So swapping by sector ID can't tell them apart; the read-again
    rule, below, does it.
  - Reported as [issue #1](https://github.com/sgillon/CPCRaku/issues/1),
    the first through the bug-report form.
- Done: **the read-again rule** (2026-12-05), for Summer Games, World
  Games and California Games: see the progress note below and
  [file-layer.md](developer/file-layer.md). Pinball Dreams now changes
  disks by itself with it too.
- Done: **California Games: BMX doesn't start after the disk change**
  (the user's testing, 2026-12-05; found 2026-12-26). Not CPCRaku's
  fault: the disk image is damaged. Each event is 8 tracks read with READ
  TRACK and unpacked to &2300 (BMX: disk 2, tracks 23 to 16). CPCRaku
  loads them byte for byte, but in this copy of disk 2, track 23's sector
  &B6 is wrong from about byte 226 and marks no error. BMX's code stops
  partway through a routine there, graphics follow, and its first call
  into them crashes. The user found that WinAPE does the same. Skating
  and Flying Disk, also on disk 2, start. With another copy of the game,
  BMX runs in CPCRaku (the user checked). Lesson: try a game in another
  emulator before tracing it.
- Done: **an icon** (the user's idea, 2026-12-04; the user's design,
  2026-12-25): unimportant, but it makes CPCRaku feel more real. The
  picture is `assets/icon_logo.jpg`, and `assets/build-icon.ps1` makes the
  icons from it, as MZRaku's does. The rounded square is cut from its white
  background with transparent corners. The name can't be read below about
  100 pixels, so sizes of 64 and under show the emblem alone.
  `CPCRaku.ico` (16 to 256 pixels) is the Windows program's icon
  (`<ApplicationIcon>`, for Explorer, the taskbar and LaunchBox), and SDL
  gives it to the window too. On Linux the window gets
  `window-icon.raw` (128 pixels, the emblem) through `SDL_SetWindowIcon`.
  It's original: no Amstrad logo or name. Checked by hand on Windows, and
  under WSLg, where it shows in the taskbar. WSLg draws the window's frame
  itself and puts no icon in it.
- Done: **scanlines** (brought forward from v1.0.0, 2026-12-04; built
  2026-12-26): optional darker lines between the CPC's lines, to break up
  the picture in full screen as a monitor would. The picture already
  doubles each line, so every second row is darkened rather than black
  (to about 60%), keeping the picture bright. Off by default;
  `--scanlines` turns them on (`--scanlines=off` overrides a playlist),
  and a playlist can set them with `#CPCRAKU:scanlines`. A see-through
  strip drawn over the picture does it, so screenshots and dumps stay
  without them, as the CPC made the picture. They join the window size in
  `settings.ini` in v1.0.0.

**Done when** the two CP/M titles, Robocop, Rolling Thunder, Super Cauldron
and Prehistorik 2 boot, Summer Games changes disks by itself, and a file
saved to tape (from BASIC, and from a game that saves through the
firmware) is there to load at the next start.

**Progress (2026-12-04, the user's testing):** some of this already works.
Robocop and Rolling Thunder, both protected, play through the emulated
disk controller, as do Super Cauldron and both CP/M titles: Gauntlet's
CP/M version and The Hitchhiker's Guide to the Galaxy (Infocom released
their games on the CPC only for CP/M, which made them run on the PCW
too). So does Prehistorik 2. On a 6128 it offers enhanced 6128 and 6128+
versions; the 6128+ one crashes, as expected without the Plus range (see
Later). Every game named above now boots. Still to go: Summer Games' disk
change, and tape saving.

**Progress (2026-12-05):** Summer Games changes disks by itself. The
other Epyx sports games were added to see whether they're built the same
way. Summer Games, World Games and California Games (all coded by Choice)
check the disk by reading a block header whose name they compare with
one in their code. The name they want can't be seen from outside, but a
wrong disk brings a prompt, and the same check again after the player's
press. A new standard rule, the read-again rule, puts in the other disk
then (see [file-layer.md](developer/file-layer.md)). Summer Games checks
again straight after the press. World Games and California Games go back
to their menu, so the player picks the event again. California Games'
BMX still didn't start after the change. That turned out to be a damaged
disk image (2026-12-26, above). Winter Games already changed disks
through its files, and Summer Games 2 now starts by itself
(`SUMMER2.BIN` matches the image's name with the middle left out).

**Progress (2026-12-26):** files saved to tape through the firmware are
kept, and load at the next start: from BASIC on both models, in the
tests. Checked by hand since: Football Manager saves through the
firmware, and Elite and Footballer of the Year through their own copies of
tape routines (all three load their saves at the next start).

Packaged as 0.6.0-experimental (2026-12-26), in two forms for each
system, as MZRaku is: a small one (about 2 MB zipped) that needs the .NET
10 runtime installed, and a `-standalone` one (about 34 MB) with the
runtime inside. Tests: 402.

## v0.6.1: what testing 0.6.0 finds

- Done: **Barry McGuigan's Boxing: the boxers' heads flickered**
  ([issue #2](https://github.com/sgillon/CPCRaku/issues/2), the user's
  testing, 2026-12-27). The game waits for the frame flyback, then about
  10 ms later erases its boxers, just behind the beam, and redraws them
  after the beam has passed. CPCRaku ran it too fast, so the erase got
  ahead of the beam and the top of each head showed the crowd. The cause
  was in Z80Core: `LD r,(HL)` and `LD (HL),r` took 4 T-states instead of
  7 (1 µs instead of 2 on a CPC), and most IX and IY instructions were
  charged their prefix twice. All 1,000-odd opcodes now match the
  documented Z80 times, and the CPC times match the CRTC Compendium's
  table. See [system-overview.md](developer/system-overview.md).
- Done: **Countdown to Doom crashed after its introduction** (the user's
  testing, 2026-12-30). It reads its headerless COUNTDWN.DYN with
  CAS IN CHAR, carrying on past soft ends of file (&1A) to the hard end,
  as AMSDOS allows. CPCRaku's file layer didn't move past the &1A, so the
  game read &1A for ever, over the firmware's memory. The crashed game
  then ran into CAS WRITE again and again, and each call was kept as a
  tape save. Held in reserve (the user's decision): ignoring CAS WRITE
  with no file open for writing, if more games crash into it.

## v0.7: save states

The user's idea (2026-12-27): save the whole machine and carry on later,
so any game can be saved, whether or not it saves itself. The F8 dump
already records most of the machine, but only enough to look at; a save
state must hold everything, exactly, so the game carries on as if it had
never stopped.

- **One quick slot per game** (decided 2026-12-27). F5 saves, F6 loads.
  States go in `saves\<game>\states\`, with a status line for each
  save and load. More slots, perhaps with an on-screen selector, can come
  later. Each state keeps a screenshot, for that selector.
- **Carry on where you left off** (decided 2026-12-27). Quitting saves
  the game's state by itself, apart from the quick slot. Starting the same
  game again offers to carry on from it, or start afresh. How it asks, and
  whether a playlist or option can make it carry on without asking, to
  decide when it's built.
- **What a state holds:** the CPU (with its interrupt state, and whether
  it's just after `EI` or in `HALT`), all the RAM, the memory and ROM
  selection, the gate array (inks, mode, interrupt counter), the CRTC's
  registers and its place in the frame, the PPI, the AY's registers and
  counters, the disk controller and drives, the tape and its position,
  and CPCRaku's own state: which disk and tape side are in, the file
  layer's open files, the tape traps' place in a read, and the disk-change
  rules' progress. Disks the game has written to go in the state too, so
  loading puts them back as they were.
- **Its own format**, versioned, so a state from an older CPCRaku is
  refused with a notice rather than loaded wrongly. Writing the standard
  `.sna` format too, for other emulators and bug reports, is optional.
- **Tests:** run a game, save, run 100 frames; load, run the same 100
  frames: the pictures and the sound must be the same. A part of the
  machine left out of the state shows up as a difference.
- **A first step:** reloading F8 dumps, for debugging (done by hand for
  issues #1 and #2). **Done (2026-12-31):** the state format, with every
  part of the machine in it (docs/developer/save-states.md); each F8 dump
  holds `machine.state`, and `--state=FILE` carries on from it, on the
  state's model. Round-trip tests (`SaveStateTests`) for a BASIC program
  with sound, typing, a disk read mid-sector, a disk being written, the
  file layer and a tape playing; Ghostbusters and Bruce Lee (a 464 state)
  checked through the app. `CpcMachine.Disks` now holds the game's disks
  with the file layer off too, ready for `--real-drives`.
- **The quick slot: done (2026-12-31).** F5 saves `saves\<game>\states\quick.state`
  (with `quick.png`; the old state stays until the new one is written),
  F6 loads it, each with a status line; F5 waits until the autostart is
  over, and F6 starts the state's model if need be. Loading puts disks
  back as they were in the state, the game's own saves on them included
  (the user's decision, 2026-12-31: exact and safe); files saved through
  the file layer stay as they are.
- **Carry on where you left off: done (2027-01-02).** Quitting saves
  `resume.state` (not while the game is starting, nor while the offer is
  still up, so a quick look keeps the last one). The next start shows
  "Carry on where you left off? F6 (or Start on a pad): yes" over the
  picture for 5 seconds, counting down, while the game starts afresh
  behind it (the user's choice, 2027-01-02). Off unless turned on (the
  user's decision, 2027-01-02: for the games they choose, as F5 is always
  there): `--resume` or `#CPCRAKU:resume` for a game, or `resume = ask` in
  settings.ini's `[General]` for every game; `auto` carries on without
  asking.
- A gamepad button combination for saving and loading comes with the
  controls work.

### Test programs as a regression suite

Added to v0.7 by the user (2026-12-29). Kevin Thacker's Acid Tests (the
usual yardstick for CPC emulators) and Patrik Rak's z80test run in CPCRaku
as they are, headless. The automatic tests print each result (`name-PASS`,
`got 7E expected 00 - FAIL`) through the firmware's TXT OUTPUT (&BB5A),
and wait for a key at the start and every 25 lines.

- **A harness** in the test project: load the disk, start the program,
  trap &BB5A to read the results as text, answer the key waits, and stop
  at "Done".
- **Patrik Rak's z80test** (MIT licence) goes in the repo with its
  licence and runs on CI: every instruction's results against a real Z80
  (z80doc ran 6 minutes of CPC time in 8 seconds).
- **The Acid Tests** stay local in `_example-software` and are run
  unmodified (their licence allows passing them on only unchanged); the
  tests skip when they are absent, as the game tests do. Sets worth
  running: z80tests cpu and inout, cpc/cpctest, psg, ppi, crtc crtctest
  and crtcstatus, and some of disc fdc_*. Not relevant: Plus, Aleste,
  KC Compact, add-on devices, cartridges, snapshots.
- **A list of known fails**, each marked "won't emulate" or "to look
  at" (the PPI's mode 2 fails already; CPC software doesn't use it). A
  run fails only when a test that passed starts failing. Today's fails
  sorted in a developer doc.
- **Save states checked with them:** save in the middle of a test run,
  load, and the results must be the same.
- The visual tests (most of crtc_r*, keyboard, colours) could become
  reference screenshots once checked by eye against WinAPE: optional.

### `--real-drives`: a fallback for games the shortcuts trouble

Added to v0.7 by the user (2026-12-30), after Countdown to Doom: running
it with the real AMSDOS and the emulated disk controller showed the fault
was in CPCRaku's file layer. Today's `--traps=off` does this, but isn't
yet a fallback a player can rely on.

- **Named `--real-drives`** (the user's choice), with `--traps=off` kept
  as another name for it. The help text and docs say what it means:
  files load through the emulated disk drive and the tape signal, as on
  a real CPC; slower, and without the automatic disk changes.
- **Disks changed by hand:** Page Down and Page Up put the next or
  previous disk straight into the emulated drive A, as a player would.
  Today they go through the file layer, so they do nothing with it off.
- **In a playlist:** `#CPCRAKU:real-drives`, so a LaunchBox entry can
  fall back for one game (an option before a profile).
- **Documented:** README and testing.md, as a step to try when a game
  fails (and to mention in a bug report); the log says when it's on.
  Tape saves are lost with it (nothing records the tape signal); disk
  saves are kept as usual.

**Done when** a game can be run from a playlist with `real-drives`
(checked with Countdown to Doom's 0.6.0 fault put back), a two-disk game
can be changed by hand with it on, and the docs describe it; and when a
game with no save of its own (one from the sample set)
can be saved with F5 and loaded with F6, and carried on after quitting
and starting it again, in a window, with the round-trip tests passing;
and the test-program harness runs z80test on CI and the Acid sets locally
against the known-fails list.

## v1.0.0: first public release

- The whole sample library passes.
- Launches cleanly from LaunchBox on Windows and Linux.
- `settings.ini` documented.
- Release packaging as in the sibling projects.
- Display options, from testing in LaunchBox (2026-12-03):
  - A choice of window size, 1x, 2x or 3x, easier to find than today's
    `--display=N` (in `settings.ini`, and documented). Full screen keeps
    filling the screen, as now (decided 2026-12-03).
  - Scanlines came forward to v0.6 (2026-12-04). They move into
    `settings.ini` here, with the window size.

## Later

- Swapping disks by sector ID, for loaders that bypass AMSDOS (planned
  for v0.4, then v0.6): when a game needs it. The read-again rule has
  made every disk change needed so far.
- Per-game shims: custom-loader acceleration (Speedlock first: three
  samples already), swap hints, key profiles.
- CRTC type selection, and demo-level video accuracy.
- The 664 and the Plus range.
