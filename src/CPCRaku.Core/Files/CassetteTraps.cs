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
/// <para>With <see cref="Saves"/> set, files the firmware saves are kept
/// too: the trap on the record writer (CAS WRITE, &amp;BC9E) hands each record
/// to <see cref="TapeSaves"/> instead of the tape. When CAS IN OPEN asks for a
/// file by a name that has been saved, the saved file's records are read
/// first, ahead of the tape's.</para>
/// <para>Copies of tape routines in the software's own memory (see
/// <see cref="TapeRoutines"/>) are found every few frames and trapped too:
/// saves through them are kept as blocks, and loads are answered from the
/// saved blocks when the tape has nothing that fits (the tape itself plays
/// to them as normal).</para>
/// </remarks>
public sealed class CassetteTraps(CpcMachine machine)
{
    /// <summary>CAS READ's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasRead = 0xBCA1;

    /// <summary>CAS WRITE's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasWrite = 0xBC9E;

    /// <summary>CAS IN OPEN's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasInOpen = 0xBC77;

    /// <summary>CAS OUT OPEN's entry in the firmware's RAM jumpblock.</summary>
    public const ushort CasOutOpen = 0xBC8C;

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

    private int _reader = -1, _motorWait = -1, _writer = -1, _inOpen = -1, _outOpen = -1;

    /// <summary>How often memory is searched for copies of tape routines, in frames.</summary>
    private const int ScanEvery = 10;
    private int _scanIn;
    private readonly Dictionary<ushort, TapeRoutine> _routines = [];
    private readonly bool[] _routineAt = new bool[0x10000];

    /// <summary>The saved file being read in place of the tape, and the next of its blocks.</summary>
    private IReadOnlyList<TapeBlock>? _saved;
    private string? _savedName;   // the name it was found by, for save states
    private int _savedNext;

    /// <summary>True if the last file opened was for writing.</summary>
    private bool _writing;

    /// <summary>
    /// Where files saved to tape are kept, and found again; null to let
    /// them go, as a real tape deck with no tape in would.
    /// </summary>
    public TapeSaves? Saves { get; set; }

