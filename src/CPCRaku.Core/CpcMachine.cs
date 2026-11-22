using CPCRaku.Core.Audio;
using CPCRaku.Core.Input;
using CPCRaku.Core.Io;
using CPCRaku.Core.Memory;
using CPCRaku.Core.Video;
using Z80Core;

namespace CPCRaku.Core;

/// <summary>
/// A CPC 6128 or 464: the Z80, memory, gate array, CRTC, PPI, AY and keyboard,
/// stepped together one microsecond at a time.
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

    private bool _afterEi;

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
    public Keyboard Keyboard { get; } = new();
    public TypingQueue Typing { get; } = new();

    /// <summary>Microseconds run since reset.</summary>
    public long Microseconds { get; private set; }

    /// <summary>Frames run since reset.</summary>
    public long Frame { get; private set; }

    /// <summary>Interrupts the CPU has accepted since reset (300 a second, normally).</summary>
    public long InterruptsAccepted { get; private set; }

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
        Cpu.Reset();
        _afterEi = false;
        Microseconds = Frame = InterruptsAccepted = 0;
    }

    /// <summary>
    /// Runs until the monitor completes a frame (normally at VSYNC), or for two
    /// frames' time if it doesn't.
    /// </summary>
    public void RunFrame()
    {
        Typing.NextFrame(Keyboard);
        long target = Screen.FramesCompleted + 1;
        long limit = Microseconds + 2 * MicrosecondsPerFrame;
        while (Screen.FramesCompleted < target && Microseconds < limit) Step();
        Frame++;
    }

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
            _afterEi = !Cpu.Halted && Memory.Read(Cpu.PC) == EiOpcode;
            cycles = Cpu.Step();
        }

        int microseconds = (cycles + 3) >> 2;
        for (int i = 0; i < microseconds; i++)
        {
            Screen.Tick();
            Crtc.Tick();
        }
        Microseconds += microseconds;
        return microseconds;
    }

    // I/O ports are decoded by single address lines (active low), so one
    // access can reach several devices. See docs/developer/system-overview.md.

    public byte In(ushort port)
    {
        if ((port & 0x0800) == 0) return Ppi.Read((port >> 8) & 3);
        if ((port & 0x4000) == 0 && ((port >> 8) & 3) == 3) return Crtc.Read();
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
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
    }
}
