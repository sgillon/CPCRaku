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
/// A CPC 6128 or 464: the Z80, memory, gate array, CRTC, PPI, AY, keyboard
/// and (on the 6128) the disk controller, stepped together one microsecond at
/// a time.
/// </summary>
/// <remarks>
/// <para><b>Timing.</b> The gate array holds the Z80 back so that memory
/// accesses line up with 1 µs boundaries, which makes every instruction take a
/// whole number of microseconds. For now this rounds each instruction's
/// T-states up to the next multiple of 4. That's exact for most instructions
/// and a little fast for some (PUSH, for example, is 4 µs on a CPC but 11
/// T-states rounds to 3). An exact table can come with the demo-level accuracy
/// on the "Later" list.</para>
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

    /// <summary>KM WAIT CHAR's entry in the firmware's RAM jumpblock.</summary>
    private const int KmWaitCharJump = 0xBB06;
    private const byte LowJumpOpcode = 0xCF;   // RST 1: a jump into the lower ROM

    private bool _afterEi;
    private int _keyWaitAddress = -1;

    public CpcMachine(CpcModel model, SystemRoms roms)
    {
        Model = model;
        Memory = new CpcMemory(model == CpcModel.Cpc6128 ? 8 : 4, roms.Os);
        Memory.InstallUpperRom(0, roms.Basic);
        if (roms.Amsdos is not null) Memory.InstallUpperRom(7, roms.Amsdos);

        GateArray = new GateArray(Memory);
        Crtc = new Crtc6845();
        Screen = new Screen(Memory, GateArray, Crtc);
        Ay = new Ay38912();
        Ppi = new Ppi8255(Ay, () => Crtc.Vsync);
        Ay.ReadPortA = () => Keyboard.ReadRow(Ppi.KeyboardRow);
        if (model == CpcModel.Cpc6128) Fdc = new Fdc765();

        Crtc.HsyncStarted += GateArray.OnHsyncStarted;
        Crtc.HsyncEnded += GateArray.OnHsyncEnded;
        Crtc.VsyncStarted += GateArray.OnVsyncStarted;

        Cpu = new Z80Cpu { Mem = Memory, Io = this };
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

    /// <summary>The disk controller: the 6128's built-in one, or null on a 464.</summary>
    public Fdc765? Fdc { get; }

    /// <summary>The traps serving files from a <see cref="FileStore"/>, once <see cref="UseFiles"/> has set them up.</summary>
    public AmsdosTraps? Files { get; private set; }

    /// <summary>
    /// Disk controller commands plus file calls answered by the traps: it
    /// changes whenever software uses the disk, by either route.
    /// </summary>
    public long DiskActivity => (Fdc?.CommandsExecuted ?? 0) + (Files?.CallsAnswered ?? 0);
    public Keyboard Keyboard { get; } = new();
    public TypingQueue Typing { get; } = new();

    /// <summary>Microseconds run since reset.</summary>
    public long Microseconds { get; private set; }

    /// <summary>Frames run since reset.</summary>
    public long Frame { get; private set; }

    /// <summary>Interrupts the CPU has accepted since reset (300 a second, normally).</summary>
    public long InterruptsAccepted { get; private set; }

    /// <summary>
    /// Set when the firmware starts waiting for a key (KM WAIT CHAR), as BASIC
    /// does at its <c>Ready</c> prompt. Cleared by whoever is watching for it.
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
        Cpu.Reset();
        _afterEi = false;
        _keyWaitAddress = -1;
        HasWaitedForKey = false;
        Microseconds = Frame = InterruptsAccepted = 0;
    }

    /// <summary>Puts a disk in drive A (0) or B (1).</summary>
    /// <exception cref="InvalidOperationException">The machine has no disk drives.</exception>
    public void InsertDisk(int drive, DskImage disk)
    {
        if (Fdc is null) throw new InvalidOperationException("The CPC 464 has no disk drive.");
        Fdc.Drives[drive].Insert(disk);
    }

    /// <summary>
    /// Serves files from the store through the AMSDOS traps, and keeps the
    /// store's current disk in drive A, so the two never disagree.
    /// </summary>
    /// <exception cref="InvalidOperationException">The machine has no disk drives.</exception>
    public AmsdosTraps UseFiles(FileStore store)
    {
        if (Fdc is null) throw new InvalidOperationException("The CPC 464 has no disk drive.");
        Files = new AmsdosTraps(this, store);
        InsertDisk(0, store.Disks[store.CurrentDisk]);
        store.CurrentDiskChanged += disk => InsertDisk(0, store.Disks[disk]);
        Fdc.BeforeTransfer = Files.BeforeSectorAccess;
        Cpu.PreStep = Files.TryHandle;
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
        _keyWaitAddress = FindKeyWaitAddress();
        long target = Screen.FramesCompleted + 1;
        long limit = Microseconds + 2 * MicrosecondsPerFrame;
        while (Screen.FramesCompleted < target && Microseconds < limit) Step();
        Frame++;
        FrameCompleted?.Invoke();
    }

    /// <summary>Called at the end of each frame (the front end keeps written disks with it).</summary>
    public Action? FrameCompleted { get; set; }

    /// <summary>Runs one instruction, or accepts an interrupt. Returns the microseconds taken.</summary>
    public int Step()
    {
        int cycles;
        if (GateArray.InterruptPending && Cpu.IFF1 && !_afterEi)
        {
            Cpu.RequestInterrupt();
            cycles = Cpu.HandleInterruptIfPending();
            GateArray.AcknowledgeInterrupt();
            InterruptsAccepted++;
        }
        else
        {
            if (Cpu.PC == _keyWaitAddress && Memory.LowerRomEnabled) HasWaitedForKey = true;
            _afterEi = !Cpu.Halted && Memory.Read(Cpu.PC) == EiOpcode;
            cycles = Cpu.Step();
        }

        int microseconds = (cycles + 3) >> 2;
        for (int i = 0; i < microseconds; i++)
        {
            Screen.Tick();
            Crtc.Tick();
            Ay.Tick();
        }
        Microseconds += microseconds;
        return microseconds;
    }

    /// <summary>Where KM WAIT CHAR is in the lower ROM, once the firmware has set up its jumpblock.</summary>
    private int FindKeyWaitAddress()
    {
        var bank = Memory.Bank(KmWaitCharJump >> 14);
        int at = KmWaitCharJump & 0x3FFF;
        if (bank[at] != LowJumpOpcode) return -1;
        return (bank[at + 1] | bank[at + 2] << 8) & 0x3FFF;
    }

    // I/O ports are decoded by single address lines (active low), so one
    // access can reach several devices. See docs/developer/system-overview.md.

    public byte In(ushort port)
    {
        if ((port & 0x0800) == 0) return Ppi.Read((port >> 8) & 3);
        if ((port & 0x4000) == 0 && ((port >> 8) & 3) == 3) return Crtc.Read();
        if ((port & 0x0480) == 0 && Fdc is not null && (port & 0x0100) != 0)
            return (port & 1) == 0 ? Fdc.ReadStatus() : Fdc.ReadData();
        return 0xFF;
    }

    /// <summary>If set, sees every OUT (port, value) before the devices do, for debugging.</summary>
    public Action<ushort, byte>? OutTrace { get; set; }

    public void Out(ushort port, byte value)
    {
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
