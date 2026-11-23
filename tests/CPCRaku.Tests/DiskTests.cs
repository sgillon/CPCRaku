using CPCRaku.Core.Media;
using CPCRaku.Core.Storage;

namespace CPCRaku.Tests;

public class DskImageTests
{
    private static IReadOnlyList<TestSector> DataTrack(int c) =>
        Enumerable.Range(0, 9).Select(i => new TestSector((byte)c, 0, (byte)(0xC1 + i), 2, DiskBuilder.Filled(512, (byte)(c * 16 + i)))).ToList();

    [Fact]
    public void Standard_image_parses()
    {
        var disk = DskImage.Parse(DiskBuilder.Standard(40, DataTrack), "std.dsk");
        Assert.False(disk.Extended);
        Assert.Equal((40, 1), (disk.Cylinders, disk.Sides));
        var track = disk.Track(5, 0);
        Assert.Equal(9, track.Sectors.Count);
        Assert.Equal("C05 H00 RC3 N02", track.Sectors[2].ToString());
        Assert.Equal(512, track.Sectors[2].Copies[0].Length);
        Assert.All(track.Sectors[2].Copies[0], b => Assert.Equal(5 * 16 + 2, b));
    }

    [Fact]
    public void Extended_image_keeps_odd_sectors_flags_and_unformatted_tracks()
    {
        var bytes = DiskBuilder.Extended(3, 2, (c, s) => (c, s) switch
        {
            (0, 0) => [new TestSector(0, 0, 0x41, 2, DiskBuilder.Filled(512, 1)),
                       new TestSector(0, 0, 0x42, 3, DiskBuilder.Filled(1024, 2), St1: 0x20, St2: 0x20),
                       new TestSector(0xFF, 7, 0x01, 1, DiskBuilder.Filled(256, 3), St2: 0x40)],
            (1, 1) => [new TestSector(1, 1, 0xC1, 2, [.. DiskBuilder.Filled(512, 0xAA), .. DiskBuilder.Filled(512, 0x55)])],
            _ => null,
        });
        var disk = DskImage.Parse(bytes, "ext.dsk");
        Assert.True(disk.Extended);
        Assert.Equal("CPCRaku tests", disk.Creator);
        Assert.Equal((3, 2), (disk.Cylinders, disk.Sides));

        var sectors = disk.Track(0, 0).Sectors;
        Assert.Equal([512, 1024, 256], sectors.Select(s => s.Copies[0].Length));
        Assert.Equal((0x20, 0x20), (sectors[1].St1, sectors[1].St2));
        Assert.Equal(("CFF H07 R01 N01", 0x40), (sectors[2].ToString(), sectors[2].St2));
        Assert.Empty(disk.Track(0, 1).Sectors);
        Assert.Empty(disk.Track(2, 0).Sectors);
        Assert.Empty(disk.Track(39, 0).Sectors);   // beyond the image

        // A sector stored twice over is weak: reads alternate between the copies.
        var weak = disk.Track(1, 1).Sectors[0];
        Assert.Equal(2, weak.Copies.Length);
        Assert.Equal([0xAA, 0x55, 0xAA], Enumerable.Range(0, 3).Select(_ => weak.NextRead()[0]));
    }

    [Fact]
    public void Saves_as_extended_DSK_keeping_everything()
    {
        var bytes = DiskBuilder.Extended(3, 2, (c, s) => (c, s) switch
        {
            (0, 0) => [new TestSector(0, 0, 0x41, 2, DiskBuilder.Filled(512, 1)),
                       new TestSector(0, 0, 0x42, 3, DiskBuilder.Filled(1024, 2), St1: 0x20, St2: 0x20),
                       new TestSector(0xFF, 7, 0x01, 1, DiskBuilder.Filled(256, 3), St2: 0x40)],
            (1, 1) => [new TestSector(1, 1, 0xC1, 2, [.. DiskBuilder.Filled(512, 0xAA), .. DiskBuilder.Filled(512, 0x55)])],
            _ => null,
        });
        var original = DskImage.Parse(bytes, "ext.dsk");
        var copy = DskImage.Parse(original.ToBytes(), "copy.dsk");
        Assert.Equal(Describe(original), Describe(copy));
        Assert.Equal("CPCRaku", copy.Creator);

        var standard = DiskBuilder.AmsdosData(("GAME.BIN", DiskBuilder.Filled(3000, 7)));
        Assert.Equal(Describe(standard), Describe(DskImage.Parse(standard.ToBytes(), "copy.dsk")));
    }

