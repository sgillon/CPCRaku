namespace CPCRaku.Core.Audio;

/// <summary>
/// The AY-3-8912 sound chip at 1 MHz, reached through the PPI: three square
/// wave tones, a noise generator and an envelope, mixed to stereo as the
/// CPC's stereo socket wires them (A left, B both, C right) and resampled to
/// 48 kHz. Its I/O port reads the keyboard (register 14).
/// </summary>
/// <remarks>
/// <see cref="Tick"/> runs once a microsecond, so volume changes in the
/// middle of a frame (sampled speech and drums) are heard. See
/// docs/developer/ay-3-8912.md.
/// </remarks>
public sealed class Ay38912
{
    public const int ClockHz = 1_000_000;
    public const int SampleRate = 48_000;

    /// <summary>The generators step every 8 clocks: a tone's half period is <c>period</c> steps.</summary>
    private const int ClocksPerStep = 8;
    private const int StepsPerSecond = ClockHz / ClocksPerStep;

    /// <summary>Samples kept for the front end (a second's worth, stereo); older ones are dropped.</summary>
    private const int BufferSamples = SampleRate * 2;

    /// <summary>The bits each register keeps.</summary>
    private static readonly byte[] Masks =
        [0xFF, 0x0F, 0xFF, 0x0F, 0xFF, 0x0F, 0x1F, 0xFF, 0x1F, 0x1F, 0x1F, 0xFF, 0xFF, 0x0F, 0xFF, 0xFF];

    /// <summary>
    /// The 16 output levels, from measurements of a real AY-3-8910 (as MAME
    /// uses them): roughly 3 dB a step.
    /// </summary>
    public static readonly float[] Levels =
    [
        0.0000f, 0.0106f, 0.0150f, 0.0222f, 0.0320f, 0.0466f, 0.0665f, 0.1039f,
        0.1237f, 0.1986f, 0.2803f, 0.3548f, 0.4702f, 0.6030f, 0.7530f, 1.0000f,
    ];

    private readonly byte[] _r = new byte[16];

    // Generators.
    private readonly int[] _toneCount = new int[3];
    private readonly bool[] _toneHigh = new bool[3];
    private int _noiseCount, _noiseShift = 1;
    private bool _noiseHigh;
    private int _envelopeCount, _envelopeStep, _envelopeAttack;
    private bool _envelopeHold, _envelopeAlternate, _envelopeHolding;
    private int _clock;

    // Resampling: each output sample averages the steps that fall within it.
    private float _sumLeft, _sumRight;
    private int _sumCount, _samplePhase;
    private float _dcLeft, _dcRight, _lastLeft, _lastRight;
    private readonly float[] _buffer = new float[BufferSamples];
    private int _buffered;

    /// <summary>Reads the I/O port: the CPC wires it to the keyboard row the PPI has selected.</summary>
    public Func<byte> ReadPortA { get; set; } = () => 0xFF;

    public int SelectedRegister { get; private set; }

    public byte Register(int index) => _r[index];

    /// <summary>Stereo samples (left, right) waiting to be collected.</summary>
    public int BufferedSamples => _buffered;

    public void Reset()
    {
        Array.Clear(_r);
        SelectedRegister = 0;
        Array.Clear(_toneCount);
        Array.Clear(_toneHigh);
        _noiseCount = 0;
        _noiseShift = 1;
        _noiseHigh = false;
        _envelopeCount = _envelopeStep = _envelopeAttack = 0;
        _envelopeHold = _envelopeAlternate = _envelopeHolding = false;
        _clock = 0;
        _sumLeft = _sumRight = 0;
        _sumCount = _samplePhase = 0;
        _dcLeft = _dcRight = _lastLeft = _lastRight = 0;
        _buffered = 0;
    }

    public void Select(byte value)
    {
        // Register numbers above 15 deselect the chip; keep the last valid one.
        if (value < 16) SelectedRegister = value;
    }

    public void Write(byte value)
    {
        _r[SelectedRegister] = (byte)(value & Masks[SelectedRegister]);
        if (SelectedRegister == 13) StartEnvelope(_r[13]);
    }

    public byte Read() => SelectedRegister switch
    {
        // Register 7 bit 6 clear: port A is an input (as the firmware sets it).
        14 => (_r[7] & 0x40) == 0 ? ReadPortA() : _r[14],
        15 => (_r[7] & 0x80) == 0 ? (byte)0xFF : _r[15],
        _ => _r[SelectedRegister],
    };

    /// <summary>Copies out the samples made so far (interleaved left, right) and clears them.</summary>
    public int ReadSamples(Span<float> destination)
    {
        int count = Math.Min(_buffered, destination.Length & ~1);
        _buffer.AsSpan(0, count).CopyTo(destination);
        _buffer.AsSpan(count, _buffered - count).CopyTo(_buffer);
        _buffered -= count;
        return count;
    }

    /// <summary>Runs the chip for one microsecond (one clock).</summary>
    public void Tick()
    {
        if (++_clock < ClocksPerStep) return;
        _clock = 0;
        Step();
    }

