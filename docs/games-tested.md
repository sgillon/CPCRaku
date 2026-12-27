# Games tested

This is a list of all of the games tested so far with CPCRaku, as of
0.6.0-experimental.

| Game | Publisher | Format | Sides¹ | Model² | Works?³ | Saves?⁴ | Profile⁵ | Note |
|---|---|---|---|---|---|---|---|---|
| A.P.B. | Domark | Tape | 2 | ANY | Yes | N/A | | |
| Arkanoid | Imagine | Disk | 1 | ANY | Yes | N/A | | |
| Batman | Ocean | Tape | 1 | ANY | Yes | N/A | | |
| Blood Brothers | Gremlin Graphics | Tape | 1 | ANY | Yes | N/A | | |
| Booty | Firebird | Tape | 1 | ANY | Yes | N/A | | |
| Bruce Lee | US Gold | Disk | 1 | ANY | Yes | N/A | | |
| California Games | US Gold | Disk | 2 | ? | Yes | ? | | Changes to disk 2 by itself when it asks for side B. Some copies of disk 2 are damaged (track 23, sector &B6): BMX crashes on them, in WinAPE too. Another copy plays every event. |
| Cobra | Ocean | Tape | 1 | ANY | Yes | N/A | | |
| Deflektor | Gremlin Graphics | Tape | 1 | ANY | Yes | N/A | | |
| Elite | Firebird | Disk | 1 | ANY | Yes | Y | | |
| Elite | Firebird | Tape | 1 | ANY | Yes | Y | | Saves its commander with its own copy of the firmware's tape routines: kept, and loaded again from the Access Menu. |
| Firelord | Hewson Consultants | Disk | 1 | ANY | Yes* | N/A | | *The [cr Mickey] version goes to a blank screen after loading: its loader has a timing race that instant loading loses (the menu is drawn in black). Use the original. |
| Football Manager | Addictive Games | Disk | 1 | ANY | Yes | Y | | |
| Football Manager | Addictive Games | Tape | 1 | ANY | Yes | Y | | |
| Footballer of the Year | Gremlin Graphics | Disk | 1 | ANY | Yes | Y | | The disk version saves to tape, with the Spectrum ROM's routine converted for the CPC: kept as a tape save. |
| Formula One | CRL | Disk | 1 | ANY | Yes | ? | | |
| Gauntlet | US Gold | Disk | 1 | 6128 | Yes | N/A | | |
| Gauntlet (CP/M version) | US Gold | Disk | 1 | ANY | Yes | N/A | | |
| Gauntlet | US Gold | Tape | 2 | ANY | Yes | N/A | | |
| Geoff Capes Strongman | Martech | Disk | 1 | ANY | Yes | N/A | | Use '--run=geoff' on the command line to start correctly|
| Ghostbusters | Activision | Disk | 1 | ANY | Yes | N/A | | |
| Head Over Heels | Ocean | Tape | 1 | ANY | Yes | N/A | | |
| The Hitchhiker's Guide to the Galaxy | Infocom | Disk | 1 | ANY | Yes | Y | | |
| Ikari Warriors | Elite | Disk | 1 | ANY | Yes | N/A | | |
| Karnov | Electric Dreams | Tape | 2 | ANY | Yes | N/A | | |
| Killed Until Dead | US Gold | Disk | 2 | ANY | Yes | ? | | |
| Konami's Ping Pong | Imagine | Disk | 1 | ANY | Yes | N/A | | |
| Laser Squad | Blade Software | Disk | 1 | ANY | Yes | Y | | |
| Laser Squad | Blade Software | Tape | 2 | ANY | Yes | N | | Saving to tape comes in v0.6. |
| The Lords of Midnight | Beyond Software | Disk | 1 | ANY | Yes | Y | | Yes is G and no is J. Game numbers have two digits (00 to 19). |
| Mission Genocide | Rotovision | Disk | 1 | ANY | Starts | N/A | | |
| The Pawn | Rainbird | Disk | 2 | ANY | Yes | Y | Pawn, The.ini | |
| Pinball Dreams | BG Games | Disk | 2 | 6128 | Yes | N/A | | |
| Pirates! | Microprose | Disk | 2 | 6128 | Yes | Y | Pirates.ini | |
| Platoon | Ocean | Disk | 1 | 6128 | Yes | N/A | | |
| Prehistorik 2 | Titus | Disk | 1 | ANY | Yes | N/A | | On a 6128 it offers enhanced 6128 and 6128+ versions. Choose the 6128 one: the 6128+ version crashes, as CPCRaku doesn't emulate the Plus range. |
| Road Runner | US Gold | Disk | 1 | ANY | Starts | N/A | | |
| Robocop | Ocean | Disk | 1 | ANY | Yes | N/A | | |
| Rolling Thunder | US Gold | Disk | 1 | ANY | Yes | N/A | | |
| Shadow Dancer | US Gold | Disk | 1 | ANY | Yes | N/A | | |
| The Shadows of Sergoth | Christophe Petit/Kukulcan | Disk | 2 | 6128 | Yes | Y | Shadows of Sergoth, The.ini | |
| Silicon Dreams | Rainbird | Disk | 1 | ANY | Yes | Y | | Shorter (64k) and extended (128k) variants of all 3 games tested. |
| Silicon Dreams | Rainbird | Tape | 6 | ANY | Yes | Y | | Shorter (64k) and extended (128k) variants of all 3 games tested. |
| Soccer Boss | Alternative Software | Disk | 1 | ANY | Yes | Y | | |
| Summer Games | US Gold | Disk | 2 | ANY | Yes | N/A | | When it asks for disk 2, press fire: CPCRaku changes the disk. |
| Summer Games 2 | US Gold | Disk | 2 | ? | Yes | ? | | |
| Super Cauldron | Titus | Disk | 1 | ANY | Yes | N/A | | Runs on CPC464, but can use the extra memory on CPC6128 if present |
| Switchblade | Gremlin Graphics | Disk | 1 | ANY | Yes | N/A | | Runs without music on CPC464 |
| Way of the Exploding Fist | Melbourne House | Disk | 1 | 464 | Yes | N/A | | Use '--model=464' option|
| Winter Games | US Gold | Disk | 2 | ? | Yes | ? | | |
| World Championship Boxing Manager | Goliath Games | Disk | 1 | ANY | Yes | Y | | |
| World Games | US Gold | Disk | 2 | ? | Yes | ? | | When it asks for disk 2, press fire, then pick the event again: CPCRaku changes the disk then. |
| Yes, Prime Minister | Mosaic Publishing | Disk | 2 | ANY | Yes | N/A | | |

¹ The number of disk or tape sides the game comes on.

² The CPC the game needs: 464, 6128 or ANY. A ? means it's not certain
yet. Asked for a 464, CPCRaku starts some games that need a 6128 again on
one (Pirates), and says when others may need one (Gauntlet's disk).

³ Yes: works as expected. Starts: reaches its title screen, but hasn't
been played yet. Partly: see the note. No: doesn't work yet.

⁴ Y: saving works. N: the game saves, but CPCRaku can't keep the save
yet. N/A: the game doesn't save. ?: not tried.

⁵ If a custom profile to enable a game to handle disk/tape swapping 
or saving correctly is within the CPCRaku repository, the filename 
is listed here. Most games work without a custom profile.