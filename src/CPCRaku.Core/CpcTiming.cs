namespace CPCRaku.Core;

/// <summary>
/// How long each Z80 instruction takes on a CPC, in microseconds (often
/// called NOPs, since a NOP takes one).
/// </summary>
/// <remarks>
/// <para>The gate array holds the Z80 with WAIT so that every memory access
/// starts on a microsecond (4 T-state) boundary, and every I/O access one
/// T-state before one. Each instruction then ends on a boundary. Working
/// that through each instruction's machine cycles gives the T-states rounded
/// up to a multiple of 4 for most instructions, and a little more for the
/// ones below, where a memory access lands just after a boundary.</para>
/// <para>Getting these right matters to tape loaders, which time the gaps
/// between edges by counting round a loop of <c>IN A,(C)</c> (4 µs, not 3).
/// See docs/developer/system-overview.md.</para>
/// </remarks>
public static class CpcTiming
{
    /// <summary>The microseconds taken by the instruction starting with these bytes.</summary>
    /// <param name="op">The first byte.</param>
    /// <param name="op2">The second (after a prefix, the opcode).</param>
    /// <param name="op4">The fourth (after DD CB d or FD CB d, the opcode).</param>
    /// <param name="tStates">The T-states the Z80 took, which tell a branch taken from one not.</param>
    public static int Microseconds(byte op, byte op2, byte op4, int tStates) => op switch
    {
        0xDD or 0xFD => Indexed(op2, op4, tStates),
        0xED => Extended(op2, tStates),
        _ => Main(op, tStates),
    };

    /// <summary>
    /// The microseconds of an instruction that pass before its port access
    /// takes effect: the devices see an OUT, and an IN reads them, after this
    /// many of the instruction's microseconds. 0 for an instruction without one.
    /// </summary>
    /// <remarks>
    /// The microsecond each access falls in, as measured on real CPCs with
    /// the CRTC types that have a gate array (the Amstrad CPC CRTC
    /// Compendium, 4.4.3): <c>OUT (C),r</c> in its 3rd, <c>OUT (n),A</c> and
    /// <c>IN A,(n)</c> in their 3rd, <c>IN r,(C)</c> in its 4th, <c>INI</c>
    /// and <c>IND</c> in their 4th, and <c>OUTI</c> and <c>OUTD</c> in their
    /// 5th. Raster effects depend on it to the microsecond: Pinball Dreams'
    /// split screen counts on the CRTC seeing an R0 write in the very
    /// character its line ends on.
    /// </remarks>
    /// <param name="op">The first byte.</param>
    /// <param name="op2">The second (after ED, the opcode).</param>
    public static int IoMicroseconds(byte op, byte op2) => op switch
    {
        0xD3 or 0xDB => 3,                                      // OUT (n),A and IN A,(n)
        0xED when op2 is >= 0x40 and < 0x80 && (op2 & 7) == 0 => 4,   // IN r,(C)
        0xED when op2 is >= 0x40 and < 0x80 && (op2 & 7) == 1 => 3,   // OUT (C),r
        0xED when op2 is 0xA2 or 0xAA or 0xB2 or 0xBA => 4,     // INI, IND and repeats
        0xED when op2 is 0xA3 or 0xAB or 0xB3 or 0xBB => 5,     // OUTI, OUTD and repeats
        _ => 0,
    };

    private static int Rounded(int tStates) => (tStates + 3) >> 2;

    private static int Main(byte op, int tStates)
    {
        if ((op & 0xCF) == 0xC5) return 4;                     // PUSH rr
        if ((op & 0xC7) == 0xC7) return 4;                     // RST n
        if ((op & 0xC7) == 0xC0 && tStates == 11) return 4;    // RET cc, taken
        return op switch
        {
            0x10 when tStates == 8 => 3,                       // DJNZ, not taken
            0xE3 => 6,                                         // EX (SP),HL
            0x22 or 0x2A => 5,                                 // LD (nn),HL and LD HL,(nn)
            _ => Rounded(tStates),
        };
    }

    private static int Indexed(byte op, byte op4, int tStates)
    {
        if (op == 0xCB) return (op4 & 0xC0) == 0x40 ? 6 : 7;   // BIT n,(IX+d); the others write back
        if (op == 0x36) return 6;                              // LD (IX+d),n
        bool displaced = op is 0x34 or 0x35 ||
                         (op != 0x76 && ((op & 0xC7) == 0x46 || (op & 0xF8) == 0x70)) ||
                         (op & 0xC7) == 0x86;
        if (displaced || op is 0xDD or 0xFD or 0xED) return Rounded(tStates);
        // IX or IY in place of HL: the prefix adds its own fetch.
        return 1 + Main(op, tStates - 4);
    }

    private static int Extended(byte op, int tStates)
    {
        if (op is >= 0x40 and < 0x80)
        {
            switch (op & 7)
            {
                case 0 or 1: return 4;                         // IN r,(C) and OUT (C),r
                case 3: return 6;                              // LD (nn),rr and LD rr,(nn)
            }
        }
        return op switch
        {
            0xA0 or 0xA8 or 0xA2 or 0xAA or 0xA3 or 0xAB => 5, // LDI, LDD, INI, IND, OUTI, OUTD
            0xB0 or 0xB8 or 0xB2 or 0xBA or 0xB3 or 0xBB => tStates > 16 ? 6 : 5,   // the repeats
            _ => Rounded(tStates),
        };
    }
}
