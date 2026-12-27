using CPCRaku.Core;

namespace CPCRaku.Tests;

/// <summary>Instruction times on the CPC, in microseconds.</summary>
public class TimingTests
{
    [Theory]
    [InlineData(new byte[] { 0x00 }, 4, 1)]              // NOP
    [InlineData(new byte[] { 0x3E, 0 }, 7, 2)]           // LD A,n
    [InlineData(new byte[] { 0xC5 }, 11, 4)]             // PUSH BC
    [InlineData(new byte[] { 0xC1 }, 10, 3)]             // POP BC
    [InlineData(new byte[] { 0xFF }, 11, 4)]             // RST &38
    [InlineData(new byte[] { 0xC9 }, 10, 3)]             // RET
    [InlineData(new byte[] { 0xC8 }, 11, 4)]             // RET Z, taken
    [InlineData(new byte[] { 0xC8 }, 5, 2)]              // RET Z, not taken
    [InlineData(new byte[] { 0x10, 0 }, 13, 4)]          // DJNZ, taken
    [InlineData(new byte[] { 0x10, 0 }, 8, 3)]           // DJNZ, not taken
    [InlineData(new byte[] { 0x18, 0 }, 12, 3)]          // JR
    [InlineData(new byte[] { 0x20, 0 }, 7, 2)]           // JR NZ, not taken
    [InlineData(new byte[] { 0xCD, 0, 0 }, 17, 5)]       // CALL
    [InlineData(new byte[] { 0xE3 }, 19, 6)]             // EX (SP),HL
    [InlineData(new byte[] { 0x22, 0, 0 }, 16, 5)]       // LD (nn),HL
    [InlineData(new byte[] { 0x32, 0, 0 }, 13, 4)]       // LD (nn),A
    [InlineData(new byte[] { 0xDB, 0 }, 11, 3)]          // IN A,(n)
    [InlineData(new byte[] { 0x34 }, 11, 3)]             // INC (HL)
    [InlineData(new byte[] { 0x09 }, 11, 3)]             // ADD HL,BC
    [InlineData(new byte[] { 0xED, 0x78 }, 12, 4)]       // IN A,(C)
    [InlineData(new byte[] { 0xED, 0x49 }, 12, 4)]       // OUT (C),C
    [InlineData(new byte[] { 0xED, 0x43, 0, 0 }, 20, 6)] // LD (nn),BC
    [InlineData(new byte[] { 0xED, 0xA0 }, 16, 5)]       // LDI
    [InlineData(new byte[] { 0xED, 0xA1 }, 16, 4)]       // CPI
    [InlineData(new byte[] { 0xED, 0xB0 }, 21, 6)]       // LDIR, repeating
    [InlineData(new byte[] { 0xED, 0xB0 }, 16, 5)]       // LDIR, done
    [InlineData(new byte[] { 0xED, 0xA3 }, 16, 5)]       // OUTI
    [InlineData(new byte[] { 0xED, 0x5F }, 9, 3)]        // LD A,R
    [InlineData(new byte[] { 0xED, 0x52 }, 15, 4)]       // SBC HL,DE
    [InlineData(new byte[] { 0xDD, 0xE5 }, 15, 5)]       // PUSH IX
    [InlineData(new byte[] { 0xDD, 0xE1 }, 14, 4)]       // POP IX
    [InlineData(new byte[] { 0xDD, 0xE3 }, 23, 7)]       // EX (SP),IX
    [InlineData(new byte[] { 0xDD, 0x2A, 0, 0 }, 20, 6)] // LD IX,(nn)
    [InlineData(new byte[] { 0xDD, 0x7E, 0 }, 19, 5)]    // LD A,(IX+d)
    [InlineData(new byte[] { 0xDD, 0x36, 0, 0 }, 19, 6)] // LD (IX+d),n
    [InlineData(new byte[] { 0xDD, 0x34, 0 }, 23, 6)]    // INC (IX+d)
    [InlineData(new byte[] { 0xDD, 0x7C }, 8, 2)]        // LD A,IXH
    [InlineData(new byte[] { 0xDD, 0xCB, 0, 0x46 }, 20, 6)] // BIT 0,(IX+d)
    [InlineData(new byte[] { 0xDD, 0xCB, 0, 0xC6 }, 23, 7)] // SET 0,(IX+d)
    [InlineData(new byte[] { 0xCB, 0x46 }, 12, 3)]       // BIT 0,(HL)
    [InlineData(new byte[] { 0xCB, 0xC6 }, 15, 4)]       // SET 0,(HL)
    public void Instructions_take_their_CPC_time(byte[] bytes, int tStates, int microseconds)
    {
        byte At(int i) => i < bytes.Length ? bytes[i] : (byte)0;
        Assert.Equal(microseconds, CpcTiming.Microseconds(At(0), At(1), At(3), tStates));
    }

