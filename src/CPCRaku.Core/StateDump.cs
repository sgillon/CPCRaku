using System.Text;
using CPCRaku.Core.Video;
using Z80Core;

namespace CPCRaku.Core;

/// <summary>
/// The machine's state written to a folder, for a bug report: what the
/// processor and the chips are doing, the memory, and the picture.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>state.txt</c>: the registers, the memory setup, the chips, the
/// disk and tape, the code around PC and the top of the stack.</item>
/// <item><c>ram.bin</c>: all the RAM, bank 0 first (64K or 128K).</item>
/// <item><c>memory.bin</c>: the 64K as the processor sees it now, with
/// whichever ROMs are switched in.</item>
/// <item><c>screen.png</c>: the picture.</item>
/// <item><c>machine.state</c>: a save state (see <see cref="State.MachineState"/>), to start
/// from with <c>--state</c> and the same disks or tapes.</item>
/// </list>
/// </remarks>
public static class StateDump
{
    /// <summary>Writes the dump into the folder (made if need be).</summary>
    /// <exception cref="IOException">The folder can't be written.</exception>
    public static void Write(CpcMachine machine, string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "state.txt"), Describe(machine));

        var memory = machine.Memory;
        using (var ram = File.Create(Path.Combine(folder, "ram.bin")))
            for (int bank = 0; bank < memory.RamBanks; bank++) ram.Write(memory.Bank(bank));

        var seen = new byte[0x10000];
        for (int address = 0; address < seen.Length; address++) seen[address] = memory.Read((ushort)address);
        File.WriteAllBytes(Path.Combine(folder, "memory.bin"), seen);

        PngWriter.Write(Path.Combine(folder, "screen.png"), machine.Picture, scaleY: 2);
        File.WriteAllBytes(Path.Combine(folder, StateFileName), State.MachineState.Save(machine));
    }

    /// <summary>The save state's name in the folder.</summary>
    public const string StateFileName = "machine.state";

    /// <summary>The state as text.</summary>
    public static string Describe(CpcMachine machine)
    {
        var text = new StringBuilder();
        var cpu = machine.Cpu;
        var memory = machine.Memory;

        text.AppendLine($"CPC {machine.Model.DisplayName()}, frame {machine.Frame} ({machine.Microseconds / 1_000_000.0:F2} s of CPC time), " +
                        $"{machine.InterruptsAccepted} interrupts taken");
        text.AppendLine();
        text.AppendLine("Z80");
        text.AppendLine($"  AF {cpu.AF:X4}  BC {cpu.BC:X4}  DE {cpu.DE:X4}  HL {cpu.HL:X4}  IX {cpu.IX:X4}  IY {cpu.IY:X4}");
        text.AppendLine($"  AF'{cpu.AF_:X4}  BC'{cpu.BC_:X4}  DE'{cpu.DE_:X4}  HL'{cpu.HL_:X4}  SP {cpu.SP:X4}  PC {cpu.PC:X4}");
        text.AppendLine($"  I {cpu.I:X2}  R {cpu.R:X2}  IM {cpu.IM}  IFF1 {(cpu.IFF1 ? 1 : 0)}  IFF2 {(cpu.IFF2 ? 1 : 0)}  " +
                        $"{(cpu.Halted ? "halted" : "running")}  flags {Flags(cpu.F)}");
        text.AppendLine();
        text.AppendLine("Memory");
        text.AppendLine($"  RAM configuration {memory.RamConfiguration} ({memory.RamBanks * 16}K), " +
                        $"lower ROM {(memory.LowerRomEnabled ? "on" : "off")}, upper ROM {(memory.UpperRomEnabled ? "on" : "off")} " +
                        $"(ROM {memory.SelectedUpperRom} selected)");
        text.AppendLine();
        text.AppendLine("Gate array");
        text.AppendLine($"  mode {machine.GateArray.Mode}, interrupt counter {machine.GateArray.InterruptCounter}, " +
                        $"inks (hardware colours, pens 0-15 then border) " +
                        string.Join(" ", Enumerable.Range(0, GateArray.BorderPen + 1).Select(p => machine.GateArray.Ink(p).ToString("X2"))));
        text.AppendLine("CRTC");
        text.AppendLine("  R0-R17 " + string.Join(" ", Enumerable.Range(0, 18).Select(r => machine.Crtc.Register(r).ToString("X2"))) +
                        $", row {machine.Crtc.RowCount}, raster {machine.Crtc.RasterAddress}, address {machine.Crtc.MemoryAddress:X4}");
        text.AppendLine("PPI");
        text.AppendLine($"  {machine.Ppi.Describe()}, keyboard row {machine.Ppi.KeyboardRow}, tape motor {(machine.Ppi.CassetteMotor ? "on" : "off")}");
        text.AppendLine("AY");
        text.AppendLine("  R0-R15 " + string.Join(" ", Enumerable.Range(0, 16).Select(r => machine.Ay.Register(r).ToString("X2"))));
        text.AppendLine();

        text.AppendLine("Disk");
        if (machine.Fdc is { } fdc)
        {
            text.AppendLine($"  {fdc.Describe()}");
            for (int drive = 0; drive < fdc.Drives.Length; drive++)
                text.AppendLine($"  drive {(char)('A' + drive)}: {fdc.Drives[drive].Disk?.Name ?? "empty"}, cylinder {fdc.Drives[drive].Cylinder}");
            if (machine.Files is { } files)
                text.AppendLine($"  files: disk {files.Store.CurrentDisk + 1} of {files.Store.Disks.Count} in drive A, {files.CallsAnswered} calls answered");
        }
        else text.AppendLine("  none");
        text.AppendLine("Tape");
        if (machine.Tape.Tape is { } tape)
            text.AppendLine($"  tape {machine.CurrentTape + 1} of {machine.Tapes.Count} ({tape.Name}), pulse {machine.Tape.Position}" +
                            $"{(machine.Tape.AtEnd ? " (at the end)" : "")}, motor {(machine.Tape.MotorOn ? "on" : "off")}, " +
                            $"{(machine.Tape.Moving ? "playing" : "stopped")}, {machine.Cassette.RecordsServed} records read instantly");
        else text.AppendLine("  none");
        if (machine.ModelCheck.Reason is { } reason)
            text.AppendLine($"Model check: {reason}{(machine.ModelCheck.OnlyAHint ? " (a hint)" : "")}");
        text.AppendLine();

        text.AppendLine("Code from PC");
        ushort at = cpu.PC;
        for (int i = 0; i < 16; i++)
        {
            var line = Z80Disassembler.Disassemble(memory, at);
            var bytes = string.Join(" ", Enumerable.Range(0, line.Length).Select(b => memory.Read((ushort)(at + b)).ToString("X2")));
            text.AppendLine($"  {at:X4}  {bytes,-12} {line.Text}");
            at = (ushort)(at + Math.Max(line.Length, 1));
        }
        text.AppendLine();
        text.AppendLine("Stack (from SP)");
        for (int i = 0; i < 16; i += 8)
            text.AppendLine("  " + string.Join(" ", Enumerable.Range(i, 8).Select(w =>
            {
                ushort address = (ushort)(cpu.SP + w * 2);
                return (memory.Read(address) | memory.Read((ushort)(address + 1)) << 8).ToString("X4");
            })));
        return text.ToString();
    }

    private static string Flags(byte f)
    {
        const string names = "SZ5H3PNC";
        var text = new StringBuilder();
        for (int bit = 7; bit >= 0; bit--) text.Append((f & 1 << bit) != 0 ? names[7 - bit] : '-');
        return text.ToString();
    }
}
