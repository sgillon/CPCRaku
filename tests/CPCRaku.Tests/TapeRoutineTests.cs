using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;
using Z80Core;

namespace CPCRaku.Tests;

/// <summary>
/// Copies of tape routines in a game's own memory: finding them, keeping
/// the saves made through them, and answering the loads.
/// </summary>
public sealed class TapeRoutineTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cpcraku-routines-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("OS_464.ROM", 0x2836, 0x283F)]
    [InlineData("OS_6128.ROM", 0x29A6, 0x29AF)]
    public void The_patterns_match_the_firmwares_own_routines(string rom, int read, int write)
    {
        var bytes = TestMachines.Rom(rom);
        var found = TapeRoutines.FindAll(a => a < 0x4000 ? bytes[a] : (byte)0);
        Assert.Contains(new TapeRoutine(TapeRoutineKind.FirmwareRead, (ushort)read, (ushort)read), found);
        Assert.Contains(new TapeRoutine(TapeRoutineKind.FirmwareWrite, (ushort)write, (ushort)write), found);
        Assert.Equal(2, found.Count);   // CAS CHECK has the same shape as CAS READ, but not its byte handler
    }

    // A moved copy of the firmware's CAS WRITE and CAS READ, as Elite has: the same
    // instructions at other addresses. Only the parts the patterns look at.
    private static readonly (ushort At, byte[] Code)[] FirmwareCopy =
    [
        (0x4200, [0xCD, 0x50, 0x42, 0xF5, 0xCD, 0x60, 0x42, 0x21, 0, 0, 0xDC, 0, 0, 0xDC, 0, 0, 0x18, 0]),   // CAS WRITE
        (0x4300, [0xCD, 0x50, 0x42, 0xF5, 0x21, 0x70, 0x42, 0xE5, 0xCD, 0, 0, 0xE1, 0xDC, 0, 0]),             // CAS READ
        (0x4250, [0x32, 0, 0, 0x1B, 0x1C, 0xE5, 0xD5]),                                                       // the setup
        (0x4260, [0xCD, 0, 0, 0x21, 0x01, 0x08, 0xCD, 0, 0, 0xD0, 0xB7, 0xCD]),                               // the record writer
        (0x4270, [0xCD, 0, 0, 0xD0, 0xDD, 0x77, 0x00, 0xDD, 0x23, 0x15, 0x1D, 0x20]),                         // the byte handler
    ];

    // The Spectrum ROM's SA-BYTES and LD-BYTES as a conversion has them: LD-BYTES'
    // start, its byte loop, the loop's end, then LD A,H; CP 1; RET.
    private static readonly (ushort At, byte[] Code)[] SpectrumCopy =
    [
        (0x4400, [0x21, 0x80, 0x1F, 0xCB, 0x7F, 0x28, 0x03, 0x21, 0x98, 0x0C, 0x08, 0x13, 0xDD, 0x2B, 0xC9]),
        (0x4500, [0x14, 0x08, 0x15]),
        (0x4520, [0x06, 0xB2, 0x2E, 0x01, 0xCD, 0, 0, 0xD0, 0x3E, 0xCB, 0xB8, 0xCB, 0x15, 0x06, 0xB0, 0xD2, 0x22, 0x45,
                  0x7A, 0xB3, 0x20, 0xEA, 0x7C, 0xFE, 0x01, 0xC9]),
    ];

    private CpcMachine Machine((ushort At, byte[] Code)[] code, CdtImage? tape = null)
    {
        var machine = TestMachines.Create(CpcModel.Cpc464);
        machine.Cassette.Saves = new TapeSaves(_folder);
        machine.RunTo(TestMachines.BootFrames);
        if (tape is not null) machine.Tape.Insert(tape);
        foreach (var (at, bytes) in code)
            for (int i = 0; i < bytes.Length; i++) machine.Memory.Write((ushort)(at + i), bytes[i]);
        machine.Cassette.FindRoutines();
        return machine;
    }

    /// <summary>Calls the routine at <paramref name="entry"/> as the game would (with a return address on the stack), and offers it to the traps.</summary>
    private static bool Call(CpcMachine machine, ushort entry)
    {
        var cpu = machine.Cpu;
        cpu.SP -= 2;
        machine.Memory.Write(cpu.SP, 0x34);
        machine.Memory.Write((ushort)(cpu.SP + 1), 0x12);
        cpu.PC = entry;
        return machine.Cassette.TryHandle();
    }

    private static byte[] Data(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7 + 3))];

    [Fact]
    public void The_copies_are_found_where_they_are()
    {
        var machine = Machine([.. FirmwareCopy, .. SpectrumCopy]);
        var found = machine.Cassette.Routines.ToDictionary(r => r.Kind);
        Assert.Equal(0x4200, found[TapeRoutineKind.FirmwareWrite].Entry);
        Assert.Equal(0x4300, found[TapeRoutineKind.FirmwareRead].Entry);
        Assert.Equal(0x4400, found[TapeRoutineKind.SpectrumSave].Entry);
        Assert.Equal(0x4500, found[TapeRoutineKind.SpectrumLoad].Entry);
        Assert.Equal(0x4536, found[TapeRoutineKind.SpectrumLoad].End);
    }

    [Fact]
    public void A_block_saved_through_a_copy_of_CAS_WRITE_loads_through_a_copy_of_CAS_READ()
    {
        var first = Machine(FirmwareCopy);
        var data = Data(104);
        for (int i = 0; i < data.Length; i++) first.Memory.Write((ushort)(0x46AC + i), data[i]);
        first.Cpu.A = 0x16; first.Cpu.HL = 0x46AC; first.Cpu.DE = 104;
        Assert.True(Call(first, 0x4200));
        Assert.Equal(0x1234, first.Cpu.PC);                       // returned
        Assert.True(File.Exists(Path.Combine(_folder, "firmware-46AC-0068-16.cdt")));

        var second = Machine(FirmwareCopy);                       // the next start
        second.Cpu.A = 0x16; second.Cpu.HL = 0x46AC; second.Cpu.DE = 104;
        Assert.True(Call(second, 0x4300));
        Assert.Equal(Z80Cpu.FLAG_C, second.Cpu.F & Z80Cpu.FLAG_C);  // success
        Assert.Equal(data, Enumerable.Range(0, 104).Select(i => second.Memory.Read((ushort)(0x46AC + i))));
    }

    [Fact]
    public void A_load_with_other_registers_is_left_to_the_routine()
    {
        var first = Machine(FirmwareCopy);
        first.Cpu.A = 0x16; first.Cpu.HL = 0x46AC; first.Cpu.DE = 104;
        Assert.True(Call(first, 0x4200));

        var second = Machine(FirmwareCopy);
        second.Cpu.A = 0x16; second.Cpu.HL = 0x46AC; second.Cpu.DE = 200;   // another length
        Assert.False(Call(second, 0x4300));
    }

    [Fact]
    public void The_games_own_tape_comes_first_when_it_has_the_block()
    {
        var first = Machine(FirmwareCopy);
        first.Cpu.A = 0x16; first.Cpu.HL = 0x4800; first.Cpu.DE = 256;
        Assert.True(Call(first, 0x4200));

        // A tape whose next record fits the load: the game is reading its own tape.
        var tape = CdtImage.Parse(TapeTests.Cdt([TapeTests.Record(0x16, Data(256))]), "game.cdt");
        var second = Machine(FirmwareCopy, tape);
        second.Cpu.A = 0x16; second.Cpu.HL = 0x4800; second.Cpu.DE = 256;
        Assert.False(Call(second, 0x4300));
    }

    [Fact]
    public void A_block_saved_through_SA_BYTES_loads_through_LD_BYTES()
    {
        var first = Machine(SpectrumCopy);
        var data = Data(0x5DA);
        for (int i = 0; i < data.Length; i++) first.Memory.Write((ushort)(0x1DCA + i), data[i]);
        first.Cpu.A = 0x01; first.Cpu.IX = 0x1DCA; first.Cpu.DE = 0x5DA;
        Assert.True(Call(first, 0x4400));
        Assert.True(File.Exists(Path.Combine(_folder, "spectrum-1DCA-05DA-01.cdt")));

        var second = Machine(SpectrumCopy);
        second.Cpu.A = 0x01; second.Cpu.IX = 0x1DCA; second.Cpu.DE = 0x5DA;
        second.Cpu.F = Z80Cpu.FLAG_C;                             // load, not verify
        Assert.True(Call(second, 0x4500));
        Assert.Equal(0x4536, second.Cpu.PC);                      // on from the end of the byte loop
        Assert.Equal(0, second.Cpu.DE);
        Assert.Equal(0, second.Cpu.H);                            // the checksum: good
        Assert.Equal(data, Enumerable.Range(0, data.Length).Select(i => second.Memory.ReadRam((ushort)(0x1DCA + i))));   // under the lower ROM

        // The routine's own way out: LD A,H; CP 1; RET, with carry set for a good load.
        for (int i = 0; i < 3; i++) second.Step();
        Assert.Equal(0x1234, second.Cpu.PC);
        Assert.Equal(Z80Cpu.FLAG_C, second.Cpu.F & Z80Cpu.FLAG_C);
    }

    [Fact]
    public void A_copy_that_has_been_overwritten_is_not_trapped()
    {
        var machine = Machine(SpectrumCopy);
        machine.Memory.Write(0x4400, 0x00);                       // the game loads something else there
        machine.Cpu.A = 0x01; machine.Cpu.IX = 0x1DCA; machine.Cpu.DE = 16;
        Assert.False(Call(machine, 0x4400));
    }
}
