using CPCRaku.Core;
using CPCRaku.Core.Memory;
using CPCRaku.Core.Video;

namespace CPCRaku.Tests;

public class VideoChipTests
{
    /// <summary>The firmware's CRTC settings, as found in both OS ROMs.</summary>
    private static readonly byte[] FirmwareCrtc = [0x3F, 0x28, 0x2E, 0x8E, 0x26, 0x00, 0x19, 0x1E, 0x00, 0x07, 0x00, 0x00, 0x30, 0x00];

    private static Crtc6845 FirmwareCrtcChip()
    {
        var crtc = new Crtc6845();
        for (int r = 0; r < FirmwareCrtc.Length; r++)
        {
            crtc.Select((byte)r);
            crtc.Write(FirmwareCrtc[r]);
        }
        return crtc;
    }

    [Theory]
    [InlineData("OS_6128.ROM", 0x05C5)]
    [InlineData("OS_464.ROM", 0x05B4)]
    public void Firmware_crtc_settings_are_as_documented(string rom, int address) =>
        Assert.Equal(FirmwareCrtc, TestMachines.Rom(rom).AsSpan(address, FirmwareCrtc.Length).ToArray());

    [Fact]
    public void Firmware_settings_give_64_us_lines_and_312_line_frames()
    {
        var crtc = FirmwareCrtcChip();
        var hsyncs = new List<long>();
        var vsyncs = new List<long>();
        long tick = 0;
        crtc.HsyncStarted += () => hsyncs.Add(tick);
        crtc.VsyncStarted += () => vsyncs.Add(tick);

        long displayed = 0;
        for (; tick < 3 * CpcMachine.MicrosecondsPerFrame; tick++)
        {
            if (crtc.DisplayEnabled && vsyncs.Count == 1) displayed++;
            crtc.Tick();
        }

        Assert.All(hsyncs.Zip(hsyncs.Skip(1), (a, b) => b - a), gap => Assert.Equal(64, gap));
        Assert.Equal(CpcMachine.MicrosecondsPerFrame, vsyncs[1] - vsyncs[0]);
        Assert.Equal(40 * 200, displayed);    // 40 characters by 25 rows of 8 lines
    }

    [Theory]
    [InlineData("OS_6128.ROM", 0x0D99)]
    [InlineData("OS_464.ROM", 0x0D93)]
    public void Hardware_colours_invert_the_firmwares_table(string rom, int address)
    {
        // The firmware's table gives the hardware number for each firmware colour.
        var table = TestMachines.Rom(rom).AsSpan(address, CpcPalette.Count);
        for (int firmware = 0; firmware < CpcPalette.Count; firmware++)
            Assert.Equal(firmware, CpcPalette.HardwareToFirmware[table[firmware]]);
    }

    [Fact]
    public void Gate_array_sets_pens_mode_and_rom_enables()
    {
        var memory = new CpcMemory(8, new byte[CpcMemory.BankSize]);
        var gateArray = new GateArray(memory);

        gateArray.Write(0x03);           // select pen 3
        gateArray.Write(0x40 | 0x0C);    // hardware colour 12: bright red
        gateArray.Write(0x10);           // select the border
        gateArray.Write(0x40 | 0x14);    // hardware colour 20: black
        gateArray.Write(0x80 | 0x0C | 2);// mode 2, both ROMs off

        Assert.Equal(CpcPalette.Firmware[6], gateArray.InkColours[3]);
        Assert.Equal(CpcPalette.Firmware[0], gateArray.InkColours[GateArray.BorderPen]);
        Assert.False(memory.LowerRomEnabled);
        Assert.False(memory.UpperRomEnabled);
        Assert.Equal(0, gateArray.Mode);   // not until the next HSYNC
        gateArray.OnHsyncStarted();
        Assert.Equal(2, gateArray.Mode);
    }

    [Fact]
    public void Interrupts_come_every_52_lines_until_acknowledged()
    {
        var gateArray = new GateArray(new CpcMemory(4, new byte[CpcMemory.BankSize]));

        for (int i = 0; i < 51; i++) gateArray.OnHsyncEnded();
        Assert.False(gateArray.InterruptPending);
        gateArray.OnHsyncEnded();
        Assert.True(gateArray.InterruptPending);
        Assert.Equal(0, gateArray.InterruptCounter);

        // Accepted late (at 40 lines), bit 5 clears: the next is 52 - 8 lines away.
        for (int i = 0; i < 40; i++) gateArray.OnHsyncEnded();
        gateArray.AcknowledgeInterrupt();
        Assert.False(gateArray.InterruptPending);
        Assert.Equal(8, gateArray.InterruptCounter);
    }

    [Fact]
    public void Booted_machine_takes_six_interrupts_a_frame()
    {
        var machine = TestMachines.Create().RunTo(TestMachines.BootFrames);
        long before = machine.InterruptsAccepted, microseconds = machine.Microseconds;

        machine.RunTo(machine.Frame + 50);

        Assert.Equal(300, machine.InterruptsAccepted - before);
        // Frames end at VSYNC, part way through an instruction, so allow a few microseconds.
        Assert.InRange(machine.Microseconds - microseconds, 50L * CpcMachine.MicrosecondsPerFrame - 8, 50L * CpcMachine.MicrosecondsPerFrame + 8);
    }
}
