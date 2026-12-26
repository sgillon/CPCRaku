namespace CPCRaku.Core.Files;

/// <summary>The kinds of tape routine software copies into its own memory.</summary>
public enum TapeRoutineKind : byte
{
    None,

    /// <summary>A copy of the firmware's CAS READ: sync byte in <c>A</c>, <c>DE</c> bytes to <c>HL</c>.</summary>
    FirmwareRead,

    /// <summary>A copy of the firmware's CAS WRITE: sync byte in <c>A</c>, <c>DE</c> bytes from <c>HL</c>.</summary>
    FirmwareWrite,

    /// <summary>The ZX Spectrum ROM's LD-BYTES, converted: flag byte in <c>A</c>, <c>DE</c> bytes to <c>IX</c>, carry set to load (clear to verify).</summary>
    SpectrumLoad,

    /// <summary>The ZX Spectrum ROM's SA-BYTES, converted: flag byte in <c>A</c>, <c>DE</c> bytes from <c>IX</c>.</summary>
    SpectrumSave,
}

/// <summary>A tape routine found in memory.</summary>
/// <param name="Entry">Where the trap goes: where the routine takes its registers.</param>
/// <param name="FoundAt">Where its pattern was matched, to check it again.</param>
/// <param name="End">For a Spectrum load: where the routine carries on once every byte has been read.</param>
/// <param name="Pushed">For a Spectrum load: an address the routine pushes before reading (its way out), or -1.</param>
public readonly record struct TapeRoutine(TapeRoutineKind Kind, ushort Entry, ushort FoundAt, ushort End = 0, int Pushed = -1);

/// <summary>
/// Finds copies of well-known tape routines in memory: the CPC firmware's
/// record reader and writer, moved into RAM, and the ZX Spectrum ROM's load
/// and save routines, converted for the CPC.
/// </summary>
/// <remarks>
/// <para>Software that saves to tape without the firmware rarely invents its
/// own way. Elite copies the firmware's CAS WRITE and CAS READ into its own
/// memory (so they survive it overwriting the firmware's), and conversions of
/// Spectrum games such as Footballer of the Year bring the Spectrum ROM's
/// SA-BYTES and LD-BYTES with them. A moved copy has different addresses but
/// the same instructions, and is called the same way, so it's matched by its
/// instructions with the addresses left out, and trapped as the firmware's own
/// routines are. See docs/developer/tapes.md.</para>
/// </remarks>
public static class TapeRoutines
{
    private const int Any = -1;

    // The firmware's CAS WRITE (&283F in OS 1.0): CALL setup; PUSH AF; CALL write record;
    // LD HL,…; CALL C,…; CALL C,…; JR finish.
    private static readonly int[] FirmwareWrite = Pattern("CD ?? ?? F5 CD ?? ?? 21 ?? ?? DC ?? ?? DC ?? ?? 18");

    // CAS READ (&2836): CALL setup; PUSH AF; LD HL,handler; then either JR to the
    // reading, or the reading itself: PUSH HL; CALL read record; POP HL; CALL C,….
    private static readonly int[] FirmwareRead = Pattern("CD ?? ?? F5 21 ?? ??");
    private static readonly int[] FirmwareReading = Pattern("E5 CD ?? ?? E1 DC");

    // The setup both call (&2873): LD (sync),A; DEC DE; INC E; PUSH HL; PUSH DE.
    private static readonly int[] FirmwareSetup = Pattern("32 ?? ?? 1B 1C E5 D5");

    // The record writer (&2964): CALL …; LD HL,&0801; CALL …; RET NC; OR A; CALL ….
    private static readonly int[] FirmwareRecordWriter = Pattern("CD ?? ?? 21 01 08 CD ?? ?? D0 B7 CD");

    // CAS READ's byte handler (&28B8), which stores each byte: CALL read byte; RET NC;
    // LD (IX+0),A; INC IX; DEC D; DEC E; JR NZ. (CAS CHECK's compares it instead.)
    private static readonly int[] FirmwareReadHandler = Pattern("CD ?? ?? D0 DD 77 00 DD 23 15 1D 20");

    // SA-BYTES (&04C2 in the Spectrum ROM): LD HL,&1F80; BIT 7,A; JR Z,+3; LD HL,&0C98;
    // EX AF,AF'; INC DE; DEC IX.
    private static readonly int[] SpectrumSave = Pattern("21 80 1F CB 7F 28 03 21 98 0C 08 13 DD 2B");