    /// <summary>Every track, sector ID, flag and data copy, as text.</summary>
    private static string Describe(DskImage disk) => string.Join('\n',
        from c in Enumerable.Range(0, disk.Cylinders)
        from s in Enumerable.Range(0, disk.Sides)
        let track = disk.Track(c, s)
        select $"{c}/{s} gap {track.Gap3} fill {track.Filler}: " + string.Join(" ", track.Sectors.Select(x =>
            $"{x} {x.St1:X2}{x.St2:X2} " + string.Join("+", x.Copies.Select(Convert.ToHexString)))));

    [Fact]
    public void Rejects_files_that_are_not_disk_images()
    {
        Assert.Throws<InvalidDataException>(() => DskImage.Parse(new byte[0x200], "zeros.dsk"));
        Assert.Throws<InvalidDataException>(() => DskImage.Parse(new byte[10], "short.dsk"));
    }

    [Fact]
    public void Ghostbusters_image_parses_when_present()
    {
        string path = Path.Combine(RepoPaths.Root, "_example-software", "disk", "Ghostbusters (1985)(Activision).dsk");
        if (!File.Exists(path)) return;   // example software stays local
        var disk = DskImage.Load(path);
        Assert.Equal((40, 1), (disk.Cylinders, disk.Sides));
        Assert.All(Enumerable.Range(0, 40), c => Assert.Equal(9, disk.Track(c, 0).Sectors.Count));
        Assert.Equal(0xC1, disk.Track(0, 0).Sectors.Min(s => s.R));
    }
}

/// <summary>The disk controller, driven through its registers as AMSDOS drives it.</summary>
public class Fdc765Tests
{
    private readonly Fdc765 _fdc = new();

    public Fdc765Tests()
    {
        _fdc.Reset();
        var bytes = DiskBuilder.Extended(2, 1, (c, _) => c switch
        {
            0 => [new TestSector(0, 0, 0xC1, 2, DiskBuilder.Filled(512, 0x11)),
                  new TestSector(0, 0, 0xC2, 2, DiskBuilder.Filled(512, 0x22)),
                  new TestSector(0, 0, 0xC3, 2, DiskBuilder.Filled(512, 0x33), St2: 0x40),           // deleted
                  new TestSector(0, 0, 0xC4, 2, DiskBuilder.Filled(512, 0x44), St1: 0x20, St2: 0x20), // CRC error
                  new TestSector(0, 0, 0xC5, 2, [.. DiskBuilder.Filled(512, 0xAA), .. DiskBuilder.Filled(512, 0x55)]),
                  new TestSector(0, 0, 0xC6, 0, DiskBuilder.Filled(128, 0x66))],
            _ => null,
        });
        _fdc.Drives[0].Insert(DskImage.Parse(bytes, "test.dsk"));
        _fdc.MotorOn = true;
    }

    private void Command(params byte[] bytes)
    {
        foreach (byte b in bytes)
        {
            Assert.Equal(0x80, _fdc.ReadStatus() & 0xC0);   // ready for a command byte
            _fdc.WriteData(b);
        }
    }

    private byte[] Result()
    {
        var result = new List<byte>();
        while ((_fdc.ReadStatus() & 0xD0) == 0xD0) result.Add(_fdc.ReadData());
        return [.. result];
    }

    /// <summary>Reads data bytes while the controller is in its execution phase.</summary>
    private byte[] ExecutionData()
    {
        var data = new List<byte>();
        while ((_fdc.ReadStatus() & 0xE0) == 0xE0) data.Add(_fdc.ReadData());
        return [.. data];
    }

