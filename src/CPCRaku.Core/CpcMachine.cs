using CPCRaku.Core.Audio;
using CPCRaku.Core.Files;
using CPCRaku.Core.Input;
using CPCRaku.Core.Io;
using CPCRaku.Core.Media;
using CPCRaku.Core.Memory;
using CPCRaku.Core.Storage;
using CPCRaku.Core.Video;
using Z80Core;

namespace CPCRaku.Core;

/// <summary>
/// A CPC 6128, 464 or 464 + DDI-1: the Z80, memory, gate array, CRTC, PPI, AY, keyboard
/// and (on the 6128 and with the DDI-1) the disk controller, stepped together one microsecond at
/// a time.
/// </summary>
/// <remarks>
/// <para><b>Timing.</b> The gate array holds the Z80 back so that memory
/// accesses line up with 1 µs boundaries, which makes every instruction take a
/// whole number of microseconds: see <see cref="CpcTiming"/>.</para>
/// <para><b>Interrupts.</b> The gate array's interrupt is level-triggered: it
/// stays raised until the CPU accepts it. Z80Core latches requests, so the
/// machine only makes one when the CPU will take it, and takes it at once with
/// <see cref="Z80Cpu.HandleInterruptIfPending"/>, so the gate array knows the
/// moment it's accepted. The instruction after an <c>EI</c> can't be
/// interrupted, as on a real Z80.</para>
/// </remarks>
public sealed class CpcMachine : IIoBus
{
    /// <summary>The length of a frame with the firmware's CRTC settings: 312 lines of 64 µs.</summary>
    public const int MicrosecondsPerFrame = 312 * 64;

    private const byte EiOpcode = 0xFB;

    /// <summary>KM WAIT CHAR's and KM WAIT KEY's entries in the firmware's RAM jumpblock.</summary>
    private const int KmWaitCharJump = 0xBB06, KmWaitKeyJump = 0xBB18;
    private const byte LowJumpOpcode = 0xCF;   // RST 1: a jump into the lower ROM

    private bool _afterEi;
    private int _keyWaitAddress = -1, _keyWaitAddress2 = -1;

    public CpcMachine(CpcModel model, SystemRoms roms)
    {
        Model = model;
        Memory = new CpcMemory(model.RamBanks(), roms.Os);
        Memory.InstallUpperRom(0, roms.Basic);
        if (roms.Amsdos is not null) Memory.InstallUpperRom(7, roms.Amsdos);

        GateArray = new GateArray(Memory);
        Crtc = new Crtc6845();
        Screen = new Screen(Memory, GateArray, Crtc);
        Ay = new Ay38912();
        Ppi = new Ppi8255(Ay, () => Crtc.Vsync);
        Ay.ReadPortA = () => Keyboard.ReadRow(Ppi.KeyboardRow);
        if (model.HasDiskDrive()) Fdc = new Fdc765();

        Crtc.HsyncStarted += GateArray.OnHsyncStarted;
        Crtc.HsyncEnded += GateArray.OnHsyncEnded;
        Crtc.VsyncStarted += GateArray.OnVsyncStarted;

        Cpu = new Z80Cpu { Mem = Memory, Io = this };
        Cpu.PreStep = Trap;
        Cassette = new CassetteTraps(this);
        ModelCheck = new ModelCheck(Memory, active: model != CpcModel.Cpc6128);
        Memory.ExtraMemoryIgnored = ModelCheck.ExtraMemorySelected;
        Reset();
    }

    public CpcModel Model { get; }
    public Z80Cpu Cpu { get; }
    public CpcMemory Memory { get; }
    public GateArray GateArray { get; }
    public Crtc6845 Crtc { get; }
    public Screen Screen { get; }
    public Ppi8255 Ppi { get; }
    public Ay38912 Ay { get; }

    /// <summary>The disk controller: the 6128's built-in one, the DDI-1's, or null on a plain 464.</summary>
    public Fdc765? Fdc { get; }

    /// <summary>The tape deck: the 464's built-in one, or one plugged into the 6128.</summary>
    public TapeDeck Tape { get; } = new();

    /// <summary>The tapes (or tape sides) given by <see cref="UseTapes"/>, in order.</summary>
    public IReadOnlyList<CdtImage> Tapes { get; private set; } = [];

