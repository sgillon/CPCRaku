using System.IO.Compression;
using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;
using CPCRaku.Core.Storage;

namespace CPCRaku.Tests;

/// <summary>The CDT parser and the tape deck.</summary>
public class TapeTests
{
    /// <summary>Builds a CDT from blocks, each given as its ID followed by its bytes.</summary>
    internal static byte[] Cdt(params byte[][] blocks) =>
        [.. "ZXTape!\x1A"u8.ToArray(), 1, 20, .. blocks.SelectMany(b => b)];

    private static byte[] U16(int value) => [(byte)value, (byte)(value >> 8)];
    private static byte[] U24(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16)];

    /// <summary>A turbo-speed data block (&amp;11).</summary>
    internal static byte[] Turbo(byte[] data, int pilot = 2000, int pilots = 3, int sync1 = 600, int sync2 = 700,
        int zero = 1000, int one = 2000, int usedBits = 8, int pauseMs = 0) =>
        [0x11, .. U16(pilot), .. U16(sync1), .. U16(sync2), .. U16(zero), .. U16(one), .. U16(pilots),
            (byte)usedBits, .. U16(pauseMs), .. U24(data.Length), .. data];

    /// <summary>A firmware record at the firmware's own speed: the sync byte, 256-byte segments with CRCs, a trailer.</summary>
    internal static byte[] Record(byte sync, byte[] data, int pauseMs = 50)
    {
        var bytes = new List<byte> { sync };
        for (int s = 0; s == 0 || s * 256 < data.Length; s++)
        {
            var segment = new byte[256];
            data.AsSpan(s * 256, Math.Min(256, data.Length - s * 256)).CopyTo(segment);
            int crc = TapeRecord.Crc(segment);
            bytes.AddRange(segment);
            bytes.Add((byte)(crc >> 8));
            bytes.Add((byte)crc);
        }
        bytes.AddRange([0xFF, 0xFF, 0xFF, 0xFF]);
        return Turbo([.. bytes], pilot: 2250, pilots: 4096, sync1: 1135, sync2: 1135, zero: 1135, one: 2268, pauseMs: pauseMs);
    }

    /// <summary>A one-block binary file, as the firmware saves it: a header record, then a data record.</summary>
    internal static byte[][] BinaryFile(string name, ushort load, ushort entry, byte[] data, bool last = true)
    {
        var header = new byte[64];
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
        header[16] = 1;                                     // block 1
        header[17] = (byte)(last ? 0xFF : 0);               // the last block, or more to come
        header[18] = 2;                                     // binary
        header[19] = (byte)data.Length; header[20] = (byte)(data.Length >> 8);
        header[21] = (byte)load; header[22] = (byte)(load >> 8);
        header[23] = 0xFF;                                  // the first block
        header[24] = (byte)data.Length; header[25] = (byte)(data.Length >> 8);
        header[26] = (byte)entry; header[27] = (byte)(entry >> 8);
        return [Record(TapeRecord.HeaderSync, header, pauseMs: 20), Record(TapeRecord.DataSync, data, pauseMs: 1000)];
    }

    [Fact]
    public void A_data_block_plays_its_pilot_sync_pulses_and_two_pulses_a_bit()
    {
        var tape = CdtImage.Parse(Cdt(Turbo([0b1000_0000], usedBits: 2)), "t.cdt");
        Assert.Equal([2000, 2000, 2000, 600, 700, 2000, 2000, 1000, 1000], tape.Pulses.Select(p => p.TStates));
        // Each pulse is an edge, starting from low.
        Assert.Equal([true, false, true, false, true, false, true, false, true], tape.Pulses.Select(p => p.High));
        var block = Assert.Single(tape.Blocks);
        Assert.Equal(TapeBlockKind.Data, block.Kind);
        Assert.Equal([0x80], block.Data);
    }

    /// <summary>
    /// The last pulse before a pause still ends with an edge (loaders time the
    /// last bit by it), then 1 ms of the opposite level, then low. Booty's
    /// blocks end with a zero bit just before a pause, and its checksum failed
    /// when that bit's last pulse ran on into the pause.
    /// </summary>
    [Fact]
    public void A_pause_after_a_high_pulse_ends_it_with_an_edge_and_is_low()
    {
        byte[] tone = [0x12, .. U16(1000), .. U16(1)];
        byte[] pause = [0x20, .. U16(10)];
        var tape = CdtImage.Parse(Cdt(tone, pause, tone), "t.cdt");
        Assert.Equal([new TapePulse(1000, true), new TapePulse(10 * 3500, false), new TapePulse(1000, true)], tape.Pulses);
        Assert.Equal([0, 1, 2], tape.Blocks.Select(b => b.FirstPulse));
    }

    [Fact]
    public void A_pause_after_a_low_pulse_is_high_for_1_ms_then_low()
    {
        byte[] tone = [0x12, .. U16(1000), .. U16(2)];
        byte[] pause = [0x20, .. U16(10)];
        var tape = CdtImage.Parse(Cdt(tone, pause), "t.cdt");
        Assert.Equal([new TapePulse(1000, true), new TapePulse(1000, false), new TapePulse(3500, true), new TapePulse(9 * 3500, false)],
            tape.Pulses);
    }

    [Fact]
    public void A_direct_recording_sets_the_level_sample_by_sample()
    {
        byte[] direct = [0x15, .. U16(100), .. U16(0), 4, .. U24(1), 0b1100_0000];
        var tape = CdtImage.Parse(Cdt(direct), "t.cdt");
        Assert.Equal([new TapePulse(200, true), new TapePulse(200, false)], tape.Pulses);
    }

    [Fact]
    public void A_loop_plays_its_blocks_again()
    {
        byte[] loop = [0x24, .. U16(3)];
        byte[] pulses = [0x13, 2, .. U16(100), .. U16(200)];
        var tape = CdtImage.Parse(Cdt(loop, pulses, [0x25]), "t.cdt");
        Assert.Equal([100, 200, 100, 200, 100, 200], tape.Pulses.Select(p => p.TStates));
        Assert.Equal(3, tape.Blocks.Count);
    }

    [Fact]
    public void Text_and_group_blocks_are_kept_but_make_no_signal()
    {
        byte[] text = [0x30, 3, .. "Hi!"u8.ToArray()];
        byte[] group = [0x21, 4, .. "Game"u8.ToArray()];
        var tape = CdtImage.Parse(Cdt(text, group, [0x22]), "t.cdt");
        Assert.Empty(tape.Pulses);
        Assert.Equal(["Hi!", "Game", ""], tape.Blocks.Select(b => b.Text));
    }

    [Fact]
    public void A_file_that_isnt_a_cdt_or_is_cut_short_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => CdtImage.Parse([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], "x.cdt"));
        byte[] whole = Cdt(Turbo([1, 2, 3, 4]));
        Assert.Throws<InvalidDataException>(() => CdtImage.Parse(whole[..^2], "x.cdt"));
    }

    [Fact]
    public void The_deck_plays_only_while_the_motor_is_on_at_3_point_5_T_states_a_microsecond()
    {
        byte[] pulses = [0x13, 2, .. U16(35), .. U16(70)];   // 10 µs high, then 20 µs low
        var deck = new TapeDeck();
        deck.Insert(CdtImage.Parse(Cdt(pulses), "t.cdt"));

        deck.Advance(50);
        Assert.Equal(0, deck.Position);
        deck.MotorOn = true;
        deck.Advance(TapeDeck.MotorDelay);   // getting up to speed
        Assert.True(deck.Running);
        Assert.Equal(0, deck.Position);
        deck.Advance(9);
        Assert.True(deck.Level);
        deck.Advance(1);
        Assert.False(deck.Level);
        Assert.Equal(1, deck.Position);

        bool ended = false;
        deck.Ended += () => ended = true;
        deck.Advance(19);
        Assert.False(ended);
        deck.Advance(1);
        Assert.True(ended);
        Assert.True(deck.AtEnd);
    }

    [Fact]
    public void The_motor_ignores_brief_changes_of_the_relay()
    {
        var deck = new TapeDeck();
        deck.Insert(CdtImage.Parse(Cdt([0x12, .. U16(350), .. U16(10000)]), "t.cdt"));   // 100 µs pulses

        for (int frame = 0; frame < 100; frame++)   // on for 3 ms a frame, as Laser Squad's menus do
        {
            deck.MotorOn = true;
            deck.Advance(3000);
            deck.MotorOn = false;
            deck.Advance(17000);
        }
        Assert.False(deck.Running);
        Assert.Equal(0, deck.Position);

        deck.MotorOn = true;
        deck.Advance(TapeDeck.MotorDelay + 1000);
        Assert.Equal(10, deck.Position);
        deck.MotorOn = false;   // off for a moment, as the firmware's keyboard scan does
        deck.Advance(500);
        deck.MotorOn = true;
        deck.Advance(500);
        Assert.True(deck.Running);
        Assert.Equal(20, deck.Position);
    }

    [Fact]
    public void A_firmware_record_is_read_by_its_CRCs_and_sync_byte()
    {
        var data = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var block = CdtImage.Parse(Cdt(Record(TapeRecord.DataSync, data)), "t.cdt").Blocks[0];
        Assert.Equal(data, TapeRecord.Read(block, TapeRecord.DataSync, 300));
        Assert.Equal(data[..10], TapeRecord.Read(block, TapeRecord.DataSync, 10));
        Assert.Null(TapeRecord.Read(block, TapeRecord.HeaderSync, 300));
        Assert.Null(TapeRecord.Read(block, TapeRecord.DataSync, 600));   // only two segments

        block.Data[100] ^= 1;
        Assert.Null(TapeRecord.Read(block, TapeRecord.DataSync, 300));
        Assert.Null(TapeRecord.Read(block, TapeRecord.DataSync, 10));       // the segment it's in is bad
    }

    // LD A,&42; LD (&4100),A; JR $
    private static readonly byte[] Marker = [0x3E, 0x42, 0x32, 0x00, 0x41, 0x18, 0xFE];

    /// <summary>
    /// A tape holding the marker program as a binary file, after a 4 second
    /// gap: the firmware runs the motor for about 2.5 seconds before it reads,
    /// to let the tape get up to speed, so a tape that starts at once is missed.
    /// </summary>
    private static CdtImage MarkerTape() =>
        CdtImage.Parse(Cdt([[0x20, .. U16(4000)], .. BinaryFile("TEST", 0x4000, 0x4000, Marker)]), "t.cdt");

    /// <summary>
    /// Types the autostart command (|TAPE and RUN", or RUN" on the 464). The
    /// machine answers "Press PLAY then any key" itself.
    /// </summary>
    private static CpcMachine RunFromTape(CdtImage tape, bool instant, CpcModel model = CpcModel.Cpc6128)
    {
        var machine = TestMachines.Create(model);
        machine.InstantTape = instant;
        machine.Tape.Insert(tape);
        machine.RunTo(TestMachines.BootFrames);
        machine.Typing.Enqueue(CPCRaku.Core.Launch.AutoStart.ChooseForTape(model).Command!);
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.HasWaitedForKey = false;
        return machine;
    }

    [Theory]
    [InlineData(CpcModel.Cpc6128)]
    [InlineData(CpcModel.Cpc464)]
    [InlineData(CpcModel.Cpc464Ddi1)]
    public void A_firmware_file_loads_from_the_tape_at_once(CpcModel model)
    {
        var tape = MarkerTape();
        var machine = RunFromTape(tape, instant: true, model);
        machine.RunTo(machine.Frame + 200);
        Assert.Equal(0x42, machine.Memory.ReadRam(0x4100));
        Assert.False(machine.HasWaitedForKey);   // the PLAY prompt was answered, and isn't the software waiting
        Assert.Equal(2, machine.Cassette.RecordsServed);
        Assert.Equal(tape.Pulses.Length, machine.Tape.Position);   // wound past both records
        Assert.InRange(machine.Tape.MicrosecondsPlayed, 0, 3_000_000);   // the motor's start, but no records
    }

    [Theory]
    [InlineData(false, 1)]   // the firmware reads on, for a second block that isn't there
    [InlineData(true, 0)]    // the whole file: the motor goes off
    public void A_tape_that_runs_out_while_the_software_reads_it_is_reported(bool whole, int expected)
    {
        var tape = CdtImage.Parse(Cdt([[0x20, .. U16(4000)], .. BinaryFile("TEST", 0x4000, 0x4000, Marker, last: whole)]), "t.cdt");
        var machine = TestMachines.Create();
        machine.UseTapes([tape]);
        int reported = 0;
        machine.TapesRanOut += () => reported++;
        machine.RunTo(TestMachines.BootFrames);
        machine.Typing.Enqueue(CPCRaku.Core.Launch.AutoStart.ChooseForTape(CpcModel.Cpc6128).Command!);
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + 600);
        Assert.Equal(expected, reported);
    }

    [Fact]
    public void The_same_file_loads_from_the_signal_when_the_tape_isnt_instant()
    {
        var tape = MarkerTape();
        var machine = RunFromTape(tape, instant: false);
        long frames = tape.Length / 70_000 + 100;    // about 50 frames a second of tape
        machine.RunTo(machine.Frame + frames);
        Assert.Equal(0x42, machine.Memory.ReadRam(0x4100));
        Assert.Equal(0, machine.Cassette.RecordsServed);
    }

    [Fact]
    public void When_a_tape_ends_with_the_motor_on_the_next_one_goes_in()
    {
        var sideA = CdtImage.Parse(Cdt([0x13, 1, .. U16(350)]), "a.cdt");
        var sideB = CdtImage.Parse(Cdt([0x13, 2, .. U16(350), .. U16(350)]), "b.cdt");
        var machine = TestMachines.Create(CpcModel.Cpc464);
        int? changed = null;
        machine.TapeChanged += tape => changed = tape;
        machine.UseTapes([sideA, sideB]);
        Assert.Same(sideA, machine.Tape.Tape);

        machine.Tape.MotorOn = true;
        machine.Tape.Advance(TapeDeck.MotorDelay + 200);
        Assert.Equal(1, changed);
        Assert.Same(sideB, machine.Tape.Tape);
        Assert.Equal(0, machine.Tape.Position);

        // PLAY waits for the CPC to read the tape: not a read with
        // interrupts on (a wait for the frame flyback), but one with them off.
        Assert.True(machine.Tape.WaitingForPlay);
        machine.Tape.Advance(1000);
        Assert.Equal(0, machine.Tape.Position);
        machine.Cpu.IFF1 = true;
        machine.In(0xF500);
        Assert.True(machine.Tape.WaitingForPlay);
        machine.Cpu.IFF1 = false;
        machine.In(0xF500);
        Assert.False(machine.Tape.WaitingForPlay);

        machine.Tape.Advance(1000);   // the last side ends: it stays in
        Assert.Same(sideB, machine.Tape.Tape);
        Assert.True(machine.Tape.AtEnd);
    }

    [Fact]
    public void When_a_side_has_nothing_left_the_instant_trap_turns_the_tape_over()
    {
        var sideA = CdtImage.Parse(Cdt([0x20, .. U16(4000)]), "a.cdt");   // nothing but a gap
        var machine = TestMachines.Create(CpcModel.Cpc6128);
        machine.UseTapes([sideA, MarkerTape()]);
        machine.RunTo(TestMachines.BootFrames);
        machine.Typing.Enqueue(CPCRaku.Core.Launch.AutoStart.ChooseForTape(CpcModel.Cpc6128).Command!);
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + 200);
        Assert.Equal(1, machine.CurrentTape);
        Assert.Equal(0x42, machine.Memory.ReadRam(0x4100));
        Assert.Equal(2, machine.Cassette.RecordsServed);
    }

    [Fact]
    public void A_tape_wound_to_its_end_ends_when_the_motor_runs()
    {
        var sideA = CdtImage.Parse(Cdt([0x13, 1, .. U16(350)]), "a.cdt");
        var sideB = CdtImage.Parse(Cdt([0x13, 1, .. U16(350)]), "b.cdt");
        var machine = TestMachines.Create(CpcModel.Cpc464);
        machine.UseTapes([sideA, sideB]);
        machine.Tape.Wind(sideA.Pulses.Length);
        machine.Tape.Advance(10);
        Assert.Equal(0, machine.CurrentTape);   // the motor's off
        machine.Tape.MotorOn = true;
        machine.Tape.Advance(TapeDeck.MotorDelay + 10);
        Assert.Equal(1, machine.CurrentTape);
    }

    [Fact]
    public void Tapes_load_from_files_zips_and_playlists_alongside_disks()
    {
        using var folder = new TempFolder();
        byte[] tape = Cdt([0x13, 1, .. U16(350)]);
        File.WriteAllBytes(folder.File("Game - Side A.cdt"), tape);
        File.WriteAllBytes(folder.File("Game - Side B.cdt"), tape);
        File.WriteAllLines(folder.File("Game.m3u"), ["Game - Side A.cdt", "Game - Side B.cdt"]);
        var media = MediaLoader.Load([folder.File("Game.m3u")]);
        Assert.Empty(media.Disks);
        Assert.Equal(["Game - Side A.cdt", "Game - Side B.cdt"], media.Tapes.Select(t => t.Name));

        using (var zip = System.IO.Compression.ZipFile.Open(folder.File("Game.zip"), System.IO.Compression.ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(folder.File("Game - Side B.cdt"), "Game - Side B.cdt");
            zip.CreateEntryFromFile(folder.File("Game - Side A.cdt"), "Game - Side A.cdt");
        }
        media = MediaLoader.Load([folder.File("Game.zip")]);
        Assert.Equal(["Game - Side A.cdt", "Game - Side B.cdt"], media.Tapes.Select(t => t.Name));   // name order
    }

    [Theory]
    [InlineData(CpcModel.Cpc6128, null, "|TAPE\nRUN\"\n")]
    [InlineData(CpcModel.Cpc464, null, "RUN\"\n")]
    [InlineData(CpcModel.Cpc464Ddi1, null, "|TAPE\nRUN\"\n")]
    [InlineData(CpcModel.Cpc464, "game", "RUN\"GAME\n")]
    [InlineData(CpcModel.Cpc6128, "none", null)]
    public void A_tape_starts_with_RUN(CpcModel model, string? run, string? expected)
    {
        Assert.Equal(expected, CPCRaku.Core.Launch.AutoStart.ChooseForTape(model, run).Command);
    }

    /// <summary>Every sample tape parses, with nothing skipped.</summary>
    [Fact]
    public void The_sample_tapes_parse()
    {
        string folder = Path.Combine(RepoPaths.ExampleSoftware, "cassette");
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.GetFiles(folder, "*.cdt"))
        {
            var tape = CdtImage.Load(path);
            Assert.Empty(tape.Warnings);
            Assert.NotEmpty(tape.Pulses);
            Assert.InRange(tape.Length / CdtImage.TStatesPerSecond, 30, 30 * 60);
        }
    }
}
