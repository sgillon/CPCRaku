using CPCRaku.Core.Media;
using Z80Core;

namespace CPCRaku.Core.Files;

/// <summary>
/// Answers the firmware's tape reads instantly from the tape image, so files
/// in the firmware's format load at once.
/// </summary>
/// <remarks>
/// <para>The trap is on the firmware's own record reader: the routine that
/// CAS READ (&amp;BCA1) jumps to, which CAS IN OPEN, CAS IN DIRECT, CAS IN
/// CHAR and CAS CATALOG also use. So <c>RUN"</c>, <c>LOAD</c>, BASIC's
/// messages and headerless loaders such as A.P.B.'s all run as normal, and
/// only the reading of each record is instant. Its address comes from the
/// jumpblock in RAM, so it works with any OS ROM.</para>
/// <para>The trap only answers when the next record on the tape (skipping
/// any with another sync byte, as the firmware does) is a firmware record
/// with good CRCs. Otherwise the firmware reads the signal as normal. The
/// tape is wound past each record served, so a custom loader that takes over
/// afterwards finds the tape where it expects. See
/// docs/developer/tapes.md.</para>
/// </remarks>
public sealed class CassetteTraps(CpcMachine machine)
{
    /// <summary>CAS READ's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasRead = 0xBCA1;

    /// <summary>CAS START MOTOR's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasStartMotor = 0xBC6E;

    /// <summary>KM WAIT KEY's entry in the firmware's RAM jumpblock.</summary>
    public const ushort KmWaitKey = 0xBB18;

    private const byte LowJumpOpcode = 0xCF;   // RST 1: a jump into the lower ROM
    private const byte Success = Z80Cpu.FLAG_C;

    /// <summary>
    /// Pilot pulses the firmware needs before the sync to catch a record. It
    /// needs few: Booty's tape starts with no gap, so the firmware's 2.5
    /// second motor start plays all but a tenth of its first pilot, and the
    /// firmware still reads the record.
    /// </summary>
    private const int PilotNeeded = 64;

    private int _reader = -1, _motorWait = -1;
    private int _promptFor = -1, _promptReturn = -1;

    /// <summary>Records read from the tape image without playing them.</summary>
    public long RecordsServed { get; private set; }

    /// <summary>If set, receives a line for each record served.</summary>
    public Action<string>? Trace { get; set; }

    /// <summary>Raised with a file's name as its first block's header is read.</summary>
    public event Action<string>? FileFound;

    private const byte HeaderSync = 0x2C;
    private const int HeaderBlockNumber = 16, HeaderNameLength = 16;

    /// <summary>
    /// Finds the routines from the jumpblock (once a frame, as the firmware
    /// may not have set it up yet): the record reader, and the wait in CAS
    /// START MOTOR.
    /// </summary>
    /// <remarks>
    /// CAS START MOTOR waits about 2 seconds when it turns the motor on, for
    /// the tape to get up to speed, in a loop that also checks for ESC. It
    /// calls the loop just after <c>LD BC,&amp;00C8</c> (200 rounds), at the
    /// same place in OS 1.0 and OS 3.0. The firmware turns the motor off
    /// after each record, so it waits again for every 2K block.
    /// </remarks>
    public void NextFrame()
    {
        int waitKey = LowJumpTarget(KmWaitKey);
        if (waitKey != _promptFor)
        {
            _promptFor = waitKey;
            _promptReturn = waitKey < 0 ? -1 : FindPrompt(machine.Memory.LowerRom, waitKey);
        }
        _reader = LowJumpTarget(CasRead);
        _motorWait = -1;
        if (LowJumpTarget(CasStartMotor) is var start and >= 0 and < 0x3FC0)
        {
            var rom = machine.Memory.LowerRom;
            if (rom[start + 0x1C] == 0x01 && rom[start + 0x1D] == 0xC8 && rom[start + 0x1E] == 0x00 && rom[start + 0x20] == 0xCC)
                _motorWait = rom[start + 0x21] | rom[start + 0x22] << 8;
        }
    }

    /// <summary>
    /// True if the CPU is at KM WAIT KEY, called by the cassette manager's
    /// prompt ("Press PLAY then any key"). Messages are on when the firmware
    /// loads a file by <c>RUN"</c> or <c>LOAD"</c> without a <c>!</c>.
    /// </summary>
    public bool AtPrompt()
    {
        var cpu = machine.Cpu;
        if (_promptReturn < 0 || cpu.PC != _promptFor || !machine.Memory.LowerRomEnabled) return false;
        var memory = machine.Memory;
        return (memory.Read(cpu.SP) | memory.Read((ushort)(cpu.SP + 1)) << 8) == _promptReturn;
    }

