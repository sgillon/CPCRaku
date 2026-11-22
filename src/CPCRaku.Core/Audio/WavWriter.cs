namespace CPCRaku.Core.Audio;

/// <summary>Writes interleaved stereo float samples as a 16-bit PCM WAV file.</summary>
public static class WavWriter
{
    public static void Write(string path, ReadOnlySpan<float> samples, int sampleRate = Ay38912.SampleRate, int channels = 2)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        int dataBytes = samples.Length * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);                        // PCM
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);       // bytes a second
        writer.Write((short)(channels * 2));           // bytes a sample frame
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataBytes);
        foreach (float sample in samples)
            writer.Write((short)Math.Clamp(sample * 32767f, -32768f, 32767f));
    }
}
