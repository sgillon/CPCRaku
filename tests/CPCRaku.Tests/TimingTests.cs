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
}
