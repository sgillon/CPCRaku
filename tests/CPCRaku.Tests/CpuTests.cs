using Z80Core;

namespace CPCRaku.Tests;

/// <summary>Checks of the Z80 core where CPC software found a fault.</summary>
public class CpuTests
{
    private sealed class FlatMemory : IMemory
    {
        public readonly byte[] Bytes = new byte[0x10000];
        public byte Read(ushort address) => Bytes[address];
        public void Write(ushort address, byte value) => Bytes[address] = value;
    }

    private sealed class NoIo : IIoBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    /// <summary>
    /// An interrupt ends a HALT and returns to the instruction after it. The
    /// core used to skip a byte as well, which broke The Lords of Midnight's
    /// loader: seven HALTs then <c>LD C,7</c> ran as four HALTs and <c>RLCA</c>.
    /// </summary>
    [Fact]
    public void An_interrupt_returns_to_the_instruction_after_HALT()
    {
        var memory = new FlatMemory();
        byte[] program = [0xFB, 0x76, 0x76, 0x3E, 0x42, 0x18, 0xFE];   // EI; HALT; HALT; LD A,&42; JR $
        program.CopyTo(memory.Bytes, 0);
        memory.Bytes[0x38] = 0xFB;   // EI
        memory.Bytes[0x39] = 0xC9;   // RET
        var cpu = new Z80Cpu { Mem = memory, Io = new NoIo() };
        cpu.Reset();
        cpu.IM = 1;
        cpu.SP = 0x8000;

        cpu.Step();   // EI
        cpu.Step();   // HALT
        Assert.True(cpu.Halted);
        for (int i = 0; i < 5; i++) cpu.Step();

        var returnedTo = new List<int>();
        for (int i = 0; i < 2; i++)
        {
            cpu.RequestInterrupt();
            cpu.Step();                // into the handler
            cpu.Step();                // EI
            cpu.Step();                // RET
            returnedTo.Add(cpu.PC);
            cpu.Step();                // the second HALT, then LD A,&42
        }

        Assert.Equal([0x0002, 0x0003], returnedTo);
        Assert.Equal(0x42, cpu.A);
    }
}
