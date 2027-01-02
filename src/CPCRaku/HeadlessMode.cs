using CPCRaku.Core;
using CPCRaku.Core.Audio;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Video;

namespace CPCRaku;

/// <summary>
/// Runs the machine without a window, for testing: a set number of frames,
/// optionally typing, then a screenshot of the last frame and a recording of
/// the sound. Frames count from the start (or the save state's frame); if the
/// software has to start again on a 6128, from the restart.
/// </summary>
internal static class HeadlessMode
{
    public static int Run(GameSession session, long frames, string? screenshotPath, string? wavPath,
        string? typeText, long typeAt)
    {
        var sound = new List<float>();
        var samples = new float[Ay38912.SampleRate * 2];
        var machine = session.Machine;
        long first = machine.Frame;   // not 0 after a save state
        while (machine.Frame - first < frames)
        {
            if (typeText is not null && machine.Frame - first == typeAt) Program.Type(machine, typeText);
            session.AutoStart?.BeforeFrame(machine);
            machine.RunFrame();
            int count = machine.Ay.ReadSamples(samples);
            if (wavPath is not null) sound.AddRange(samples.AsSpan(0, count));
            if (session.RestartIfNeeded())
            {
                machine = session.Machine;
                first = 0;
            }
            session.Update();   // the lights, as a window would show them
        }

        var autoStart = session.AutoStart;
        Console.WriteLine($"Ran the CPC {machine.Model.DisplayName()} for {machine.Frame:N0} frames " +
                          $"({machine.Microseconds:N0} microseconds); stopped at &{machine.Cpu.PC:X4}.");
        if (machine.Typing.IsTyping) Console.WriteLine("Warning: the run ended before all the text was typed.");
        if (autoStart is not null)
            Console.WriteLine(autoStart.Hidden
                ? $"Autostart hadn't finished: still {autoStart.Current}."
                : $"Autostart: the software started by frame {autoStart.StartedAt:N0}.");
        if (screenshotPath is not null)
        {
            var scratch = new FrameBuffer(machine.Picture.Width, machine.Picture.Height);
            PngWriter.Write(screenshotPath, session.Picture(machine.Picture, scratch), scaleY: 2);
            Console.WriteLine($"Screenshot written to {screenshotPath}.");
        }
        if (wavPath is not null)
        {
            WavWriter.Write(wavPath, sound.ToArray());
            Console.WriteLine($"Sound written to {wavPath} ({sound.Count / 2.0 / Ay38912.SampleRate:0.0} seconds).");
        }
        return 0;
    }
}
