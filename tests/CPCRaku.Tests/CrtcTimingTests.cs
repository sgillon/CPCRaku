using CPCRaku.Core;
using CPCRaku.Core.Video;

namespace CPCRaku.Tests;

/// <summary>
/// When the CRTC (type 0) makes its comparisons, and when the processor's port
/// accesses reach the chips: what split screens time their writes against.
/// The rules are from the Amstrad CPC CRTC Compendium.
/// </summary>
public class CrtcTimingTests
{
    /// <summary>A CRTC with 64 µs lines, rows of 8 lines, and the registers given.</summary>
    private static Crtc6845 Chip(int r4 = 38, int r5 = 0, int r6 = 25, int r7 = 30, int r3 = 0x8E)
    {
        var crtc = new Crtc6845();
        byte[] registers = [63, 40, 46, (byte)r3, (byte)r4, (byte)r5, (byte)r6, (byte)r7, 0, 7, 0, 0, 0x30, 0];
        for (int r = 0; r < registers.Length; r++) Set(crtc, r, registers[r]);
        return crtc;
    }

    private static void Set(Crtc6845 crtc, int register, int value)
    {
        crtc.Select((byte)register);
        crtc.Write((byte)value);
    }

    /// <summary>Ticks until the condition holds, failing if it never does.</summary>
    private static void TickUntil(Crtc6845 crtc, Func<Crtc6845, bool> condition)
    {
        for (int i = 0; i < 4 * CpcMachine.MicrosecondsPerFrame; i++)
        {
            crtc.Tick();
            if (condition(crtc)) return;
        }
        Assert.Fail("The CRTC never reached the state looked for.");
    }

    [Fact]
    public void R0_written_in_the_lines_last_character_is_too_late()
    {
        var crtc = Chip();
        TickUntil(crtc, c => c.HorizontalCount == 63);
        Set(crtc, 0, 3);                       // too late: this line still ends here
        crtc.Tick();
        Assert.Equal(0, crtc.HorizontalCount);
        for (int i = 0; i < 4; i++) crtc.Tick();
        Assert.Equal(0, crtc.HorizontalCount); // the next line is 4 characters long
    }

    [Fact]
    public void R0_written_a_character_before_the_end_lengthens_the_line()
    {
        var crtc = Chip();
        TickUntil(crtc, c => c.HorizontalCount == 62);
        Set(crtc, 0, 70);
        TickUntil(crtc, c => c.HorizontalCount is 0 or 70);
        Assert.Equal(70, crtc.HorizontalCount);
    }

    [Fact]
    public void The_frames_last_line_is_settled_at_its_start()
    {
        // Frames of 3 rows. R9 changed mid-way through the last line doesn't
        // keep the frame going.
        var crtc = Chip(r4: 2, r6: 1, r7: 127);
        TickUntil(crtc, c => c.RowCount == 2 && c.RasterAddress == 7 && c.HorizontalCount == 10);
        Set(crtc, 9, 0);
        TickUntil(crtc, c => c.HorizontalCount == 0);
        Assert.Equal((0, 0), (crtc.RowCount, crtc.RasterAddress));
    }

    [Fact]
    public void R9_changed_at_the_start_of_a_line_makes_it_the_frames_last()
    {
        var crtc = Chip(r4: 2, r6: 1, r7: 127);
        TickUntil(crtc, c => c.RowCount == 2 && c.RasterAddress == 5 && c.HorizontalCount == 0);
        Set(crtc, 9, 5);                       // during C0 = 0: in time for this line
        TickUntil(crtc, c => c.HorizontalCount == 0);
        Assert.Equal((0, 0), (crtc.RowCount, crtc.RasterAddress));
    }

