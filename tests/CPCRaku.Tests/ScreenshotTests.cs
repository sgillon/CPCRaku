using CPCRaku.Core;
using CPCRaku.Core.Media;
using CPCRaku.Core.Video;
using Xunit.Abstractions;

namespace CPCRaku.Tests;

/// <summary>
/// The regression suite: the machine boots, perhaps types something, and its
/// picture is compared pixel for pixel with an approved screenshot in
/// <c>tests/CPCRaku.Tests/Screenshots</c> (rows doubled, as
/// <c>--screenshot</c> saves them).
/// </summary>
/// <remarks>
/// A missing screenshot fails the test and writes <c>NAME.received.png</c>
/// beside where it belongs: check it against WinAPE, then rename it. Setting
/// <c>CPCRAKU_APPROVE=1</c> instead overwrites the approved screenshots with
/// what the emulator draws now, for when a change is meant to alter them.
/// </remarks>
public class ScreenshotTests(ITestOutputHelper output)
{
    /// <summary>Name, model, what to type, and the frames to let it run once typed (long enough to finish).</summary>
    public static TheoryData<string, CpcModel, string, int> Cases => new()
    {
        { "boot-6128", CpcModel.Cpc6128, "", 0 },
        { "boot-464", CpcModel.Cpc464, "", 0 },
        { "mode1-program", CpcModel.Cpc6128,
            "10 MODE 1:BORDER 6:INK 1,24:INK 2,20\n" +
            "20 FOR i=1 TO 12:PEN i MOD 3+1:PRINT i,i*i,\"Hello @+£|\";:NEXT\nRUN\n", 150 },
        { "mode0-pens", CpcModel.Cpc6128, "MODE 0:SPEED INK 255,255:FOR i=0 TO 15:PEN i:PAPER 15-i:PRINT \"Pen\";i:NEXT\n", 50 },
        { "mode2-text", CpcModel.Cpc6128, "MODE 2:INK 0,0:INK 1,26:BORDER 13:FOR i=32 TO 255:PRINT CHR$(1);CHR$(i);:NEXT\n", 150 },
        { "464-graphics", CpcModel.Cpc464, "MODE 1:FOR i=0 TO 400 STEP 8:PLOT 0,i,1+i MOD 3:DRAW 639,400-i:NEXT\n", 500 },
        // Every firmware colour as a band, top to bottom: 0 to 15, then 11 to 26.
        { "colours-0-15", CpcModel.Cpc6128, ColourChart(0), 250 },
        { "colours-11-26", CpcModel.Cpc6128, ColourChart(11), 250 },
    };

    /// <summary>16 full-width bands in pens 0 to 15, set to firmware colours first to first + 15.</summary>
    public static string ColourChart(int first) =>
        $"MODE 0:BORDER 0:FOR p=0 TO 15:INK p,p+{first}:NEXT:FOR p=0 TO 15:PAPER p:PRINT SPACE$(20);:NEXT\n";

    [Theory]
    [MemberData(nameof(Cases))]
    public void Matches_approved_screenshot(string name, CpcModel model, string typed, int settleFrames)
    {
        var machine = typed.Length == 0
            ? TestMachines.Create(model).RunTo(TestMachines.BootFrames)
            : TestMachines.BootAndType(model, typed, settleFrames);
        Verify(name, machine);
    }

    /// <summary>
    /// A disk made in memory: <c>CAT</c> lists it, and <c>RUN"HELLO</c> loads and
    /// runs a BASIC program from it through AMSDOS and the disk controller.
    /// </summary>
    [Fact]
    public void Disk_catalogue_and_run()
    {
        var disk = DiskBuilder.AmsdosData(
            ("HELLO.BAS", DiskBuilder.AsciiBasic("10 MODE 1:PRINT \"Loaded from disk\"", "20 FOR i=1 TO 5:PRINT i;:NEXT")),
            ("DATA.BIN", DiskBuilder.Filled(5000, 0x42)));
        Verify("disk-cat", TestMachines.BootAndType(CpcModel.Cpc6128, "CAT\n", 100, disk));
        Verify("disk-run-hello", TestMachines.BootAndType(CpcModel.Cpc6128, "RUN\"HELLO\n", 150, disk));
    }

    private void Verify(string name, CpcMachine machine)
    {
        string approved = Path.Combine(RepoPaths.Root, "tests", "CPCRaku.Tests", "Screenshots", name + ".png");
        if (Environment.GetEnvironmentVariable("CPCRAKU_APPROVE") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(approved)!);
            PngWriter.Write(approved, machine.Picture, scaleY: 2);
            output.WriteLine($"Approved {approved}.");
            return;
        }
        if (!File.Exists(approved))
        {
            string received = Path.ChangeExtension(approved, ".received.png");
            Directory.CreateDirectory(Path.GetDirectoryName(received)!);
            PngWriter.Write(received, machine.Picture, scaleY: 2);
            Assert.Fail($"No approved screenshot {name}.png. Wrote {received}: check it, then rename it.");
        }

        var (width, height, expected) = PngReader.Read(approved);
        Assert.Equal((Screen.Width, Screen.DisplayHeight), (width, height));
        var pixels = machine.Picture.Pixels;
        int differences = 0, first = -1;
        for (int i = 0; i < expected.Length; i++)
        {
            if (expected[i] == (pixels[(i / width / 2) * width + i % width] & 0xFFFFFF)) continue;
            differences++;
            if (first < 0) first = i;
        }
        Assert.True(differences == 0, $"{differences:N0} pixels differ; the first at ({first % width}, {first / width}).");
    }
}
