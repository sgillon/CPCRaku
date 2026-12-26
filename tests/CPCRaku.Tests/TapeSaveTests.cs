using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;

namespace CPCRaku.Tests;

/// <summary>Saving to tape: the CAS WRITE trap, the saved CDTs, and reading them back.</summary>
public sealed class TapeSaveTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cpcraku-tape-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_record_written_as_a_CDT_reads_back_as_the_firmware_would_read_it()
    {
        var data = Enumerable.Range(0, 700).Select(i => (byte)(i * 7)).ToArray();
        var record = TapeRecord.Write(TapeRecord.DataSync, data);
        Assert.Equal(1 + 3 * 258 + 4, record.Length);   // three segments with CRCs, and the trailer

        var tape = CdtImage.Parse(CdtWriter.Build([(record, 2500)]), "saved.cdt");
        Assert.Equal(data, TapeRecord.Read(tape.Blocks[0], TapeRecord.DataSync, data.Length));
        Assert.Equal(CdtWriter.PilotPulses, tape.Blocks[0].PilotPulses);
    }

    /// <summary>
    /// A machine with nothing loaded, at BASIC (the 6128 switched to tape
    /// with |TAPE), keeping tape saves in the test's folder. A new
    /// <see cref="TapeSaves"/> each time, as each run of CPCRaku has.
    /// </summary>
    private CpcMachine Machine(CpcModel model, out TapeSaves saves)
    {
        var machine = TestMachines.Create(model);
        saves = new TapeSaves(_folder);
        machine.Cassette.Saves = saves;
        machine.RunTo(TestMachines.BootFrames);
        if (model == CpcModel.Cpc6128) Type(machine, "|TAPE\n");
        return machine;
    }

    private static void Type(CpcMachine machine, string text, int settleFrames = 50)
    {
        Assert.Equal("", machine.Typing.Enqueue(text));
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + settleFrames);
    }

    [Theory]
    [InlineData(CpcModel.Cpc464)]
    [InlineData(CpcModel.Cpc6128)]
    public void A_BASIC_program_saved_to_tape_loads_at_the_next_start(CpcModel model)
    {
        var first = Machine(model, out var saves);
        var saved = new List<string>();
        saves.Saved += (name, _) => saved.Add(name);
        // "Press REC and PLAY then any key" is answered for the player.
        Type(first, "10 POKE &4000,42\nSAVE\"Test\"\n", settleFrames: 100);
        Assert.Equal(["TEST"], saved);   // the firmware puts names in capitals
        Assert.True(File.Exists(Path.Combine(_folder, "TEST.cdt")));
        Assert.Equal(0, first.Cassette.RecordsServed);

        var second = Machine(model, out _);
        // Typed separately: the cassette prompt throws away keys typed ahead.
        Type(second, "LOAD\"test\"\n", settleFrames: 100);   // the name in either case
        Type(second, "RUN\n");
        Assert.Equal(42, second.Memory.Read(0x4000));
        Assert.True(second.Cassette.RecordsServed >= 2);
    }

    [Fact]
    public void A_binary_file_of_several_blocks_loads_back_whole()
    {
        var first = Machine(CpcModel.Cpc464, out _);
        var data = Enumerable.Range(0, 0x1400).Select(i => (byte)(i * 13 + 5)).ToArray();
        for (int i = 0; i < data.Length; i++) first.Memory.Write((ushort)(0x4000 + i), data[i]);
        Type(first, "SAVE\"BIG\",B,&4000,&1400\n", settleFrames: 100);
        Assert.Equal(6, first.Cassette.RecordsWritten);   // three blocks: a header and data each

        var second = Machine(CpcModel.Cpc464, out _);
        Type(second, "MEMORY &3FFF\nLOAD\"BIG\",&5000\n", settleFrames: 100);
        var loaded = Enumerable.Range(0, data.Length).Select(i => second.Memory.Read((ushort)(0x5000 + i))).ToArray();
        Assert.Equal(data, loaded);
    }

    [Fact]
    public void A_file_saved_again_replaces_the_first_copy()
    {
        var first = Machine(CpcModel.Cpc464, out _);
        Type(first, "10 POKE &4000,1\nSAVE\"GAME\"\n", settleFrames: 100);
        Type(first, "10 POKE &4000,2\nSAVE\"GAME\"\n", settleFrames: 100);
        Assert.Single(Directory.GetFiles(_folder));

        var second = Machine(CpcModel.Cpc464, out _);
        Type(second, "LOAD\"GAME\"\n", settleFrames: 100);
        Type(second, "RUN\n");
        Assert.Equal(2, second.Memory.Read(0x4000));
    }

    [Fact]
    public void A_saved_file_is_read_ahead_of_the_tapes_own()
    {
        var first = Machine(CpcModel.Cpc464, out _);
        for (int i = 0; i < 16; i++) first.Memory.Write((ushort)(0x4000 + i), 0xAA);
        Type(first, "SAVE\"SCORES\",B,&4000,16\n", settleFrames: 100);

        // The game's tape has a file of the same name, after a 4 second gap.
        byte[] tapeCopy = [.. Enumerable.Repeat((byte)0x55, 16)];
        var tape = CdtImage.Parse(TapeTests.Cdt([[0x20, 0xA0, 0x0F], .. TapeTests.BinaryFile("SCORES", 0x4000, 0x4000, tapeCopy)]), "game.cdt");
        var second = Machine(CpcModel.Cpc464, out _);
        second.Tape.Insert(tape);
        Type(second, "MEMORY &3FFF\nLOAD\"SCORES\",&5000\n", settleFrames: 100);
        Assert.All(Enumerable.Range(0, 16), i => Assert.Equal(0xAA, second.Memory.Read((ushort)(0x5000 + i))));
        Assert.Equal(0, second.Tape.Position);   // the tape wasn't wound on
    }

    [Fact]
    public void Writing_to_tape_with_the_softwares_own_routine_is_reported_once()
    {
        var machine = TestMachines.Create(CpcModel.Cpc464);
        machine.Cassette.Saves = new TapeSaves(_folder);
        machine.RunTo(TestMachines.BootFrames);
        int reports = 0;
        machine.TapeWriteLost += () => reports++;

        // DI; LD B,&F6; loop: LD A,&10; OUT (C),A; LD A,&30; OUT (C),A; JR loop:
        // the motor on, and the cassette output toggled, as a save routine does.
        byte[] code = [0xF3, 0x06, 0xF6, 0x3E, 0x10, 0xED, 0x79, 0x3E, 0x30, 0xED, 0x79, 0x18, 0xF6];
        for (int i = 0; i < code.Length; i++) machine.Memory.Write((ushort)(0x4000 + i), code[i]);
        machine.Cpu.PC = 0x4000;
        machine.RunTo(machine.Frame + 20);
        Assert.Equal(1, reports);
    }
}
