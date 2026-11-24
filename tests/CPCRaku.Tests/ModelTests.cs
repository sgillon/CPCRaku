using CPCRaku.Core;
using CPCRaku.Core.Files;

namespace CPCRaku.Tests;

/// <summary>What each model has: the 6128, the 464, and the 464 with the DDI-1.</summary>
public class ModelTests
{
    [Theory]
    [InlineData(CpcModel.Cpc6128, true, 128 * 1024)]
    [InlineData(CpcModel.Cpc464, false, 64 * 1024)]
    [InlineData(CpcModel.Cpc464Ddi1, true, 64 * 1024)]
    public void Each_model_has_its_disk_drive_and_memory(CpcModel model, bool disk, int ram)
    {
        var machine = TestMachines.Create(model);
        Assert.Equal(disk, machine.Fdc is not null);
        Assert.Equal(disk, model.HasDiskDrive());
        Assert.Equal(ram, model.RamBanks() * 16 * 1024);
    }

    /// <summary>A program on a disk, run through the emulated drive and through the file traps.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_464_with_a_DDI_1_runs_a_program_from_a_disk(bool traps)
    {
        var disk = DiskBuilder.AmsdosData(("HELLO.BAS", DiskBuilder.AsciiBasic("10 POKE &4000,66", "20 GOTO 20")));
        var machine = TestMachines.Create(CpcModel.Cpc464Ddi1);
        if (traps) machine.UseFiles(new FileStore([disk]));
        else machine.InsertDisk(0, disk);
        machine.RunTo(TestMachines.BootFrames);
        Assert.Equal("", machine.Typing.Enqueue("RUN\"HELLO\n"));
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + 150);
        Assert.Equal(66, machine.Memory.ReadRam(0x4000));
    }

    [Fact]
    public void A_plain_464_has_no_disk_drive_to_put_a_disk_in()
    {
        var machine = TestMachines.Create(CpcModel.Cpc464);
        Assert.Throws<InvalidOperationException>(() => machine.InsertDisk(0, DiskBuilder.AmsdosData()));
    }

    /// <summary>A machine-code call to GRA SET BACK (&amp;BD46), one of the 6128's firmware routines.</summary>
    private const string CallsGraSetBack = "POKE &4000,&CD:POKE &4001,&46:POKE &4002,&BD:POKE &4003,&C9:CALL &4000\n";

    [Theory]
    [InlineData(CpcModel.Cpc464)]
    [InlineData(CpcModel.Cpc464Ddi1)]
    public void A_call_to_a_6128_firmware_routine_on_a_464_says_it_needs_a_6128(CpcModel model)
    {
        var machine = TestMachines.BootAndType(model, CallsGraSetBack, 10);
        Assert.Contains("GRA SET BACK (&BD46)", machine.ModelCheck.Reason);
        Assert.False(machine.ModelCheck.OnlyAHint);
    }

    [Fact]
    public void The_6128_has_the_routines_so_says_nothing()
    {
        var machine = TestMachines.BootAndType(CpcModel.Cpc6128, CallsGraSetBack, 10);
        Assert.Null(machine.ModelCheck.Reason);
    }

    /// <summary>BASIC 1.0 calls the 464's maths routines at the same addresses: that's not a sign.</summary>
    [Fact]
    public void BASIC_doing_sums_on_a_464_says_nothing()
    {
        var machine = TestMachines.BootAndType(CpcModel.Cpc464, "a=SIN(1)*3.5+SQR(2)/7:PRINT a,ATN(a),EXP(1),LOG(9)^2\n", 20);
        Assert.Null(machine.ModelCheck.Reason);
    }

    [Fact]
    public void Switching_in_extra_memory_on_a_464_is_a_hint_that_a_call_replaces()
    {
        var machine = TestMachines.BootAndType(CpcModel.Cpc464, "OUT &7F00,&C4:OUT &7F00,&C0\n", 10);
        Assert.Contains("extra 64K", machine.ModelCheck.Reason);
        Assert.True(machine.ModelCheck.OnlyAHint);

        Assert.Equal("", machine.Typing.Enqueue(CallsGraSetBack));
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + 10);
        Assert.Contains("GRA SET BACK", machine.ModelCheck.Reason);
        Assert.False(machine.ModelCheck.OnlyAHint);
    }
}