    /// <summary>
    /// The return address of the cassette prompt's call to KM WAIT KEY, or -1.
    /// The prompt is the one routine that checks the messages flag
    /// (<c>LD A,(nn)</c>, <c>OR A</c>, <c>SCF</c>, <c>RET NZ</c>) and then
    /// calls KM WAIT KEY: at &amp;28E1 in OS 3.0 (6128), &amp;2771 in OS 1.0 (464).
    /// </summary>
    private static int FindPrompt(ReadOnlySpan<byte> rom, int waitKey)
    {
        for (int at = 0; at + 6 < rom.Length; at++)
        {
            if (rom[at] != 0x3A || rom[at + 3] != 0xB7 || rom[at + 4] != 0x37 || rom[at + 5] != 0xC0) continue;
            for (int call = at + 6; call < at + 32 && call + 3 <= rom.Length; call++)
                if (rom[call] == 0xCD && (rom[call + 1] | rom[call + 2] << 8) == waitKey) return call + 3;
        }
        return -1;
    }

    /// <summary>Where a jumpblock entry's low jump (<c>RST 1</c>) goes in the lower ROM, or -1.</summary>
    private int LowJumpTarget(ushort entry)
    {
        var bank = machine.Memory.Bank(entry >> 14);
        int at = entry & 0x3FFF;
        return bank[at] == LowJumpOpcode ? (bank[at + 1] | bank[at + 2] << 8) & 0x3FFF : -1;
    }

    /// <summary>
    /// Called before each instruction. Returns true if the CPU was at the
    /// record reader and the record has been read, or at the motor's start
    /// wait and the wait was skipped (and returned from either).
    /// </summary>
    public bool TryHandle()
    {
        var cpu = machine.Cpu;
        if ((cpu.PC != _reader && cpu.PC != _motorWait) || !machine.Memory.LowerRomEnabled) return false;
        if (machine.Tape.Tape is not { } tape) return false;
        if (cpu.PC == _motorWait)
        {
            // No need to wait for the tape to get up to speed if the next
            // record is read instantly.
            if (NextRecord(ref tape, null) is null) return false;
            return Return(cpu);
        }
        if (cpu.DE == 0) return false;
        byte sync = cpu.A;
        if (NextRecord(ref tape, sync) is not { } index || TapeRecord.Read(tape.Blocks[index], sync, cpu.DE) is not { } data) return false;

        ushort address = cpu.HL;
        foreach (byte b in data) machine.Memory.Write(address++, b);
        int end = index + 1 < tape.Blocks.Count ? tape.Blocks[index + 1].FirstPulse : tape.Pulses.Length;
        machine.Tape.Wind(end);
        RecordsServed++;
        Trace?.Invoke($"Tape block {index + 1}: sync &{sync:X2}, {data.Length} bytes to &{cpu.HL:X4}");
        if (sync == HeaderSync && data.Length > HeaderBlockNumber && data[HeaderBlockNumber] == 1)
            FileFound?.Invoke(HeaderName(data));

        return Return(cpu);
    }

    /// <summary>The file name in a header record: up to 16 characters, padded with nulls or spaces.</summary>
    private static string HeaderName(ReadOnlySpan<byte> header)
    {
        var name = new System.Text.StringBuilder();
        foreach (byte b in header[..HeaderNameLength])
            name.Append(b is >= 0x20 and < 0x7F ? (char)b : ' ');
        string text = name.ToString().Trim();
        return text.Length > 0 ? text : "(no name)";
    }

    /// <summary>Returns from the routine with carry set (success), as RET would.</summary>
    private bool Return(Z80Cpu cpu)
    {
        cpu.F = Success;
        var memory = machine.Memory;
        cpu.PC = (ushort)(memory.Read(cpu.SP) | memory.Read((ushort)(cpu.SP + 1)) << 8);
        cpu.SP += 2;
        return true;
    }

    /// <summary>
    /// The block holding the next firmware record with this sync byte (or any,
    /// if null), turning the tape over (putting the next side in) whenever
    /// one runs out first, as playing it would.
    /// </summary>
    private int? NextRecord(ref CdtImage tape, byte? sync)
    {
        while (true)
        {
            if (NextRecordOnTape(tape, sync, out bool runsOut) is { } index) return index;
            if (!runsOut || !machine.NextTape()) return null;
            tape = machine.Tape.Tape!;
        }
    }

    /// <summary>
    /// The block holding the next firmware record with this sync byte (or any,
    /// if null), from the tape's position: skipping records with other sync
    /// bytes, and stopping at anything that isn't a firmware record (the
    /// firmware would read the signal there). <paramref name="runsOut"/> is
    /// set if the tape ends first.
    /// </summary>
    private int? NextRecordOnTape(CdtImage tape, byte? sync, out bool runsOut)
    {
        runsOut = false;
        int position = machine.Tape.Position;
        for (int i = 0; i < tape.Blocks.Count; i++)
        {
            var block = tape.Blocks[i];
            int end = i + 1 < tape.Blocks.Count ? tape.Blocks[i + 1].FirstPulse : tape.Pulses.Length;
            if (end <= position) continue;                    // behind the tape head
            if (block.Kind is TapeBlockKind.Pause or TapeBlockKind.Other) continue;
            if (position > block.FirstPulse + block.PilotPulses - PilotNeeded) continue;   // too far in to catch
            if (block.Kind != TapeBlockKind.Data || TapeRecord.Segments(block) == 0) return null;
            if (sync is { } wanted && block.Data[0] != wanted) continue;
            return i;
        }
        runsOut = true;
        return null;
    }
}
