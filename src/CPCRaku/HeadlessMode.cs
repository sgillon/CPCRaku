using CPCRaku.Core;
using CPCRaku.Core.Audio;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Video;

namespace CPCRaku;

/// <summary>
/// Runs the machine without a window, for testing: a set number of frames,
/// optionally typing, then a screenshot of the last frame and a recording of
/// the sound.
/// </summary>
internal static class HeadlessMode
{
    public static int Run(CpcMachine machine, AutoStarter? autoStart, long frames, string? screenshotPath, string? wavPath,
        string? typeText, long typeAt)
    {
        var sound = new List<float>();
        var samples = new float[Ay38912.SampleRate * 2];
        while (machine.Frame < frames)
        {
            if (typeText is not null && machine.Frame == typeAt) Program.Type(machine, typeText);
            autoStart?.BeforeFrame(machine);
            machine.RunFrame();
            int count = machine.Ay.ReadSamples(samples);
            if (wavPath is not null) sound.AddRange(samples.AsSpan(0, count));
        }

        Console.WriteLine($"Ran the CPC {(machine.Model == CpcModel.Cpc464 ? "464" : "6128")} for {machine.Frame:N0} frames " +
                          $"({machine.Microseconds:N0} microseconds); stopped at &{machine.Cpu.PC:X4}.");
        if (machine.Typing.IsTyping) Console.WriteLine("Warning: the run ended before all the text was typed.");
        if (autoStart is not null)
            Console.WriteLine(autoStart.Hidden
                ? $"Autostart hadn't finished: still {autoStart.Current}."
                : $"Autostart: the software started by frame {autoStart.StartedAt:N0}.");
        if (screenshotPath is not null)
        {
            PngWriter.Write(screenshotPath, machine.Picture, scaleY: 2);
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
