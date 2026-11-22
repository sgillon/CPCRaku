using CPCRaku.Core;
using CPCRaku.Core.Audio;

namespace CPCRaku.Tests;

public class AyTests
{
    private readonly Ay38912 _ay = new();

    private void Set(int register, int value)
    {
        _ay.Select((byte)register);
        _ay.Write((byte)value);
    }

    private void Run(int microseconds)
    {
        for (int i = 0; i < microseconds; i++) _ay.Tick();
    }

    private float[] Samples()
    {
        var samples = new float[_ay.BufferedSamples];
        _ay.ReadSamples(samples);
        return samples;
    }

    /// <summary>Rises from below zero to zero or above, on one side.</summary>
    private static int RisingEdges(float[] samples, int side)
    {
        int edges = 0;
        for (int i = side + 2; i < samples.Length; i += 2)
            if (samples[i - 2] < 0 && samples[i] >= 0) edges++;
        return edges;
    }

    [Fact]
    public void Makes_48000_stereo_samples_a_second()
    {
        Run(1_000_000);
        Assert.Equal(96_000, _ay.BufferedSamples);
    }

    [Fact]
    public void Tone_period_sets_the_pitch()
    {
        // 1 MHz / (16 × 142) = 440 Hz on channel A, at full volume.
        Set(0, 142); Set(1, 0);
        Set(7, 0x3E);
        Set(8, 15);
        Run(1_000_000);
        var samples = Samples();
        Assert.InRange(RisingEdges(samples, 0), 438, 442);
        Assert.Equal(0, RisingEdges(samples, 1));   // channel A is left only
    }

    [Fact]
    public void Channels_are_panned_A_left_B_both_C_right()
    {
        Set(7, 0x38);                                // all three tones
        Set(0, 100); Set(2, 100); Set(4, 100);
        foreach (var (volumeRegister, left, right) in new[] { (8, true, false), (9, true, true), (10, false, true) })
        {
            Set(8, 0); Set(9, 0); Set(10, 0);
            Set(volumeRegister, 15);
            Run(100_000);
            var samples = Samples();
            Assert.Equal(left, RisingEdges(samples, 0) > 0);
            Assert.Equal(right, RisingEdges(samples, 1) > 0);
        }
    }

    [Fact]
    public void Mixer_off_gives_the_volume_level_for_sampled_sound()
    {
        Set(7, 0x3F);
        Set(8, 15);
        Assert.Equal(1.0f, _ay.ChannelLevel(0));
        Set(8, 9);
        Assert.Equal(Ay38912.Levels[9], _ay.ChannelLevel(0));
        Set(7, 0x3E);                                 // tone on: the level follows the square wave
        Run(8 * 2);
        Assert.Contains(_ay.ChannelLevel(0), new[] { 0f, Ay38912.Levels[9] });
    }

    [Fact]
    public void Noise_varies()
    {
        Set(7, 0x37);                                 // noise on channel A only
        Set(6, 1);
        Set(8, 15);
        var seen = new HashSet<float>();
        for (int i = 0; i < 200; i++)
        {
            Run(16);
            seen.Add(_ay.ChannelLevel(0));
        }
        Assert.Equal(2, seen.Count);
    }

    /// <summary>The envelope's level at each of 48 steps (16 µs each with period 1).</summary>
    private int[] Envelope(int shape)
    {
        Set(7, 0x3F);
        Set(8, 0x10);
        Set(11, 1); Set(12, 0);
        Set(13, shape);
        var levels = new int[48];
        for (int i = 0; i < levels.Length; i++)
        {
            levels[i] = Array.IndexOf(Ay38912.Levels, _ay.ChannelLevel(0));
            Run(16);
        }
        return levels;
    }

    private static readonly int[] Down = [15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0];
    private static readonly int[] Up = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private static int[] Hold(int level) => Enumerable.Repeat(level, 16).ToArray();

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x09)]
    public void Envelope_decay_then_off(int shape) => Assert.Equal([.. Down, .. Hold(0), .. Hold(0)], Envelope(shape));

    [Theory]
    [InlineData(0x04)]
    [InlineData(0x0F)]
    public void Envelope_attack_then_off(int shape) => Assert.Equal([.. Up, .. Hold(0), .. Hold(0)], Envelope(shape));

    [Fact]
    public void Envelope_sawtooth_down() => Assert.Equal([.. Down, .. Down, .. Down], Envelope(0x08));

    [Fact]
    public void Envelope_triangle_down_first() => Assert.Equal([.. Down, .. Up, .. Down], Envelope(0x0A));

    [Fact]
    public void Envelope_decay_then_hold_high() => Assert.Equal([.. Down, .. Hold(15), .. Hold(15)], Envelope(0x0B));

    [Fact]
    public void Envelope_sawtooth_up() => Assert.Equal([.. Up, .. Up, .. Up], Envelope(0x0C));

    [Fact]
    public void Envelope_attack_then_hold_high() => Assert.Equal([.. Up, .. Hold(15), .. Hold(15)], Envelope(0x0D));

    [Fact]
    public void Envelope_triangle_up_first() => Assert.Equal([.. Up, .. Down, .. Up], Envelope(0x0E));

    [Fact]
    public void Keyboard_is_read_through_register_14()
    {
        _ay.ReadPortA = () => 0x5A;
        _ay.Select(14);
        Assert.Equal(0x5A, _ay.Read());
    }

    [Fact]
    public void Machine_collects_sound_as_it_runs()
    {
        var machine = TestMachines.Create(CpcModel.Cpc6128).RunTo(10);
        // 48 kHz in stereo, for the time run.
        double expected = machine.Microseconds * 0.048 * 2;
        Assert.InRange(machine.Ay.BufferedSamples, expected - 4, expected + 4);
    }
}
