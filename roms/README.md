# System ROMs

The Amstrad CPC system ROMs, distributed unaltered with CPCRaku.

| File | What it is |
|---|---|
| `OS_6128.ROM` | CPC 6128 firmware (OS 3.0), the lower ROM |
| `BASIC_1.1.ROM` | Locomotive BASIC 1.1, upper ROM 0 on the 6128 |
| `AMSDOS_0.5.ROM` | AMSDOS 0.5, upper ROM 7 (6128, and the 464's DDI-1 disk interface) |
| `OS_464.ROM` | CPC 464 firmware (OS 1.0), the lower ROM |
| `BASIC_1.0.ROM` | Locomotive BASIC 1.0, upper ROM 0 on the 464 |

CPCRaku never changes these files. Anything it intercepts, such as the
firmware's file routines, is handled while the emulator runs. `CPCRaku
--about` checks each file against its known SHA-1.

## Copyright

The CPC system ROMs are copyright Amstrad plc and Locomotive Software Ltd.

Amstrad have kindly given their permission for the redistribution of their
copyrighted material but retain that copyright.

See `amstrad-rom-permissions.txt` for Amstrad's statement (Cliff Lawson,
1999). As it requires, the copyright messages in the ROMs are unaltered, and
no charge is made for them.
