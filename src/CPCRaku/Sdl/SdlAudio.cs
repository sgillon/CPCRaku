using SDL;
using static SDL.SDL3;

namespace CPCRaku.Sdl;

/// <summary>
/// Stereo 32-bit float audio (interleaved left, right) pushed to the default
/// playback device. The caller tops the queue up once per frame; keeping a few
/// frames queued absorbs timing jitter without adding noticeable delay.
/// </summary>
internal sealed unsafe class SdlAudio : IDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    private SDL_AudioStream* _stream;

    public SdlAudio()
    {
        var spec = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_F32LE, channels = Channels, freq = SampleRate };
        _stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, IntPtr.Zero);
        if (_stream == null) throw SdlError.From(nameof(SDL_OpenAudioDeviceStream));
        SDL_ResumeAudioStreamDevice(_stream);
    }

    /// <summary>Stereo samples (left and right pairs) waiting to be played.</summary>
    public int QueuedSamples => SDL_GetAudioStreamQueued(_stream) / (sizeof(float) * Channels);

    /// <summary>Queues interleaved left, right samples.</summary>
    public void Queue(ReadOnlySpan<float> samples)
    {
        fixed (float* data = samples)
            SDL_PutAudioStreamData(_stream, (IntPtr)data, samples.Length * sizeof(float));
    }

    public void Dispose()
    {
        if (_stream != null) { SDL_DestroyAudioStream(_stream); _stream = null; }
    }
}