    /// <summary>Records written to <see cref="Saves"/>.</summary>
    public long RecordsWritten { get; private set; }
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
        if ((Saves is not null || machine.Tape.Tape is not null) && --_scanIn <= 0)
        {
            _scanIn = ScanEvery;
            FindRoutines();
        }
        int waitKey = LowJumpTarget(KmWaitKey);
        if (waitKey != _promptFor)
        {
            _promptFor = waitKey;
            _promptReturn = waitKey < 0 ? -1 : FindPrompt(machine.Memory.LowerRom, waitKey);
        }
        _reader = LowJumpTarget(CasRead);
        _writer = LowJumpTarget(CasWrite);
        _inOpen = LowJumpTarget(CasInOpen);
        _outOpen = LowJumpTarget(CasOutOpen);
        _motorWait = -1;
        if (LowJumpTarget(CasStartMotor) is var start and >= 0 and < 0x3FC0)
        {
            var rom = machine.Memory.LowerRom;
            if (rom[start + 0x1C] == 0x01 && rom[start + 0x1D] == 0xC8 && rom[start + 0x1E] == 0x00 && rom[start + 0x20] == 0xCC)
                _motorWait = rom[start + 0x21] | rom[start + 0x22] << 8;
        }
    }

    /// <summary>The copies of tape routines found in memory at the last search.</summary>
    public IReadOnlyCollection<TapeRoutine> Routines => _routines.Values;

    /// <summary>Searches the RAM for copies of tape routines, and traps them.</summary>
    public void FindRoutines()
    {
        foreach (ushort entry in _routines.Keys) _routineAt[entry] = false;
        var found = TapeRoutines.FindAll(a => machine.Memory.ReadRam((ushort)a));
        var before = _routines.Values.ToHashSet();
        _routines.Clear();
        foreach (var routine in found)
        {
            _routines[routine.Entry] = routine;
            _routineAt[routine.Entry] = true;
            if (!before.Contains(routine)) Trace?.Invoke($"Tape routine found: {routine.Kind} at &{routine.Entry:X4}");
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
    /// True if the cassette prompt can be answered for the player: there's a
    /// tape in, or the file is being saved (and kept), or read from the saves.
    /// </summary>
    public bool CanAnswerPrompt => machine.Tape.Tape is not null || (Saves is not null && (_writing || _saved is not null));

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
        int pc = cpu.PC;
        if (_routineAt[pc] && HandleRoutine(cpu)) return true;
        if ((pc != _reader && pc != _motorWait && pc != _writer && pc != _inOpen && pc != _outOpen)
            || !machine.Memory.LowerRomEnabled) return false;
        if (pc == _inOpen || pc == _outOpen)
        {
            NoteOpen(cpu, pc == _outOpen);
            return false;   // the firmware carries on
        }
        if (pc == _writer) return Saves is not null && cpu.DE != 0 && Write(cpu);
        if (pc == _motorWait && Saves is not null && _writing) return Return(cpu);   // no tape to get up to speed
        if (_saved is not null && (pc == _motorWait || ReadSaved(cpu))) return Return(cpu);
        if (pc == _motorWait)
        {
            // No need to wait for the tape to get up to speed if the next
            // record is read instantly, or there's no tape (but there are saves).
            if (machine.Tape.Tape is not { } tape) return Saves is not null && Return(cpu);
            if (NextRecord(ref tape, null) is null) return false;
            return Return(cpu);
        }
        return cpu.DE != 0 && (ReadFromTape(cpu) || ReadSavedBlock(cpu));
    }

    /// <summary>
    /// Where a read or write through the firmware has got to, for a save
    /// state. Copies of tape routines aren't kept: they're found again in
    /// memory as the state is loaded.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_reader);
        w.Write(_motorWait);
        w.Write(_writer);
        w.Write(_inOpen);
        w.Write(_outOpen);
        w.Write(_scanIn);
        w.WriteOptional(_saved is null ? null : _savedName);
        w.Write(_savedNext);
        w.Write(_writing);
        w.Write(RecordsWritten);
        w.Write(_promptFor);
        w.Write(_promptReturn);
        w.Write(RecordsServed);
    }

    internal void LoadState(State.StateReader r)
    {
        _reader = r.ReadInt32();
        _motorWait = r.ReadInt32();
        _writer = r.ReadInt32();
        _inOpen = r.ReadInt32();
        _outOpen = r.ReadInt32();
        _scanIn = r.ReadInt32();
        _savedName = r.ReadOptional();
        _saved = _savedName is null ? null : Saves?.Find(_savedName);
        _savedNext = r.ReadInt32();
        _writing = r.ReadBoolean();
        RecordsWritten = r.ReadInt64();
        _promptFor = r.ReadInt32();
        _promptReturn = r.ReadInt32();
        RecordsServed = r.ReadInt64();
        FindRoutines();
    }

    /// <summary>
    /// At a copy of a tape routine, if it's still there as the CPU sees it:
    /// keeps a save, or answers a load. False to let the routine run.
    /// </summary>
    private bool HandleRoutine(Z80Cpu cpu)
    {
        var routine = _routines[cpu.PC];
        if (TapeRoutines.Match(a => machine.Memory.Read((ushort)a), routine.FoundAt) != routine) return false;
        if ((cpu.PC == _reader || cpu.PC == _writer) && machine.Memory.LowerRomEnabled) return false;   // the firmware's own
        switch (routine.Kind)
        {
            case TapeRoutineKind.FirmwareWrite:
                return Saves is not null && cpu.DE != 0 && Write(cpu);
            case TapeRoutineKind.FirmwareRead:
                // Only saved blocks: the tape plays to the copy as normal. Copies
                // are often in protected loaders, and Elite's game, read from its
                // tape instantly, crashes as it starts.
                return cpu.DE != 0 && !TapeHasRecord(cpu) && ReadSavedBlock(cpu);
            case TapeRoutineKind.SpectrumSave:
                if (Saves is null || cpu.DE == 0) return false;
                var data = new byte[cpu.DE];
                for (int i = 0; i < data.Length; i++) data[i] = machine.Memory.ReadRam((ushort)(cpu.IX + i));
                Saves.WriteBlock(TapeBlockFormat.Spectrum, cpu.A, cpu.IX, data);
                RecordsWritten++;
                Trace?.Invoke($"Spectrum-style block written: flag &{cpu.A:X2}, {data.Length} bytes from &{cpu.IX:X4}");
                return Return(cpu);
            case TapeRoutineKind.SpectrumLoad:
                return SpectrumLoad(cpu, routine);
            default:
                return false;
        }
    }

    /// <summary>
    /// A Spectrum-style load of a block that was saved: the bytes go in (or,
    /// to verify, are compared), and the routine carries on from the end of
    /// its byte loop, as if it had read them all. Left to run if the tape's
    /// next block fits the load: the tape comes first.
    /// </summary>
    private bool SpectrumLoad(Z80Cpu cpu, TapeRoutine routine)
    {
        if (Saves is null || cpu.DE == 0) return false;
        if (NextSignal() is { } next && (next.Kind != TapeBlockKind.Data || (next.Data.Length == cpu.DE + 2 && next.Data[0] == cpu.A)))
            return false;   // the tape's next block may be the one: let the routine read it
        if (Saves.FindBlock(TapeBlockFormat.Spectrum, cpu.A, cpu.IX, cpu.DE) is not { } data) return false;

        bool load = (cpu.F & Z80Cpu.FLAG_C) != 0;
        bool same = true;
        for (int i = 0; i < data.Length; i++)
        {
            ushort address = (ushort)(cpu.IX + i);
            if (load) machine.Memory.Write(address, data[i]);
            else same &= machine.Memory.Read(address) == data[i];
        }
        Trace?.Invoke($"Saved Spectrum-style block: flag &{cpu.A:X2}, {data.Length} bytes to &{cpu.IX:X4}");
        RecordsServed++;
        cpu.IX = (ushort)(cpu.IX + data.Length);
        cpu.DE = 0;
        cpu.H = (byte)(same ? 0 : 1);        // the checksum so far: 0 when every byte is right
        if (routine.Pushed >= 0)
        {
            cpu.SP -= 2;
            machine.Memory.Write(cpu.SP, (byte)routine.Pushed);
            machine.Memory.Write((ushort)(cpu.SP + 1), (byte)(routine.Pushed >> 8));
        }
        cpu.PC = routine.End;
        return true;
    }

    /// <summary>True if the tape's next record with the sync byte asked for fits the read (<c>DE</c> bytes).</summary>
    private bool TapeHasRecord(Z80Cpu cpu) =>
        machine.Tape.Tape is { } tape && NextRecordOnTape(tape, cpu.A, out _) is { } index
        && TapeRecord.Read(tape.Blocks[index], cpu.A, cpu.DE) is not null;

    /// <summary>The next block ahead of the tape head that holds a signal (not a pause), if there's a tape in.</summary>
    private TapeBlock? NextSignal()
    {
        if (machine.Tape.Tape is not { } tape) return null;
        int position = machine.Tape.Position;
        for (int i = 0; i < tape.Blocks.Count; i++)
        {
            var block = tape.Blocks[i];
            int end = i + 1 < tape.Blocks.Count ? tape.Blocks[i + 1].FirstPulse : tape.Pulses.Length;
            if (end > position && block.Kind is not (TapeBlockKind.Pause or TapeBlockKind.Other)) return block;
        }
        return null;
    }

    /// <summary>
    /// A record read from a block saved without a header, when the tape had
    /// none that fits: the same sync byte, address and length as were saved.
    /// Not while the tape's next block is a signal CPCRaku can't read, as a
    /// direct recording: the software may be reading that.
    /// </summary>
    private bool ReadSavedBlock(Z80Cpu cpu)
    {
        if (NextSignal() is { Kind: not TapeBlockKind.Data }) return false;
        if (Saves?.FindBlock(TapeBlockFormat.Firmware, cpu.A, cpu.HL, cpu.DE) is not { } data) return false;
        ushort address = cpu.HL;
        foreach (byte b in data) machine.Memory.Write(address++, b);
        RecordsServed++;
        Trace?.Invoke($"Saved block: sync &{cpu.A:X2}, {data.Length} bytes to &{cpu.HL:X4}");
        return Return(cpu);
    }

    /// <summary>
    /// Reads the record asked for (sync byte <c>A</c>, <c>DE</c> bytes to
    /// <c>HL</c>) from the tape, if its next record with that sync fits, and
    /// returns as the firmware would.
    /// </summary>
    private bool ReadFromTape(Z80Cpu cpu)
    {
        if (machine.Tape.Tape is not { } tape) return false;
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

    /// <summary>
    /// CAS IN OPEN or CAS OUT OPEN: for a read, finds a saved file with the
    /// name asked for (<c>B</c> characters at <c>HL</c>). A read with no name
    /// takes the next file on the tape, as the firmware does.
    /// </summary>
    private void NoteOpen(Z80Cpu cpu, bool forWriting)
    {
        _writing = forWriting;
        _saved = null;
        _savedNext = 0;
        if (forWriting || Saves is null || cpu.B == 0) return;
        var name = new char[cpu.B];
        for (int i = 0; i < name.Length; i++) name[i] = (char)(machine.Memory.ReadRam((ushort)(cpu.HL + i)) & 0x7F);
        _savedName = new string(name);
        _saved = Saves.Find(_savedName);
        if (_saved is not null) Trace?.Invoke($"Reading {new string(name).TrimEnd()} from the tape saves");
    }

    /// <summary>
    /// Reads the record asked for from the saved file: its next record with
    /// that sync byte. Once it has none left, the tape takes over again.
    /// </summary>
    private bool ReadSaved(Z80Cpu cpu)
    {
        if (cpu.DE == 0) return false;
        byte sync = cpu.A;
        for (; _savedNext < _saved!.Count; _savedNext++)
        {
            if (TapeRecord.Read(_saved[_savedNext], sync, cpu.DE) is not { } data) continue;
            ushort address = cpu.HL;
            foreach (byte b in data) machine.Memory.Write(address++, b);
            _savedNext++;
            RecordsServed++;
            Trace?.Invoke($"Saved block {_savedNext}: sync &{sync:X2}, {data.Length} bytes to &{cpu.HL:X4}");
            return true;
        }
        _saved = null;
        return false;
    }

    /// <summary>CAS WRITE: hands the record (<c>DE</c> bytes at <c>HL</c>, sync byte <c>A</c>) to the saves.</summary>
    private bool Write(Z80Cpu cpu)
    {
        var data = new byte[cpu.DE];
        for (int i = 0; i < data.Length; i++) data[i] = machine.Memory.ReadRam((ushort)(cpu.HL + i));   // the firmware reads the RAM, whatever ROM is over it
        Saves!.Write(cpu.A, cpu.HL, data);
        RecordsWritten++;
        Trace?.Invoke($"Tape record written: sync &{cpu.A:X2}, {data.Length} bytes from &{cpu.HL:X4}");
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
