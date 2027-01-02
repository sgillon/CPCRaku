using CPCRaku.Core.Media;

namespace CPCRaku.Core.Storage;

/// <summary>
/// A tape deck with PLAY always pressed: while the CPC's motor relay is on,
/// the tape moves and its signal reaches the cassette input.
/// </summary>
/// <remarks>
/// The motor doesn't follow the relay instantly: the tape starts or stops
/// only once the relay has stayed changed for <see cref="MotorDelay"/>
/// microseconds. Laser Squad sets the motor bit for a couple of
/// milliseconds every frame while it waits at its menus; with an instant
/// motor the tape crept on past the scenario the player then chose. (The
/// firmware's keyboard scan also clears the bit for a moment while the tape
/// is running.)
/// <para>Time is kept in half T-states of the 3.5 MHz clock that CDT timings use, so
/// each CPC microsecond is exactly 7 of them.</para>
/// </remarks>
public sealed class TapeDeck
{
    private const int HalfTStatesPerMicrosecond = 7;

    /// <summary>How long the relay must stay changed before the tape starts or stops: 20 ms.</summary>
    public const int MotorDelay = 20_000;

    private int _relayChangedFor;   // microseconds the relay has differed from Running

    private TapePulse[] _pulses = [];
    private int _index;
    private long _intoPulse;   // half T-states into the current pulse

    /// <summary>The tape in the deck, or null if it's empty.</summary>
    public CdtImage? Tape { get; private set; }

    /// <summary>The motor relay (PPI port C bit 4).</summary>
    public bool MotorOn { get; set; }

    /// <summary>True while the motor runs: the relay has been on for <see cref="MotorDelay"/> (and not off as long since).</summary>
    public bool Running { get; private set; }

    /// <summary>
    /// True while PLAY is up: a side that went in by itself waits at its
    /// start until the CPC reads the tape (<see cref="BeingRead"/>), as a
    /// player turning a tape over presses PLAY when the game is ready for it.
    /// </summary>
    public bool WaitingForPlay { get; set; }

    /// <summary>True while the tape is moving: the motor's running and PLAY is down.</summary>
    public bool Moving => Running && !WaitingForPlay;

    /// <summary>
    /// Called when the CPC reads the cassette input with interrupts off, as
    /// loaders do (a game waiting for the frame flyback reads the same port,
    /// but with interrupts on): presses PLAY.
    /// </summary>
    public void BeingRead() => WaitingForPlay = false;

    /// <summary>The signal at the tape head: low when the tape is stopped, ended or absent.</summary>
    public bool Level { get; private set; }

    /// <summary>Where the tape is: the pulse being played (the length of <see cref="CdtImage.Pulses"/> at the end).</summary>
    public int Position => _index;

    /// <summary>True when the tape has played to its end.</summary>
    public bool AtEnd => _index >= _pulses.Length;

    /// <summary>Microseconds the tape has moved for, since it was inserted.</summary>
    public long MicrosecondsPlayed { get; private set; }

    /// <summary>Called whenever the tape is at its end with the motor on (so repeatedly, until something changes).</summary>
    public event Action? Ended;

    /// <summary>Puts a tape in, rewound to the start.</summary>
    public void Insert(CdtImage tape)
    {
        Tape = tape;
        _pulses = tape.Pulses;
        Wind(0);
    }

    public void Eject()
    {
        Tape = null;
        _pulses = [];
        Wind(0);
    }

    /// <summary>Winds the tape to the start of a pulse (0 for the start of the tape).</summary>
    public void Wind(int pulse)
    {
        WaitingForPlay = false;
        _index = Math.Clamp(pulse, 0, _pulses.Length);
        _intoPulse = 0;
        Level = false;
    }

    /// <summary>Where the tape is and what the motor's doing (the tape itself is the machine's to keep).</summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_relayChangedFor);
        w.Write(_index);
        w.Write(_intoPulse);
        w.Write(MotorOn);
        w.Write(Running);
        w.Write(WaitingForPlay);
        w.Write(Level);
        w.Write(MicrosecondsPlayed);
    }

    internal void LoadState(State.StateReader r, CdtImage? tape)
    {
        Tape = tape;
        _pulses = tape?.Pulses ?? [];
        _relayChangedFor = r.ReadInt32();
        _index = r.ReadInt(0, _pulses.Length);
        _intoPulse = r.ReadInt64();
        MotorOn = r.ReadBoolean();
        Running = r.ReadBoolean();
        WaitingForPlay = r.ReadBoolean();
        Level = r.ReadBoolean();
        MicrosecondsPlayed = r.ReadInt64();
    }

    /// <summary>Moves the tape on, if the motor is running (and keeps track of the relay).</summary>
    public void Advance(int microseconds)
    {
        if (MotorOn == Running) _relayChangedFor = 0;
        else if ((_relayChangedFor += microseconds) >= MotorDelay)
        {
            Running = MotorOn;
            microseconds = _relayChangedFor - MotorDelay;   // the rest of the step
            _relayChangedFor = 0;
        }
        if (!Running || WaitingForPlay || _pulses.Length == 0)
        {
            Level = false;
            return;
        }
        if (_index >= _pulses.Length)
        {
            // At the end (perhaps wound there by the instant trap): the
            // motor's on, so the CPC wants more of the tape.
            Level = false;
            Ended?.Invoke();
            return;
        }
        MicrosecondsPlayed += microseconds;
        _intoPulse += microseconds * HalfTStatesPerMicrosecond;
        while (_index < _pulses.Length && _intoPulse >= _pulses[_index].TStates * 2L)
        {
            _intoPulse -= _pulses[_index].TStates * 2L;
            _index++;
        }
        if (_index < _pulses.Length)
        {
            Level = _pulses[_index].High;
            return;
        }
        Level = false;
        Ended?.Invoke();
    }
}
