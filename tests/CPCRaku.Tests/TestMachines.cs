using CPCRaku.Core;
using CPCRaku.Core.Media;
using CPCRaku.Core.Memory;

namespace CPCRaku.Tests;

/// <summary>Machines with the bundled ROMs, for tests.</summary>
internal static class TestMachines
{
    /// <summary>Frames for either model to reach BASIC's Ready prompt, with time to spare.</summary>
    public const int BootFrames = 100;

    public static CpcMachine Create(CpcModel model = CpcModel.Cpc6128) =>
        new(model, SystemRoms.Load(RepoPaths.Roms, model));

    /// <summary>Runs until the frame count is reached.</summary>
    public static CpcMachine RunTo(this CpcMachine machine, long frame)
    {
        while (machine.Frame < frame) machine.RunFrame();
        return machine;
    }

    /// <summary>
    /// Boots (with a disk in drive A, if given), types the text, and runs until
    /// it's typed and the given frames more have passed.
    /// </summary>
    public static CpcMachine BootAndType(CpcModel model, string text, int settleFrames = 50, DskImage? disk = null)
    {
        var machine = Create(model);
        if (disk is not null) machine.InsertDisk(0, disk);
        machine.RunTo(BootFrames);
        Assert.Equal("", machine.Typing.Enqueue(text));
        while (machine.Typing.IsTyping) machine.RunFrame();
        return machine.RunTo(machine.Frame + settleFrames);
    }

    public static byte[] Rom(string fileName) => File.ReadAllBytes(Path.Combine(RepoPaths.Roms, fileName));
}
