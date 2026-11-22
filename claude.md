# Project outline
In a similar way to sibling projects:

MZRaku - D:\Development\VSCode projects\MZ700Emul
APVSRaku - D:\Development\VSCode projects\APVSRaku

I would like to investigate the feasibility of producing an emulator in a similar vein for the Amstrad CPC home computer.

This would again be focused on ease-of-use when loading games via a launcher such as Launchbox, or from the command line, rather than strict hardware emulation accuracy, and target Windows and Linux environments.

The emulator would:

1. Accept specification of a disk or tape image from the command-line
1. Identify the file to load from the disk or tape, or allow this also to be specified at the command-line (or alternatively detect/allow to be specified that a disk is in the CP/M format)
1. Load the detected/specified file into memory without any in-emulation user input
1. Load any other files (i.e. for multiload or extra program data) into host system memory
1. Intercept any calls for other files and use them from the host system memory
1. If multiple disks or tapes are specified, also load all contents into the host system memory to enable files to be used seamlessly

One of the aims would be to create a seamless experience for using CPC software (primarily games), obviating the need for disk-swapping or tape handling. 

It is appreciated that this may need system ROM changes in order to intercept calls to disk/tape controls. Any such changes should be traeted as realtime patches at program startup, rather than updateing the standard system ROM files themselves.

Amstrad and Locomotive SOftware have given permission for the system ROMs to be distributed with emulators provided that the correct wording is included in such emulators. Details provided in amstrad-rom-permissions-txt.

Please ask any questions necessary to clarify the scope and intent of the project, and to be able to assess feasibility of the undertaking.
