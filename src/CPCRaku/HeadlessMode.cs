using CPCRaku.Core;
using CPCRaku.Core.Video;

namespace CPCRaku;

/// <summary>
/// Runs the machine without a window, for testing: a set number of frames,
/// optionally typing, and a screenshot of the last frame.
/// </summary>
internal static class HeadlessMode
{
    public static int Run(CpcMachine machine, long frames, string? screenshotPath, string? typeText, long typeAt)
    {
        while (machine.Frame < frames)
        {
            if (typeText is not null && machine.Frame == typeAt) Program.Type(machine, typeText);
            machine.RunFrame();
        }

        Console.WriteLine($"Ran the CPC {(machine.Model == CpcModel.Cpc464 ? "464" : "6128")} for {machine.Frame:N0} frames " +
                          $"({machine.Microseconds:N0} microseconds); stopped at &{machine.Cpu.PC:X4}.");
        if (machine.Typing.IsTyping) Console.WriteLine("Warning: the run ended before all the text was typed.");
        if (screenshotPath is not null)
        {
            PngWriter.Write(screenshotPath, machine.Picture, scaleY: 2);
            Console.WriteLine($"Screenshot written to {screenshotPath}.");
        }
        return 0;
    }
}