    // LD-BYTES' byte loop (LD-8-BITS): LD B,&B2; LD L,1; CALL LD-EDGE-2; RET NC; LD A,&CB;
    // CP B; RL L; LD B,&B0; JP NC,…. Unchanged by conversions, as its timing is what reads the bits.
    private static readonly int[] SpectrumByteLoop = Pattern("06 B2 2E 01 CD ?? ?? D0 3E CB B8 CB 15 06 B0 D2");

    // LD-BYTES starts INC D; EX AF,AF'; DEC D, and its loop ends LD A,D; OR E; JR NZ.
    private static readonly int[] SpectrumLoadStart = Pattern("14 08 15");
    private static readonly int[] SpectrumLoopEnd = Pattern("7A B3 20");

    /// <summary>How far before its byte loop LD-BYTES may start (the Spectrum's is 110 bytes).</summary>
    private const int LoadStartRange = 200;

    /// <summary>How far after the byte loop's start its end may be (the Spectrum's is 21 bytes).</summary>
    private const int LoopEndRange = 48;

    /// <summary>Every tape routine in the 64K that <paramref name="read"/> gives.</summary>
    public static List<TapeRoutine> FindAll(Func<int, byte> read)
    {
        var found = new List<TapeRoutine>();
        for (int at = 0; at < 0x10000; at++)
        {
            byte first = read(at);
            if (first is not (0xCD or 0x21 or 0x06)) continue;
            if (Match(read, at) is { } routine) found.Add(routine);
        }
        return found;
    }

    /// <summary>The routine whose pattern starts at <paramref name="at"/>, or null.</summary>
    public static TapeRoutine? Match(Func<int, byte> memory, int at)
    {
        byte read(int address) => memory(address & 0xFFFF);
        ushort here = (ushort)at;
        switch (read(at))
        {
            case 0xCD when Is(read, at, FirmwareWrite)
                           && Is(read, Word(read, at + 1), FirmwareSetup)
                           && Is(read, Word(read, at + 5), FirmwareRecordWriter):
                return new(TapeRoutineKind.FirmwareWrite, here, here);

            case 0xCD when Is(read, at, FirmwareRead)
                           && Is(read, Word(read, at + 1), FirmwareSetup)
                           && Is(read, Word(read, at + 5), FirmwareReadHandler):
                int reading = read(at + 7) == 0x18 ? at + 9 + (sbyte)read(at + 8) : at + 7;
                return Is(read, reading, FirmwareReading) ? new(TapeRoutineKind.FirmwareRead, here, here) : null;

            case 0x21 when Is(read, at, SpectrumSave):
                return new(TapeRoutineKind.SpectrumSave, here, here);

            case 0x06 when Is(read, at, SpectrumByteLoop):
                int start = -1, end = -1, pushed = -1;
                for (int s = at - 3; s >= at - LoadStartRange; s--)
                    if (Is(read, s, SpectrumLoadStart)) { start = s; break; }
                for (int e = at + SpectrumByteLoop.Length; e < at + LoopEndRange; e++)
                    if (Is(read, e, SpectrumLoopEnd)) { end = e + 4; break; }
                if (start < 0 || end < 0) return null;
                // The Spectrum's pushes its way out (LD HL,SA/LD-RET; PUSH HL) before reading.
                for (int p = start + 3; p + 3 < at; p++)
                    if (read(p) == 0x21 && read(p + 3) == 0xE5) { pushed = Word(read, p + 1); break; }
                return new(TapeRoutineKind.SpectrumLoad, (ushort)start, here, (ushort)end, pushed);

            default:
                return null;
        }
    }

    private static int Word(Func<int, byte> read, int at) => read(at & 0xFFFF) | read((at + 1) & 0xFFFF) << 8;

    private static bool Is(Func<int, byte> read, int at, int[] pattern)
    {
        for (int i = 0; i < pattern.Length; i++)
            if (pattern[i] != Any && read((at + i) & 0xFFFF) != pattern[i]) return false;
        return true;
    }

    private static int[] Pattern(string text) =>
        [.. text.Split(' ').Select(b => b == "??" ? Any : Convert.ToInt32(b, 16))];
}