    private (byte[] Data, byte[] Result) ReadData(byte r, byte eot, byte command = 0x46, byte n = 2)
    {
        Command(command, 0, 0, 0, r, n, eot, 0x2A, 0xFF);
        return (ExecutionData(), Result());
    }

    [Fact]
    public void Idle_status_is_ready_for_a_command()
    {
        Assert.Equal(0x80, _fdc.ReadStatus());
    }

    [Fact]
    public void Read_data_runs_on_past_EOT_and_ends_with_end_of_cylinder()
    {
        var (data, result) = ReadData(0xC1, 0xC2);
        Assert.Equal(1024, data.Length);
        Assert.Equal(0x11, data[0]);
        Assert.Equal(0x22, data[1023]);
        // ST0 abnormal, ST1 end of cylinder; C moves on and R goes back to 1.
        Assert.Equal(new byte[] { 0x40, 0x80, 0x00, 1, 0, 1, 2 }, result);
        Assert.Equal(0x80, _fdc.ReadStatus());
    }

    [Fact]
    public void Missing_sector_reports_no_data()
    {
        var (data, result) = ReadData(0xC9, 0xC9);
        Assert.Empty(data);
        Assert.Equal(new byte[] { 0x40, 0x04, 0x00, 0, 0, 0xC9, 2 }, result);
    }

    [Fact]
    public void Wrong_cylinder_is_reported()
    {
        Command(0x46, 0, 5, 0, 0xC1, 2, 0xC1, 0x2A, 0xFF);
        Assert.Empty(ExecutionData());
        Assert.Equal(new byte[] { 0x40, 0x04, 0x10, 5, 0, 0xC1, 2 }, Result());
    }

    [Fact]
    public void Deleted_sector_is_read_with_control_mark_then_stops()
    {
        var (data, result) = ReadData(0xC3, 0xC4);
        Assert.Equal(512, data.Length);
        Assert.Equal(0x33, data[0]);
        Assert.Equal(new byte[] { 0x40, 0x00, 0x40, 0, 0, 0xC3, 2 }, result);
    }

    [Fact]
    public void Deleted_sector_is_skipped_with_SK()
    {
        var (data, result) = ReadData(0xC2, 0xC3, command: 0x66);
        Assert.Equal(512, data.Length);   // C2 only
        Assert.Equal(0x22, data[0]);
        Assert.Equal(0x80, result[1]);
    }

    [Fact]
    public void Read_deleted_data_reads_deleted_sectors()
    {
        var (data, result) = ReadData(0xC3, 0xC3, command: 0x4C);
        Assert.Equal(0x33, data[0]);
        Assert.Equal(new byte[] { 0x40, 0x80, 0x00, 1, 0, 1, 2 }, result);
    }

    [Fact]
    public void CRC_error_transfers_the_data_then_reports_it()
    {
        var (data, result) = ReadData(0xC4, 0xC5);
        Assert.Equal(512, data.Length);
        Assert.Equal(new byte[] { 0x40, 0x20, 0x20, 0, 0, 0xC4, 2 }, result);
    }

    [Fact]
    public void Weak_sector_reads_differently_each_time()
    {
        Assert.Equal(0xAA, ReadData(0xC5, 0xC5).Data[0]);
        Assert.Equal(0x55, ReadData(0xC5, 0xC5).Data[0]);
    }

    [Fact]
    public void Size_code_0_transfers_DTL_bytes()
    {
        Command(0x46, 0, 0, 0, 0xC6, 0, 0xC6, 0x2A, 0x40);
        var data = ExecutionData();
        Assert.Equal(0x40, data.Length);
        Assert.Equal(0x66, data[0]);
        Result();
    }

    [Fact]
    public void Size_code_must_match_the_sector_ID()
    {
        var (data, result) = ReadData(0xC1, 0xC1, n: 3);
        Assert.Empty(data);
        Assert.Equal(0x04, result[1]);
    }