    /// <summary>Which of <see cref="Tapes"/> is in the deck.</summary>
    public int CurrentTape { get; private set; }

    /// <summary>Called with the new tape's index when the next tape goes in by itself.</summary>
    public event Action<int>? TapeChanged;

    /// <summary>
    /// Raised once if the last tape runs out while the software is still
    /// reading it: for <see cref="RanOutFrames"/> frames the motor has stayed
    /// on at the end, the tape signal has been read with interrupts off, and
    /// no interrupt has been taken, as a loader waiting for more does.
    /// </summary>
    public event Action? TapesRanOut;

    /// <summary>
    /// Raised once if the software writes to tape itself, with its own routine
    /// rather than the firmware's: CPCRaku can't keep what it writes. It's
    /// taken as writing when the cassette output changes
    /// <see cref="OwnTapeWriteChanges"/> times with the motor on (about half a
    /// second's worth at the firmware's speed), with no record written
    /// through the firmware meanwhile.
    /// </summary>
    public event Action? TapeWriteLost;

    /// <summary>Cassette output changes, with the motor on, that count as the software writing to tape itself.</summary>
    public const int OwnTapeWriteChanges = 1000;

    private long _outChangesFrom = -1, _outRecordsFrom;
    private bool _writeLostReported;

    private void CheckOwnTapeWrites()
    {
        if (_writeLostReported) return;
        if (!Ppi.CassetteMotor || Cassette.RecordsWritten != _outRecordsFrom)
        {
            (_outChangesFrom, _outRecordsFrom) = (Ppi.CassetteOutChanges, Cassette.RecordsWritten);
            return;
        }
        if (Ppi.CassetteOutChanges - _outChangesFrom < OwnTapeWriteChanges) return;
        _writeLostReported = true;
        TapeWriteLost?.Invoke();
    }

    /// <summary>How long a loader must go on reading at the end of the last tape before <see cref="TapesRanOut"/>: 2 seconds.</summary>
    public const int RanOutFrames = 100;

    private long _tapeReads, _ranOutFrom = -1, _ranOutReads, _ranOutInterrupts;
    private bool _ranOutReported;

    /// <summary>
    /// Puts the first tape in the deck. When a tape plays to its end with the
    /// motor on, the next goes in, rewound: the next side, as a player would
    /// turn the tape over.
    /// </summary>
    public void UseTapes(IReadOnlyList<CdtImage> tapes)
    {
        if (tapes.Count == 0) return;
        Tapes = tapes;
        CurrentTape = 0;
        Tape.Insert(tapes[0]);
        _ranOutReported = false;
        Tape.Ended -= OnTapeEnded;
        Tape.Ended += OnTapeEnded;
    }

    /// <summary>
    /// The tape ran out with the motor on: the next side goes in, but waits
    /// for the CPC to read it. Gauntlet turns the motor on as it asks for
    /// side 2 and waits for SPACE; a side that played at once would be past
    /// its first block by then.
    /// </summary>
    private void OnTapeEnded() => NextTape(waitForPlay: true);

    /// <summary>Puts the next tape (or side) in, rewound. False if this was the last.</summary>
    internal bool NextTape(bool waitForPlay = false)
    {
        if (CurrentTape + 1 >= Tapes.Count) return false;
        CurrentTape++;
        Tape.Insert(Tapes[CurrentTape]);
        Tape.WaitingForPlay = waitForPlay;
        _ranOutReported = false;
        TapeChanged?.Invoke(CurrentTape);
        return true;
    }

    /// <summary>
    /// Puts a tape (or side) in for the player (Page Up and Page Down),
    /// rewound, waiting for the CPC to read it as a side that goes in by
    /// itself does.
    /// </summary>
    /// <param name="tape">An index into <see cref="Tapes"/>.</param>
    public void ChangeTape(int tape)
    {
        if ((uint)tape >= (uint)Tapes.Count) throw new ArgumentOutOfRangeException(nameof(tape));
        CurrentTape = tape;
        Tape.Insert(Tapes[tape]);
        Tape.WaitingForPlay = true;
        _ranOutReported = false;
        TapeChanged?.Invoke(tape);
    }

    /// <summary>Notices software on a 464 that seems to want a 6128.</summary>
    public ModelCheck ModelCheck { get; }

