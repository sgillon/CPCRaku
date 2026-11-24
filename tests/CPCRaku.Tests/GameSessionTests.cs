using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;
using CPCRaku.Core.Video;

namespace CPCRaku.Tests;

/// <summary>Software that needs a 6128, run on a 464: started again, or a notice.</summary>
public class GameSessionTests
{
    /// <summary>Calls GRA SET BACK (a 6128 firmware routine), then marks memory to show it carried on.</summary>
    private static readonly DskImage CallsA6128Routine = DiskBuilder.AmsdosData(("GAME.BAS", DiskBuilder.AsciiBasic(
        "10 POKE &4000,&CD:POKE &4001,&46:POKE &4002,&BD:POKE &4003,&C9:CALL &4000",
        "20 POKE &5000,77",
        "30 GOTO 30")));

    /// <summary>Switches in the extra memory (which a 464 ignores), then marks memory.</summary>
    private static readonly DskImage SwitchesMemory = DiskBuilder.AmsdosData(("GAME.BAS", DiskBuilder.AsciiBasic(
        "10 OUT &7F00,&C4:OUT &7F00,&C0",
        "20 POKE &5000,77",
        "30 GOTO 30")));

    private static GameSession Run(DskImage disk, CpcModel model, int frames, List<string>? log = null)
    {
        var session = new GameSession(m =>
        {
            var machine = TestMachines.Create(m);
            machine.UseFiles(new FileStore([disk]));
            return (machine, new AutoStarter("RUN\"GAME\n"));
        }) { Log = log is null ? null : log.Add }.Begin(model);
        while (session.Machine.Frame < frames)
        {
            session.AutoStart?.BeforeFrame(session.Machine);
            session.Machine.RunFrame();
            session.RestartIfNeeded();
        }
        return session;
    }

    [Fact]
    public void Software_sure_to_need_a_6128_starts_again_on_one()
    {
        var log = new List<string>();
        var session = Run(CallsA6128Routine, CpcModel.Cpc464Ddi1, 400, log);
        Assert.Equal(CpcModel.Cpc6128, session.Machine.Model);
        Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));   // and runs there
        Assert.Contains("started again", session.Notice);
        Assert.Contains(log, line => line.Contains("GRA SET BACK") && line.Contains("Started again on the 6128"));
    }

    [Fact]
    public void Software_that_may_need_a_6128_carries_on_with_a_notice()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc464Ddi1, 400);
        Assert.Equal(CpcModel.Cpc464Ddi1, session.Machine.Model);
        Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));
        Assert.Contains("may need a CPC 6128", session.Notice);

        // The notice goes after its time.
        session.Machine.RunTo(session.Machine.Frame + GameSession.NoticeFrames);
        Assert.Null(session.Notice);
    }

    [Fact]
    public void The_6128_runs_either_without_a_word()
    {
        foreach (var disk in new[] { CallsA6128Routine, SwitchesMemory })
        {
            var session = Run(disk, CpcModel.Cpc6128, 400);
            Assert.Equal(77, session.Machine.Memory.ReadRam(0x5000));
            Assert.Null(session.Notice);
        }
    }

    [Fact]
    public void The_notice_is_drawn_over_the_bottom_of_the_picture()
    {
        var session = Run(SwitchesMemory, CpcModel.Cpc464Ddi1, 400);
        var picture = session.Machine.Picture;
        var scratch = new FrameBuffer(picture.Width, picture.Height);
        var shown = session.Picture(picture, scratch);
        Assert.Same(scratch, shown);
        int changedTop = 0, changedBottom = 0;
        for (int i = 0; i < picture.Pixels.Length; i++)
            if (shown.Pixels[i] != picture.Pixels[i])
            {
                if (i / picture.Width < picture.Height / 2) changedTop++;
                else changedBottom++;
            }
        Assert.Equal(0, changedTop);
        Assert.True(changedBottom > 1000, $"{changedBottom} pixels changed.");
    }

    [Theory]
    [InlineData("Short.", new[] { "Short." })]
    [InlineData("one two three four", new[] { "one two", "three", "four" })]
    [InlineData("abcdefghijkl", new[] { "abcdefg", "hijkl" })]
    [InlineData("first\nsecond", new[] { "first", "second" })]
    public void Notices_wrap_at_spaces(string text, string[] expected) =>
        Assert.Equal(expected, Notice.Wrap(text, columns: 7));
}