    /// <summary>
    /// The same, run on the emulated CPU, so the T-states it reports count
    /// too: the times are the Amstrad CPC CRTC Compendium's (chapter 26),
    /// measured on real CPCs. Barry McGuigan's Boxing (issue #2) redraws its
    /// boxers just behind the beam, and ran ahead of it while LD r,(HL) took
    /// 1 µs here instead of 2.
    /// </summary>
    [Theory]
    [InlineData(new byte[] { 0x7E }, 2)]                   // LD A,(HL)
    [InlineData(new byte[] { 0x4E }, 2)]                   // LD C,(HL)
    [InlineData(new byte[] { 0x77 }, 2)]                   // LD (HL),A
    [InlineData(new byte[] { 0x36, 0 }, 3)]                // LD (HL),n
    [InlineData(new byte[] { 0x86 }, 2)]                   // ADD A,(HL)
    [InlineData(new byte[] { 0x34 }, 3)]                   // INC (HL)
    [InlineData(new byte[] { 0x0A }, 2)]                   // LD A,(BC)
    [InlineData(new byte[] { 0x12 }, 2)]                   // LD (DE),A
    [InlineData(new byte[] { 0x1B }, 2)]                   // DEC DE
    [InlineData(new byte[] { 0xE3 }, 6)]                   // EX (SP),HL
    [InlineData(new byte[] { 0xF9 }, 2)]                   // LD SP,HL
    [InlineData(new byte[] { 0xE9 }, 1)]                   // JP (HL)
    [InlineData(new byte[] { 0xDD, 0x7E, 5 }, 5)]          // LD A,(IX+d)
    [InlineData(new byte[] { 0xDD, 0x77, 5 }, 5)]          // LD (IX+d),A
    [InlineData(new byte[] { 0xDD, 0x36, 5, 0 }, 6)]       // LD (IX+d),n
    [InlineData(new byte[] { 0xDD, 0x86, 5 }, 5)]          // ADD A,(IX+d)
    [InlineData(new byte[] { 0xDD, 0x34, 5 }, 6)]          // INC (IX+d)
    [InlineData(new byte[] { 0xDD, 0x35, 5 }, 6)]          // DEC (IX+d)
    [InlineData(new byte[] { 0xDD, 0x21, 0, 0 }, 4)]       // LD IX,nn
    [InlineData(new byte[] { 0xDD, 0x22, 0, 0x90 }, 6)]    // LD (nn),IX
    [InlineData(new byte[] { 0xDD, 0x2A, 0, 0x90 }, 6)]    // LD IX,(nn)
    [InlineData(new byte[] { 0xDD, 0x23 }, 3)]             // INC IX
    [InlineData(new byte[] { 0xDD, 0x09 }, 4)]             // ADD IX,BC
    [InlineData(new byte[] { 0xDD, 0xE5 }, 5)]             // PUSH IX
    [InlineData(new byte[] { 0xDD, 0xE1 }, 4)]             // POP IX
    [InlineData(new byte[] { 0xDD, 0xE3 }, 7)]             // EX (SP),IX
    [InlineData(new byte[] { 0xDD, 0xE9 }, 2)]             // JP (IX)
    [InlineData(new byte[] { 0xDD, 0xF9 }, 3)]             // LD SP,IX
    [InlineData(new byte[] { 0xDD, 0x26, 0 }, 3)]          // LD IXH,n
    [InlineData(new byte[] { 0xDD, 0x60 }, 2)]             // LD IXH,B
    [InlineData(new byte[] { 0xDD, 0xCB, 5, 0x46 }, 6)]    // BIT 0,(IX+d)
    [InlineData(new byte[] { 0xDD, 0xCB, 5, 0xC6 }, 7)]    // SET 0,(IX+d)
    [InlineData(new byte[] { 0xFD, 0x7E, 5 }, 5)]          // LD A,(IY+d)
    [InlineData(new byte[] { 0xFD, 0x34, 5 }, 6)]          // INC (IY+d)
    [InlineData(new byte[] { 0xFD, 0xE1 }, 4)]             // POP IY
    public void Instructions_run_on_the_CPU_take_their_CPC_time(byte[] bytes, int microseconds)
    {
        var machine = TestMachines.Create();
        machine.Memory.SetRomEnables(lower: false, upper: false);
        for (int i = 0; i < bytes.Length; i++) machine.Memory.Write((ushort)(0x4000 + i), bytes[i]);
        var cpu = machine.Cpu;
        cpu.PC = 0x4000;
        cpu.SP = 0x8000;
        cpu.HL = cpu.IX = cpu.IY = 0x9000;
        cpu.IFF1 = cpu.IFF2 = false;

        Assert.Equal(microseconds, machine.Step());
    }
}