    /// <summary>The trap that reads firmware tape records from the tape image instantly.</summary>
    public CassetteTraps Cassette { get; }

    /// <summary>When false, tapes play through the signal only (for checking the hardware layer).</summary>
    public bool InstantTape { get; set; } = true;

    /// <summary>The traps serving files from a <see cref="FileStore"/>, once <see cref="UseFiles"/> has set them up.</summary>
    public AmsdosTraps? Files { get; private set; }

    /// <summary>
    /// Disk controller commands, file calls answered by the traps, and tape
    /// records read instantly: it changes whenever software loads anything by
    /// those routes. (A running tape motor is the other sign of loading.)
    /// </summary>
    public long DiskActivity => (Fdc?.CommandsExecuted ?? 0) + (Files?.CallsAnswered ?? 0) + Cassette.RecordsServed;
    public Keyboard Keyboard { get; } = new();
    public TypingQueue Typing { get; } = new();

    /// <summary>Microseconds run since reset.</summary>
    public long Microseconds { get; private set; }

    /// <summary>Frames run since reset.</summary>
    public long Frame { get; private set; }

    /// <summary>Interrupts the CPU has accepted since reset (300 a second, normally).</summary>
    public long InterruptsAccepted { get; private set; }

    /// <summary>
    /// Set when the firmware starts waiting for a key (KM WAIT CHAR or KM WAIT
    /// KEY), as BASIC does at its <c>Ready</c> prompt, except at the tape's
    /// "Press PLAY" prompt (which is answered by typing a key). Cleared by
    /// whoever is watching for it.
    /// </summary>
    /// <remarks>
    /// The routine's address comes from the firmware's own jumpblock in RAM,
    /// so it works with any OS ROM (&amp;1BBF on the 6128, &amp;1A3C on the 464).
    /// </remarks>
    public bool HasWaitedForKey { get; set; }

    /// <summary>The picture: <see cref="Video.Screen.Width"/> × <see cref="Video.Screen.Height"/>.</summary>
    public FrameBuffer Picture => Screen.Frame;

    /// <summary>Resets the machine, as the power switch would: RAM is cleared.</summary>
    public void Reset()
    {
        Memory.Reset();
        GateArray.Reset();
        Crtc.Reset();
        Ppi.Reset();
        Ay.Reset();
        Fdc?.Reset();
        Files?.Reset();
        ModelCheck.Reset();
        Cpu.Reset();
        _afterEi = false;
        _keyWaitAddress = _keyWaitAddress2 = -1;
        HasWaitedForKey = false;
        Microseconds = Frame = InterruptsAccepted = 0;
    }

    /// <summary>Puts a disk in drive A (0) or B (1).</summary>
    /// <exception cref="InvalidOperationException">The machine has no disk drives.</exception>
    public void InsertDisk(int drive, DskImage disk)
    {
        if (Fdc is null) throw new InvalidOperationException("The CPC 464 has no disk drive (the 464 + DDI-1 has).");
        Fdc.Drives[drive].Insert(disk);
    }

    /// <summary>The disks given by <see cref="UseDisks"/> or <see cref="UseFiles"/>, in order.</summary>
    public IReadOnlyList<DskImage> Disks { get; private set; } = [];

    /// <summary>Takes the game's disks, and puts the first in drive A.</summary>
    /// <exception cref="InvalidOperationException">The machine has no disk drives.</exception>
    public void UseDisks(IReadOnlyList<DskImage> disks)
    {
        if (Fdc is null) throw new InvalidOperationException("The CPC 464 has no disk drive (the 464 + DDI-1 has).");
        Disks = disks;
        if (disks.Count > 0) InsertDisk(0, disks[0]);
    }

    /// <summary>
    /// Serves files from the store through the AMSDOS traps, and keeps the
    /// store's current disk in drive A, so the two never disagree.
    /// </summary>
    /// <exception cref="InvalidOperationException">The machine has no disk drives.</exception>
    public AmsdosTraps UseFiles(FileStore store)
    {
        if (Fdc is null) throw new InvalidOperationException("The CPC 464 has no disk drive (the 464 + DDI-1 has).");
        Disks = store.Disks;
        Files = new AmsdosTraps(this, store);
        InsertDisk(0, store.Disks[store.CurrentDisk]);
        store.CurrentDiskChanged += disk => InsertDisk(0, store.Disks[disk]);
        Fdc.BeforeTransfer = Files.BeforeSectorAccess;
        return Files;
    }