    private void Step()
    {
        for (int channel = 0; channel < 3; channel++)
        {
            int period = Math.Max(_r[channel * 2] | _r[channel * 2 + 1] << 8, 1);
            if (++_toneCount[channel] >= period)
            {
                _toneCount[channel] = 0;
                _toneHigh[channel] = !_toneHigh[channel];
            }
        }

        // Noise and the envelope run at half the tone rate.
        if (++_noiseCount >= Math.Max((int)_r[6], 1) * 2)
        {
            _noiseCount = 0;
            int feedback = (_noiseShift ^ (_noiseShift >> 3)) & 1;
            _noiseShift = (_noiseShift >> 1) | (feedback << 16);
            _noiseHigh = (_noiseShift & 1) != 0;
        }
        if (++_envelopeCount >= Math.Max(_r[11] | _r[12] << 8, 1) * 2)
        {
            _envelopeCount = 0;
            StepEnvelope();
        }

        float a = Output(0), b = Output(1), c = Output(2);
        _sumLeft += a + b;
        _sumRight += b + c;
        _sumCount++;

        _samplePhase += SampleRate;
        if (_samplePhase >= StepsPerSecond)
        {
            _samplePhase -= StepsPerSecond;
            EmitSample(_sumLeft / _sumCount, _sumRight / _sumCount);
            _sumLeft = _sumRight = 0;
            _sumCount = 0;
        }
    }

    /// <summary>A channel's output now, 0 to 1: its volume while its mixed tone and noise are high.</summary>
    public float ChannelLevel(int channel) => Output(channel);

    private float Output(int channel)
    {
        int mixer = _r[7];
        bool tone = _toneHigh[channel] || (mixer & (1 << channel)) != 0;
        bool noise = _noiseHigh || (mixer & (8 << channel)) != 0;
        if (!(tone && noise)) return 0;
        int volume = _r[8 + channel];
        return Levels[(volume & 0x10) != 0 ? _envelopeStep ^ _envelopeAttack : volume & 0x0F];
    }

    private void StartEnvelope(int shape)
    {
        _envelopeAttack = (shape & 0x04) != 0 ? 0x0F : 0;
        if ((shape & 0x08) == 0)
        {
            // Shapes 0 to 7: one ramp, then silence.
            _envelopeHold = true;
            _envelopeAlternate = _envelopeAttack != 0;
        }
        else
        {
            _envelopeHold = (shape & 0x01) != 0;
            _envelopeAlternate = (shape & 0x02) != 0;
        }
        _envelopeStep = 0x0F;
        _envelopeHolding = false;
        _envelopeCount = 0;
    }

    private void StepEnvelope()
    {
        if (_envelopeHolding) return;
        if (--_envelopeStep >= 0) return;
        if (_envelopeHold)
        {
            if (_envelopeAlternate) _envelopeAttack ^= 0x0F;
            _envelopeHolding = true;
            _envelopeStep = 0;
        }
        else
        {
            if (_envelopeAlternate) _envelopeAttack ^= 0x0F;
            _envelopeStep = 0x0F;
        }
    }

    /// <summary>
    /// The registers, the generators and the resampler, so the sound carries
    /// on seamlessly. Samples waiting to be collected aren't kept: a loaded
    /// state starts with none.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.WriteBlock(_r);
        w.Write(SelectedRegister);
        w.WriteAll(_toneCount);
        w.WriteAll(_toneHigh);
        w.Write(_noiseCount);
        w.Write(_noiseShift);
        w.Write(_noiseHigh);
        w.Write(_envelopeCount);
        w.Write(_envelopeStep);
        w.Write(_envelopeAttack);
        w.Write(_envelopeHold);
        w.Write(_envelopeAlternate);
        w.Write(_envelopeHolding);
        w.Write(_clock);
        w.Write(_sumLeft);
        w.Write(_sumRight);
        w.Write(_sumCount);
        w.Write(_samplePhase);
        w.Write(_dcLeft);
        w.Write(_dcRight);
        w.Write(_lastLeft);
        w.Write(_lastRight);
    }

    internal void LoadState(State.StateReader r)
    {
        r.ReadBlockInto(_r);
        SelectedRegister = r.ReadInt(0, 15);
        r.ReadAllInto(_toneCount);
        r.ReadAllInto(_toneHigh);
        _noiseCount = r.ReadInt32();
        _noiseShift = r.ReadInt32();
        _noiseHigh = r.ReadBoolean();
        _envelopeCount = r.ReadInt32();
        _envelopeStep = r.ReadInt(-1, 0x0F);
        _envelopeAttack = r.ReadInt(0, 0x0F);
        _envelopeHold = r.ReadBoolean();
        _envelopeAlternate = r.ReadBoolean();
        _envelopeHolding = r.ReadBoolean();
        _clock = r.ReadInt32();
        _sumLeft = r.ReadSingle();
        _sumRight = r.ReadSingle();
        _sumCount = r.ReadInt32();
        _samplePhase = r.ReadInt32();
        _dcLeft = r.ReadSingle();
        _dcRight = r.ReadSingle();
        _lastLeft = r.ReadSingle();
        _lastRight = r.ReadSingle();
        _buffered = 0;
    }

    private void EmitSample(float left, float right)
    {
        // Each side mixes two channels (up to 2.0); scale to leave headroom,
        // and take out the DC level (the chip's output never goes negative).
        const float Gain = 0.4f, DcBlock = 0.9985f;
        _dcLeft = left - _lastLeft + DcBlock * _dcLeft;
        _dcRight = right - _lastRight + DcBlock * _dcRight;
        _lastLeft = left;
        _lastRight = right;

        if (_buffered + 2 > _buffer.Length) _buffered = 0;   // nobody's collecting: drop the backlog
        _buffer[_buffered++] = _dcLeft * Gain;
        _buffer[_buffered++] = _dcRight * Gain;
    }
}
