namespace CPCRaku.Core.Launch;

/// <summary>
/// Types the autostart command once the CPC is ready, and decides when the
/// software has started, so the front end can keep the screen blank (and run
/// at full speed) until then.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Waiting for the prompt:</b> until the firmware waits for a key
/// (<see cref="CpcMachine.HasWaitedForKey"/>), as BASIC does at
/// <c>Ready</c>, then a few frames more: a key pressed in the first frames
/// after that is lost (the 6128 needs 3, the 464 2).</item>
/// <item><b>Typing</b> the command.</item>
/// <item><b>Starting:</b> until the software changes the display (a mode or
/// CRTC change, or a colour BASIC wasn't showing) or waits for a key itself.
/// Failing that, once the disk and tape have been idle for 3 seconds (a
/// loader still reading files hasn't finished starting; an error message
/// will be showing),
/// or after 30 seconds whatever happens.
/// The firmware flashes pens 14 and 15 even at the prompt, so every colour
/// each pen shows while the command is typed counts as BASIC's.</item>
/// <item><b>Running.</b></item>
/// </list>
/// Times are emulated frames, so the result is the same at any speed.
/// </remarks>
public sealed class AutoStarter(string command)
{
    public enum Phase { WaitingForPrompt, Settling, Typing, Starting, Running }

    /// <summary>Give up waiting for the prompt after 10 seconds (it normally takes under one).</summary>
    public const int PromptTimeoutFrames = 500;

    /// <summary>Frames between the prompt appearing and typing, with room to spare.</summary>
    public const int SettleFrames = 10;

    /// <summary>Show the screen anyway once the disk has been idle this long.</summary>
    public const int DiskIdleFrames = 150;

    /// <summary>Show the screen anyway this long after the command was typed.</summary>
    public const int StartTimeoutFrames = 1500;

    private long _phaseStart;
    private long _crtcAndMode;
    private long _diskCommands, _diskActiveAt;

    /// <summary>For each pen, a bit for every hardware colour it has shown at the prompt.</summary>
    private readonly uint[] _promptInks = new uint[Video.GateArray.BorderPen + 1];

    public string Command { get; } = command;

    /// <summary>A notice to show the player as it starts, if any (see <see cref="AutoStartChoice.Notice"/>).</summary>
    public string? Notice { get; init; }

    public Phase Current { get; private set; } = Phase.WaitingForPrompt;

    /// <summary>True until the software has started: show a blank screen, and don't hold the pace.</summary>
    public bool Hidden => Current != Phase.Running;

    /// <summary>The frame the software was taken to have started (when the screen was shown).</summary>
    public long StartedAt { get; private set; }

    /// <summary>Characters the CPC keyboard couldn't type, once typing has begun.</summary>
    public string Skipped { get; private set; } = "";

    /// <summary>Call before each frame.</summary>
    public void BeforeFrame(CpcMachine machine)
    {
        if (Current is Phase.Settling or Phase.Typing) RecordInks(machine);
        if (Current == Phase.Starting && (machine.DiskActivity != _diskCommands || machine.Tape.Moving))
        {
            _diskCommands = machine.DiskActivity;
            _diskActiveAt = machine.Frame;
        }
        switch (Current)
        {
            case Phase.WaitingForPrompt when machine.HasWaitedForKey:
                Enter(Phase.Settling, machine);
                break;
            case Phase.Settling when machine.Frame - _phaseStart >= SettleFrames:
                Skipped = machine.Typing.Enqueue(Command);
                Enter(Phase.Typing, machine);
                break;
            case Phase.WaitingForPrompt when machine.Frame - _phaseStart > PromptTimeoutFrames:
                Enter(Phase.Running, machine);
                break;
            case Phase.Typing when !machine.Typing.IsTyping:
                _crtcAndMode = CrtcAndMode(machine);
                _diskCommands = machine.DiskActivity;
                _diskActiveAt = machine.Frame;
                machine.HasWaitedForKey = false;
                Enter(Phase.Starting, machine);
                break;
            case Phase.Starting when machine.HasWaitedForKey ||
                                     CrtcAndMode(machine) != _crtcAndMode ||
                                     HasNewInk(machine) ||
                                     machine.Frame - _diskActiveAt > DiskIdleFrames ||
                                     machine.Frame - _phaseStart > StartTimeoutFrames:
                Enter(Phase.Running, machine);
                break;
        }
    }

    private void Enter(Phase phase, CpcMachine machine)
    {
        Current = phase;
        _phaseStart = machine.Frame;
        if (phase == Phase.Running) StartedAt = machine.Frame;
    }

    private void RecordInks(CpcMachine machine)
    {
        for (int pen = 0; pen < _promptInks.Length; pen++) _promptInks[pen] |= 1u << machine.GateArray.Ink(pen);
    }

    private bool HasNewInk(CpcMachine machine)
    {
        for (int pen = 0; pen < _promptInks.Length; pen++)
            if ((_promptInks[pen] & (1u << machine.GateArray.Ink(pen))) == 0) return true;
        return false;
    }

    /// <summary>A fingerprint of the mode and CRTC registers 0 to 13.</summary>
    private static long CrtcAndMode(CpcMachine machine)
    {
        var hash = new HashCode();
        hash.Add(machine.GateArray.Mode);
        for (int r = 0; r <= 13; r++) hash.Add(machine.Crtc.Register(r));
        return hash.ToHashCode();
    }
}