    [Fact]
    public void The_vertical_adjust_adds_R5_lines_with_C9_counting_on()
    {
        // 3 rows of 8 lines, then 3 adjust lines: 27 lines from VSYNC to VSYNC.
        var crtc = Chip(r4: 2, r5: 3, r6: 1, r7: 0);
        var vsyncs = new List<long>();
        var adjustLines = new List<(int Row, int Raster)>();
        long tick = 0;
        crtc.VsyncStarted += () => vsyncs.Add(tick);
        for (; vsyncs.Count < 3; tick++)
        {
            crtc.Tick();
            // The adjust lines come after the last line, with C4 past R4.
            if (crtc.InAdjust && crtc.RowCount == 3 && crtc.HorizontalCount == 10 && vsyncs.Count == 1)
                adjustLines.Add((crtc.RowCount, crtc.RasterAddress));
        }
        Assert.Equal(27 * 64, vsyncs[2] - vsyncs[1]);
        Assert.Equal([(3, 0), (3, 1), (3, 2)], adjustLines);
    }

    [Fact]
    public void R7_written_with_C4_starts_vsync_mid_line()
    {
        var crtc = Chip();
        int vsyncs = 0;
        crtc.VsyncStarted += () => vsyncs++;
        TickUntil(crtc, c => c.RowCount == 5 && c.HorizontalCount == 10);
        Set(crtc, 7, 5);
        Assert.Equal(1, vsyncs);
        Assert.True(crtc.Vsync);
    }

    [Fact]
    public void R7_written_with_C4_in_the_first_two_characters_blocks_vsync()
    {
        var crtc = Chip();
        int vsyncs = 0;
        crtc.VsyncStarted += () => vsyncs++;
        TickUntil(crtc, c => c.RowCount == 5 && c.HorizontalCount == 1);
        Set(crtc, 7, 5);
        TickUntil(crtc, c => c.RowCount == 6);
        Assert.Equal(0, vsyncs);
    }

    [Fact]
    public void Vsync_doesnt_start_again_while_C4_stays_equal_to_R7()
    {
        // R4 = 0: every row is a new frame, and C4 stays 0, as does R7.
        var crtc = Chip(r4: 0, r6: 1, r7: 127, r3: 0x2E);
        int vsyncs = 0;
        crtc.VsyncStarted += () => vsyncs++;
        TickUntil(crtc, c => c.HorizontalCount == 10);
        Set(crtc, 7, 0);                       // starts the one VSYNC
        for (int i = 0; i < 2 * CpcMachine.MicrosecondsPerFrame; i++) crtc.Tick();
        Assert.Equal(1, vsyncs);
    }

    [Theory]
    [InlineData(new byte[] { 0xED, 0x49 }, 3)]   // OUT (C),C: its 3rd µs
    [InlineData(new byte[] { 0xED, 0xA3 }, 5)]   // OUTI: its 5th
    [InlineData(new byte[] { 0xD3, 0x00 }, 3)]   // OUT (n),A: its 3rd
    public void A_port_write_reaches_the_chips_in_its_measured_microsecond(byte[] code, int microsecond)
    {
        var machine = TestMachines.Create();
        machine.RunTo(5);
        machine.Cpu.IFF1 = false;
        const ushort at = 0x4000;
        for (int i = 0; i < code.Length; i++) machine.Memory.Write((ushort)(at + i), code[i]);
        machine.Cpu.PC = at;
        machine.Cpu.BC = code[1] == 0xA3 ? (ushort)0xBD00 : (ushort)0xBC00;   // the CRTC's select port (OUTI takes 1 off B first)
        machine.Cpu.HL = 0x5000;
        machine.Cpu.A = 0xBC;                  // OUT (n),A: the port's high byte

        int before = machine.Crtc.HorizontalCount, seen = -1;
        machine.OutTrace = (_, _) => seen = machine.Crtc.HorizontalCount;
        machine.Step();
        int expected = before;
        for (int i = 0; i < microsecond; i++) expected = expected == machine.Crtc.Register(0) ? 0 : expected + 1;
        Assert.Equal(expected, seen);
    }
}
