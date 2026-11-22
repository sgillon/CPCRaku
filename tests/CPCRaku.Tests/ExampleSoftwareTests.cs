using CPCRaku.Core;
using CPCRaku.Core.Media;

namespace CPCRaku.Tests;

/// <summary>
/// Checks with real software from <c>_example-software</c>, which stays local:
/// each test passes without checking anything when its image is absent (as
/// on CI).
/// </summary>
public class ExampleSoftwareTests
{
    private static DskImage? Disk(string fileName)
    {
        string path = Path.Combine(RepoPaths.Root, "_example-software", "disk", fileName);
        return File.Exists(path) ? DskImage.Load(path) : null;
    }

    /// <summary>v0.2's goal: <c>RUN"GHOST</c> loads the game, and it plays its music.</summary>
    [Fact]
    public void Ghostbusters_loads_and_plays_music()
    {
        if (Disk("Ghostbusters (1985)(Activision).dsk") is not { } disk) return;

        var machine = TestMachines.BootAndType(CpcModel.Cpc6128, "RUN\"GHOST\n", 0, disk);
        float peak = 0;
        var samples = new float[machine.Ay.BufferedSamples + 4096];
        while (machine.Frame < 800)
        {
            machine.RunFrame();
            int count = machine.Ay.ReadSamples(samples);
            for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
        }
        Assert.True(peak > 0.1f, $"The sound peaked at {peak:0.000}.");
        // The game has taken over from BASIC: the firmware's blue background is gone.
        Assert.NotEqual(0xFF000063u, machine.Picture.Pixels[100 * machine.Picture.Width + 384]);
    }
}