    [Fact]
    public void Read_ID_returns_sectors_in_turn()
    {
        var rs = new List<byte>();
        for (int i = 0; i < 6; i++)
        {
            Command(0x4A, 0);
            var result = Result();
            Assert.Equal(7, result.Length);
            Assert.Equal(0, result[0]);
            rs.Add(result[5]);
        }
        Assert.Equal(new byte[] { 0xC1, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6 }, rs);
    }

    [Fact]
    public void Seek_and_recalibrate_report_through_sense_interrupt_status()
    {
        Command(0x08);
        Assert.Equal(new byte[] { 0x80 }, Result());   // nothing to report

        Command(0x0F, 0, 12);
        Assert.Equal(0x81, _fdc.ReadStatus());          // drive 0 busy seeking until sensed
        Command(0x08);
        Assert.Equal(new byte[] { 0x20, 12 }, Result());
        Assert.Equal(0x80, _fdc.ReadStatus());

        Command(0x07, 0);
        Command(0x08);
        Assert.Equal(new byte[] { 0x20, 0 }, Result());
    }

    [Fact]
    public void Unformatted_track_reports_missing_address_mark()
    {
        Command(0x0F, 0, 1);
        Command(0x08);
        Result();
        Command(0x4A, 0);
        Assert.Equal(new byte[] { 0x40, 0x01, 0x00 }, Result()[..3]);
    }

    [Fact]
    public void Empty_drive_is_not_ready()
    {
        Command(0x04, 1);
        Assert.Equal(new byte[] { 0x11 }, Result());    // drive B: track 0, not ready
        Command(0x04, 0);
        Assert.Equal(new byte[] { 0x30 }, Result());    // drive A: ready, track 0

        Command(0x46, 1, 0, 0, 0xC1, 2, 0xC1, 0x2A, 0xFF);
        Assert.Equal(new byte[] { 0x49, 0, 0, 0, 0, 0xC1, 2 }, Result());

        Command(0x0F, 1, 2);
        Command(0x08);
        Assert.Equal(new byte[] { 0x69, 2 }, Result());
    }

    [Fact]
    public void Drives_2_and_3_are_drives_0_and_1()
    {
        Command(0x04, 2);
        Assert.Equal(new byte[] { 0x32 }, Result());
    }

    [Fact]
    public void Motor_off_makes_the_drive_not_ready()
    {
        _fdc.MotorOn = false;
        Command(0x04, 0);
        Assert.Equal(new byte[] { 0x10 }, Result());
    }

    [Fact]
    public void Invalid_command_returns_one_byte()
    {
        Command(0x1F);
        Assert.Equal(new byte[] { 0x80 }, Result());
    }

    [Fact]
    public void Write_then_read_back()
    {
        Command(0x45, 0, 0, 0, 0xC2, 2, 0xC2, 0x2A, 0xFF);
        int written = 0;
        while ((_fdc.ReadStatus() & 0xE0) == 0xA0) _fdc.WriteData((byte)written++);
        Assert.Equal(512, written);
        Assert.Equal(new byte[] { 0x40, 0x80, 0x00, 1, 0, 1, 2 }, Result());
        Assert.Equal(1, _fdc.Drives[0].Disk!.Writes);   // so the front end saves the disk

        var (data, _) = ReadData(0xC2, 0xC2);
        Assert.Equal(Enumerable.Range(0, 512).Select(i => (byte)i), data);
    }

    [Fact]
    public void Format_then_read_back()
    {
        Command(0x0F, 0, 1);
        Command(0x08);
        Result();
        Command(0x4D, 0, 2, 3, 0x52, 0xE5);
        foreach (byte r in new byte[] { 0x01, 0x02, 0x03 }) Command(1, 0, r, 2);   // C H R N each
        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 1, 0, 3, 2 }, Result());

        Command(0x46, 0, 1, 0, 0x02, 2, 0x02, 0x2A, 0xFF);
        var data = ExecutionData();
        Assert.Equal(512, data.Length);
        Assert.All(data, b => Assert.Equal(0xE5, b));
        Result();
    }
}