    /// <summary>
    /// Runs until the monitor completes a frame (normally at VSYNC), or for two
    /// frames' time if it doesn't.
    /// </summary>
    public void RunFrame()
    {
        Typing.NextFrame(Keyboard);
        Keyboard.NotePresses();
        _keyWaitAddress = LowJumpTarget(KmWaitCharJump);
        _keyWaitAddress2 = LowJumpTarget(KmWaitKeyJump);
        Cassette.NextFrame();
        long target = Screen.FramesCompleted + 1;
        long limit = Microseconds + 2 * MicrosecondsPerFrame;
        while (Screen.FramesCompleted < target && Microseconds < limit) Step();
        Frame++;
        CheckTapesRanOut();
        CheckOwnTapeWrites();
        FrameCompleted?.Invoke();
    }

    private void CheckTapesRanOut()
    {
        bool atLastEnd = Tape.Tape is not null && Tape.Running && Tape.AtEnd && CurrentTape + 1 >= Tapes.Count;
        if (!atLastEnd || _ranOutReported)
        {
            _ranOutFrom = -1;
            return;
        }
        if (_ranOutFrom < 0 || InterruptsAccepted != _ranOutInterrupts)
        {
            (_ranOutFrom, _ranOutReads, _ranOutInterrupts) = (Frame, _tapeReads, InterruptsAccepted);
            return;
        }
        if (Frame - _ranOutFrom < RanOutFrames || _tapeReads == _ranOutReads) return;
        _ranOutReported = true;
        TapesRanOut?.Invoke();
    }

    /// <summary>Called at the end of each frame (the front end keeps written disks with it).</summary>
    public Action? FrameCompleted { get; set; }

    /// <summary>Runs one instruction, or accepts an interrupt. Returns the microseconds taken.</summary>
    public int Step()
    {
        int microseconds;
        if (GateArray.InterruptPending && Cpu.IFF1 && !_afterEi)
        {
            Cpu.RequestInterrupt();
            microseconds = (Cpu.HandleInterruptIfPending() + 3) >> 2;
            GateArray.AcknowledgeInterrupt();
            InterruptsAccepted++;
        }
        else
        {
            ushort pc = Cpu.PC;
            if (Cassette.AtPrompt())
            {
                // "Press PLAY then any key": the tape is always ready.
                if (Cassette.CanAnswerPrompt && !Typing.IsTyping) Typing.Enqueue(" ");
            }
            else if ((pc == _keyWaitAddress || pc == _keyWaitAddress2) && Memory.LowerRomEnabled) HasWaitedForKey = true;
            byte op = Memory.Read(pc);
            byte op2 = Memory.Read((ushort)(pc + 1)), op4 = Memory.Read((ushort)(pc + 3));
            _afterEi = !Cpu.Halted && op == EiOpcode;
            _ioAt = CpcTiming.IoMicroseconds(op, op2);
            int cycles = Cpu.Step();
            _ioAt = -1;
            microseconds = Cpu.Halted && cycles == 4 ? 1 : CpcTiming.Microseconds(op, op2, op4, cycles);
        }

        for (int i = _ticked; i < microseconds; i++) TickDevices();
        _ticked = 0;
        Tape.MotorOn = Ppi.CassetteMotor;
        Tape.Advance(microseconds);
        Ppi.CassetteIn = Tape.Level;
        Microseconds += microseconds;
        return microseconds;
    }

    /// <summary>
    /// The machine's own part of a save state: time, the tape in the deck,
    /// and what's watched for the notices. States are taken between frames.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_afterEi);
        w.Write(Microseconds);
        w.Write(Frame);
        w.Write(InterruptsAccepted);
        w.Write(HasWaitedForKey);
        w.Write(CurrentTape);
        w.Write(_tapeReads);
        w.Write(_ranOutFrom);
        w.Write(_ranOutReads);
        w.Write(_ranOutInterrupts);
        w.Write(_ranOutReported);
        w.Write(_outChangesFrom);
        w.Write(_outRecordsFrom);
        w.Write(_writeLostReported);
    }

    internal void LoadState(State.StateReader r)
    {
        _afterEi = r.ReadBoolean();
        Microseconds = r.ReadInt64();
        Frame = r.ReadInt64();
        InterruptsAccepted = r.ReadInt64();
        HasWaitedForKey = r.ReadBoolean();
        CurrentTape = r.ReadInt(0, Math.Max(Tapes.Count - 1, 0));
        _tapeReads = r.ReadInt64();
        _ranOutFrom = r.ReadInt64();
        _ranOutReads = r.ReadInt64();
        _ranOutInterrupts = r.ReadInt64();
        _ranOutReported = r.ReadBoolean();
        _outChangesFrom = r.ReadInt64();
        _outRecordsFrom = r.ReadInt64();
        _writeLostReported = r.ReadBoolean();
    }

    /// <summary>Called before each instruction: the model check, then the file traps, then the tape trap.</summary>
    private bool Trap()
    {
        ModelCheck.BeforeInstruction(Cpu);
        return (Files?.TryHandle() ?? false) || (InstantTape && Cassette.TryHandle());
    }

    /// <summary>Where a jumpblock entry goes in the lower ROM, once the firmware has set the jumpblock up (or -1).</summary>
    private int LowJumpTarget(int entry)
    {
        var bank = Memory.Bank(entry >> 14);
        int at = entry & 0x3FFF;
        if (bank[at] != LowJumpOpcode) return -1;
        return (bank[at + 1] | bank[at + 2] << 8) & 0x3FFF;
    }

    /// <summary>Moves the video and sound chips on one microsecond.</summary>
    private void TickDevices()
    {
        Screen.Tick();
        Crtc.Tick();
        Ay.Tick();
    }

    /// <summary>
    /// While an instruction runs: how many of its microseconds pass before its
    /// port access (see <see cref="CpcTiming.IoMicroseconds"/>); -1 otherwise.
    /// </summary>
    private int _ioAt = -1;

    /// <summary>The current instruction's microseconds the chips have already had.</summary>
    private int _ticked;

    /// <summary>
    /// Brings the chips up to the moment of the port access, so they see a
    /// write, and give a read, when the real machine's would.
    /// </summary>
    private void CatchUpForIo()
    {
        for (; _ticked < _ioAt; _ticked++) TickDevices();
    }

    // I/O ports are decoded by single address lines (active low), so one
    // access can reach several devices. See docs/developer/system-overview.md.

    public byte In(ushort port)
    {
        CatchUpForIo();
        if ((port & 0x0800) == 0)
        {
            int ppiPort = (port >> 8) & 3;
            if (ppiPort == 1 && !Cpu.IFF1)
            {
                Tape.BeingRead();
                _tapeReads++;
            }
            return Ppi.Read(ppiPort);
        }
        if ((port & 0x4000) == 0 && ((port >> 8) & 3) == 3) return Crtc.Read();
        if ((port & 0x0480) == 0 && Fdc is not null && (port & 0x0100) != 0)
            return (port & 1) == 0 ? Fdc.ReadStatus() : Fdc.ReadData();
        return 0xFF;
    }

    /// <summary>If set, sees every OUT (port, value) before the devices do, for debugging.</summary>
    public Action<ushort, byte>? OutTrace { get; set; }

    public void Out(ushort port, byte value)
    {
        CatchUpForIo();
        OutTrace?.Invoke(port, value);
        if ((port & 0xC000) == 0x4000) GateArray.Write(value);
        if ((port & 0x4000) == 0)
        {
            switch ((port >> 8) & 3)
            {
                case 0: Crtc.Select(value); break;
                case 1: Crtc.Write(value); break;
            }
        }
        if ((port & 0x2000) == 0) Memory.SelectUpperRom(value);
        if ((port & 0x0800) == 0) Ppi.Write((port >> 8) & 3, value);
        if ((port & 0x0480) == 0 && Fdc is not null)
        {
            // &FA7E: the motor; &FB7F: the controller's data register.
            if ((port & 0x0100) == 0) Fdc.MotorOn = (value & 1) != 0;
            else if ((port & 1) != 0) Fdc.WriteData(value);
        }
    }
}
