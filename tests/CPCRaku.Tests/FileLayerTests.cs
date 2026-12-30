using System.IO.Compression;
using System.Text;
using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;
using CPCRaku.Profiles;

namespace CPCRaku.Tests;

/// <summary>A folder under the temp directory, deleted afterwards.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cpcraku-test-{Guid.NewGuid():N}");

    public TempFolder() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}

public class AmsdosNameTests
{
    [Theory]
    [InlineData("ghost.scr", null, null, "GHOST", "SCR")]
    [InlineData("code1   .bin", null, null, "CODE1", "BIN")]   // Switchblade pads the name
    [InlineData("DISC", null, null, "DISC", null)]
    [InlineData("disc.", null, null, "DISC", "")]
    [InlineData("A:lords", null, 'A', "LORDS", null)]
    [InlineData("3b:x.y", 3, 'B', "X", "Y")]
    public void Parses_names_as_AMSDOS_does(string text, int? user, char? drive, string name, string? extension) =>
        Assert.Equal(new AmsdosName(user, drive, name, extension), AmsdosName.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("*.BAS")]
    [InlineData("GAME?.BIN")]
    [InlineData("TOOLONGNAME")]
    [InlineData("A.BASIC")]
    [InlineData("16:X")]
    [InlineData("C:X")]
    public void Leaves_wildcards_and_bad_names_to_AMSDOS(string text) => Assert.Null(AmsdosName.Parse(text));

    [Fact]
    public void Ignores_bit_7() =>
        Assert.Equal("DISC", AmsdosName.Parse([(byte)'D', (byte)'I', (byte)'S', (byte)('C' | 0x80)])!.Name);

    [Fact]
    public void A_name_without_an_extension_tries_blank_then_BAS_then_BIN() =>
        Assert.Equal(new[] { "", "BAS", "BIN" }, AmsdosName.Parse("GAME")!.Extensions);
}

public class AmsdosHeaderTests
{
    [Fact]
    public void A_created_header_is_recognised_and_read_back()
    {
        var header = AmsdosHeader.Create(0, "GAME", "BIN", AmsdosHeader.TypeBinary, 0x4000, 0x1234, 0x4010);
        Assert.True(AmsdosHeader.IsPresent(header));
        Assert.Equal(AmsdosHeader.TypeBinary, header[AmsdosHeader.Type]);
        Assert.Equal(0x4000, AmsdosHeader.Word(header, AmsdosHeader.LoadAddress));
        Assert.Equal(0x1234, AmsdosHeader.Word(header, AmsdosHeader.LogicalLength));
        Assert.Equal(0x1234, AmsdosHeader.Length(header));
        Assert.Equal(0x4010, AmsdosHeader.Word(header, AmsdosHeader.EntryAddress));
        Assert.Equal("GAME    BIN", Encoding.ASCII.GetString(header, 1, 11));
    }

    [Fact]
    public void Text_has_no_header()
    {
        Assert.False(AmsdosHeader.IsPresent(DiskBuilder.AsciiBasic("10 PRINT \"HELLO\"", "20 GOTO 10").Concat(new byte[128]).ToArray()));
        Assert.False(AmsdosHeader.IsPresent(new byte[100]));   // too short
    }

    [Theory]
    [InlineData(AmsdosHeader.TypeAscii, true)]
    [InlineData(AmsdosHeader.TypeBasic, false)]
    [InlineData(AmsdosHeader.TypeProtectedBasic, false)]
    [InlineData(AmsdosHeader.TypeBinary, false)]
    public void Knows_the_ASCII_type(byte type, bool ascii) => Assert.Equal(ascii, AmsdosHeader.IsAscii(type));
}

public class AmsdosProtectionTests
{
    [Fact]
    public void Scrambling_twice_gives_the_original()
    {
        var original = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var data = original.ToArray();
        AmsdosProtection.Apply(data);
        Assert.NotEqual(original, data);
        AmsdosProtection.Apply(data);
        Assert.Equal(original, data);
    }

    /// <summary>The key measured from Pirates' PICK.BAS: it starts AB 2C ED EA and restarts every 128 bytes.</summary>
    [Fact]
    public void The_key_restarts_with_each_record()
    {
        var data = new byte[256];
        AmsdosProtection.Apply(data);
        Assert.Equal(new byte[] { 0xAB, 0x2C, 0xED, 0xEA }, data[..4]);
        Assert.Equal(data[..128], data[128..]);
    }

    [Fact]
    public void Odd_types_are_protected()
    {
        Assert.True(AmsdosProtection.IsProtected(AmsdosHeader.TypeProtectedBasic));
        Assert.False(AmsdosProtection.IsProtected(AmsdosHeader.TypeBasic));
        Assert.False(AmsdosProtection.IsProtected(AmsdosHeader.TypeBinary));
    }
}

public class AmsdosContentsTests
{
    private static readonly byte[] Big = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_a_file_through_its_blocks(bool system)
    {
        var disk = DiskBuilder.Amsdos(system, ("SMALL.BIN", DiskBuilder.Filled(300, 1)), ("BIG.BIN", Big));
        var directory = AmsdosDirectory.Read(disk);
        var contents = directory.ReadContents(disk, directory.Files.Single(f => f.Name == "BIG"));
        Assert.NotNull(contents);
        Assert.Equal(40 * 128, contents.Length);   // whole records
        Assert.Equal(Big, contents[..Big.Length]);
    }

    [Fact]
    public void A_missing_sector_makes_the_file_unreadable()
    {
        var disk = DiskBuilder.AmsdosData(("BIG.BIN", Big));
        disk.Track(1, 0).Sectors.RemoveAt(0);   // &C1 on track 1: the second half of block 4
        var directory = AmsdosDirectory.Read(disk);
        Assert.Null(directory.ReadContents(disk, directory.Files.Single()));
    }
}

public class FileStoreTests
{
    private static byte[] Binary(string name, byte fill, int length = 100) =>
        DiskBuilder.WithHeader(name, AmsdosHeader.TypeBinary, 0x4000, DiskBuilder.Filled(length, fill));

    private static StoredFile? Open(FileStore store, string name) => store.Open(AmsdosName.Parse(name)!);

    [Fact]
    public void Opens_from_the_current_disk_without_swapping()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("GAME.BIN", Binary("GAME.BIN", 1))), DiskBuilder.AmsdosData()]);
        int swaps = 0;
        store.CurrentDiskChanged += _ => swaps++;
        var file = Open(store, "game.bin");
        Assert.NotNull(file);
        Assert.Equal(0, file.Disk);
        Assert.Equal(DiskBuilder.Filled(100, 1), file.Data.ToArray());
        Assert.Equal(0, swaps);
    }

    [Fact]
    public void A_file_on_another_disk_makes_that_disk_current()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("KILL.BAS", Binary("KILL.BAS", 1))),
                                   DiskBuilder.AmsdosData(("LEVEL2.BIN", Binary("LEVEL2.BIN", 2)))]);
        var changes = new List<int>();
        store.CurrentDiskChanged += changes.Add;
        Assert.Equal(1, Open(store, "LEVEL2")!.Disk);
        Assert.Equal(1, store.CurrentDisk);
        Assert.Equal([1], changes);
        Assert.Null(Open(store, "NOWHERE"));
        Assert.Equal(1, store.CurrentDisk);
    }

    [Fact]
    public void Identical_copies_are_shared_and_never_swap()
    {
        var common = Binary("SV.BIN", 3);
        var store = new FileStore([DiskBuilder.AmsdosData(("SV.BIN", common), ("ONE.BIN", Binary("ONE.BIN", 1))),
                                   DiskBuilder.AmsdosData(("SV.BIN", common), ("TWO.BIN", Binary("TWO.BIN", 2)))]);
        Assert.True(store.IsShared(0, "SV", "BIN"));
        Open(store, "TWO.BIN");
        Assert.Equal(1, store.CurrentDisk);
        Open(store, "SV.BIN");
        Open(store, "SV.BIN");   // opened again: still no swap
        Assert.Equal(1, store.CurrentDisk);
    }

    /// <summary>Pirates checks its ID.BIN (01 or 02), and asks again if it's the wrong disk.</summary>
    [Fact]
    public void Opening_a_disk_specific_file_twice_in_a_row_moves_to_the_next_disk()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 1, 1)), ("A.BIN", Binary("A.BIN", 9))),
                                   DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 2, 1)))]);
        Assert.False(store.IsShared(0, "ID", "BIN"));

        Assert.Equal(1, Open(store, "ID.BIN")!.Data[0]);
        Assert.Equal(2, Open(store, "ID.BIN")!.Data[0]);   // the game asked again: turn the disk over
        Assert.Equal(1, store.CurrentDisk);
        Assert.Equal(1, Open(store, "ID.BIN")!.Data[0]);   // and round again
        Assert.Equal(0, store.CurrentDisk);

        Open(store, "A.BIN");
        Assert.Equal(1, Open(store, "ID.BIN")!.Data[0]);   // something else came between: no swap
        Assert.Equal(0, store.CurrentDisk);
    }

    /// <summary>Page Up and Page Down: the disk the player puts in stays for the game's next look.</summary>
    [Fact]
    public void A_disk_put_in_by_hand_stays_for_the_next_look()
    {
        var store = new FileStore([
            DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 1, 1)), ("A.BIN", Binary("A.BIN", 9))),
            DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 2, 1)))]);
        store.Choosers.Insert(0, new ProfileDiskChooser(new GameProfile { Name = "Test", Path = "test.ini", NextDiskOnAnyPress = true }));
        var pressed = new OpenContext(true, "");
        StoredFile? OpenPressed(string name) => store.Open(AmsdosName.Parse(name)!, 0, pressed);

        // A press, then a disk check, would move it on: not straight after the player's change.
        store.ChangeDiskByHand(1);
        Assert.Equal(2, OpenPressed("ID.BIN")!.Data[0]);
        Assert.Equal(1, store.CurrentDisk);
        Assert.Equal(1, OpenPressed("ID.BIN")!.Data[0]);   // the next look, as usual
        Assert.Equal(0, store.CurrentDisk);

        // Nor does the same check made again (the repeated-open rule).
        store.ChangeDiskByHand(0);
        Assert.Equal(1, Open(store, "ID.BIN")!.Data[0]);
        Assert.Equal(0, store.CurrentDisk);

        // Or a directory read after a press.
        store.ChangeDiskByHand(1);
        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(1, store.CurrentDisk);
        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // A file that isn't on it still puts in the disk that has it.
        store.ChangeDiskByHand(1);
        Assert.NotNull(Open(store, "A.BIN"));
        Assert.Equal(0, store.CurrentDisk);
    }

    /// <summary>Prompts and presses are for game profiles: the standard rules ignore them.</summary>
    [Fact]
    public void A_key_press_alone_changes_no_disk()
    {
        var store = new FileStore([
            DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 1, 1)), ("A.BIN", Binary("A.BIN", 9))),
            DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 2, 1)))]);
        Assert.Equal(1, Open(store, "ID.BIN")!.Data[0]);
        Open(store, "A.BIN");
        var answered = new OpenContext(PlayerPressed: true, Printed: "INSERT DISK 2");
        Assert.Equal(1, store.Open(AmsdosName.Parse("ID.BIN")!, context: answered)!.Data[0]);
        Assert.Equal(0, store.CurrentDisk);
    }

    /// <summary>
    /// A disk whose tracks all have sectors &amp;B1 to &amp;B8, track 31's first
    /// sector starting with a block header naming <paramref name="block"/>, as
    /// on the disks of Epyx's games coded by Choice (Summer Games, World Games,
    /// California Games).
    /// </summary>
    private static DskImage ChoiceDisk(char block) =>
        DskImage.Parse(DiskBuilder.Standard(40, c => Enumerable.Range(0, 8).Select(i =>
        {
            var data = new byte[512];
            if (c == 31 && i == 0) "\xAAEV"u8.ToArray().Append((byte)block).ToArray().CopyTo(data, 0);
            return new TestSector((byte)c, 0, (byte)(0xB1 + i), 2, data);
        }).ToList()), $"EV{block}.dsk");

    /// <summary>
    /// The read-again rule: a game checks which disk is in by reading a sector,
    /// asks for another disk, waits for a press, and checks again.
    /// </summary>
    [Fact]
    public void A_sector_read_again_after_a_press_puts_in_the_next_disk_that_differs_there()
    {
        var store = new FileStore([ChoiceDisk('1'), ChoiceDisk('1'), ChoiceDisk('6'), ChoiceDisk('7')]);
        var pressed = new OpenContext(true, "");
        var log = new List<string>();
        store.Log = log.Add;

        // The check, then again after a press. Disk 2's track 31 is the same as
        // disk 1's, so it would fail the same way: disk 3 goes in.
        store.ChooseForSector(31, 0, 0x01, false, default);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(2, store.CurrentDisk);
        Assert.Contains("read track 31's sector &01 again after a press", log[^1]);

        // And on round: disk 4, then disk 1 again.
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(3, store.CurrentDisk);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(0, store.CurrentDisk);
    }

    [Fact]
    public void A_sector_read_again_changes_nothing_without_a_press_or_a_difference_or_after_other_reads()
    {
        var store = new FileStore([ChoiceDisk('1'), ChoiceDisk('6')]);
        var pressed = new OpenContext(true, "");

        // No press: a game reading the same sector twice.
        store.ChooseForSector(31, 0, 0x01, false, default);
        store.ChooseForSector(31, 0, 0x01, false, default);
        Assert.Equal(0, store.CurrentDisk);

        // Another sector read in between.
        store.ChooseForSector(30, 0, 0xB1, false, default);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // A file opened in between.
        store.Open(AmsdosName.Parse("X.BIN")!);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // A write in between.
        store.ChooseForSector(31, 0, 0x01, true, default);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // The same track on both disks.
        store.ChooseForSector(30, 0, 0xB1, false, default);
        store.ChooseForSector(30, 0, 0xB1, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // A disk put in by hand stays for the check made again.
        store.ChooseForSector(31, 0, 0x01, false, default);
        store.ChangeDiskByHand(1);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(1, store.CurrentDisk);
    }

    [Fact]
    public void A_sector_read_again_never_puts_in_the_save_disk()
    {
        var store = new FileStore([ChoiceDisk('1'), DskImage.BlankData("Save disk.dsk")], saveDisk: 1);
        var pressed = new OpenContext(true, "");
        store.ChooseForSector(31, 0, 0x01, false, default);
        store.ChooseForSector(31, 0, 0x01, false, pressed);
        Assert.Equal(0, store.CurrentDisk);

        // Nor moves on from it: a game checking the save disk is its profile's business.
        store.CurrentDisk = 1;
        store.ChooseForSector(0, 0, 0xC1, false, default);
        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(1, store.CurrentDisk);
    }

    private sealed class FixedChooser(DiskChoice choice) : IDiskChooser
    {
        public List<DiskRequest> Requests { get; } = [];
        public List<SectorRequest> SectorRequests { get; } = [];

        public DiskChoice Choose(DiskRequest request)
        {
            Requests.Add(request);
            return choice;
        }

        public DiskChoice ChooseForSector(SectorRequest request)
        {
            SectorRequests.Add(request);
            return choice;
        }
    }

    [Fact]
    public void Sector_reads_go_to_the_choosers_marked_if_they_read_the_directory()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(), DiskBuilder.AmsdosData()]);
        var chooser = new FixedChooser(DiskChoice.Pass);
        store.Choosers.Insert(0, chooser);

        store.ChooseForSector(0, 0, 0xC1, false, new OpenContext(true, "HELLO"));
        store.ChooseForSector(0, 0, 0xC4, false, default);
        store.ChooseForSector(0, 0, 0xC5, false, default);     // past the directory
        store.ChooseForSector(10, 0, 0xC1, false, default);    // another track
        store.ChooseForSector(0, 0, 0xC1, true, default);      // a write

        Assert.Equal([true, true, false, false, false], chooser.SectorRequests.Select(r => r.DirectoryRead));
        var first = chooser.SectorRequests[0];
        Assert.True(first.PlayerPressed);
        Assert.Equal("HELLO", first.Printed);
        Assert.Equal(2, first.Disks);
        Assert.Equal(0, store.CurrentDisk);   // the standard rules keep the disk

        store.Choosers[0] = new FixedChooser(DiskChoice.Insert(1, "testing"));
        store.ChooseForSector(5, 0, 0x71, false, default);
        Assert.Equal(1, store.CurrentDisk);
    }

    [Fact]
    public void Choosers_in_front_decide_first_and_see_the_request()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("A.BIN", Binary("A.BIN", 1))),
                                   DiskBuilder.AmsdosData(("A.BIN", Binary("A.BIN", 2)))]);
        var chooser = new FixedChooser(DiskChoice.Insert(1, "testing"));
        store.Choosers.Insert(0, chooser);

        Assert.Equal(2, store.Open(AmsdosName.Parse("A")!, context: new OpenContext(true, "HELLO"))!.Data[0]);
        var request = Assert.Single(chooser.Requests);
        Assert.Equal("A", request.Name.Name);
        Assert.Equal(0, request.CurrentDisk);
        Assert.True(request.PlayerPressed);
        Assert.Equal("HELLO", request.Printed);
        Assert.False(request.ForWriting);
        var file = Assert.Single(request.Files);
        Assert.Equal("BIN", file.Extension);
        Assert.Equal(2, file.Copies.Count);
        Assert.False(file.OpenedLast);

        store.Choosers[0] = new FixedChooser(DiskChoice.Keep);   // opened again, but kept
        Assert.Equal(2, Open(store, "A.BIN")!.Data[0]);
        store.Choosers[0] = new FixedChooser(DiskChoice.Pass);   // no view: the standard rules decide
        Assert.Equal(1, Open(store, "A.BIN")!.Data[0]);          // opened again: the next disk
    }

    [Fact]
    public void A_name_without_an_extension_tries_blank_then_BAS_then_BIN()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("GAME.BIN", Binary("GAME.BIN", 1)), ("GAME.BAS", Binary("GAME.BAS", 2)))]);
        Assert.Equal("BAS", Open(store, "GAME")!.Extension);
        Assert.Equal("BIN", Open(store, "GAME.BIN")!.Extension);
        Assert.Null(Open(store, "GAME."));   // a blank extension, exactly

        store = new FileStore([DiskBuilder.AmsdosData(("GAME.BIN", Binary("GAME.BIN", 1)), ("GAME", Binary("GAME", 2)))]);
        Assert.Equal("", Open(store, "GAME")!.Extension);
    }

    [Fact]
    public void The_current_disk_is_searched_before_the_others()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("GAME.BIN", Binary("GAME.BIN", 1))),
                                   DiskBuilder.AmsdosData(("GAME.BAS", Binary("GAME.BAS", 2)))]);
        Assert.Equal("BIN", Open(store, "GAME")!.Extension);
        Assert.Equal(0, store.CurrentDisk);
    }

    [Fact]
    public void User_numbers_keep_files_apart()
    {
        var disk = DiskBuilder.AmsdosData(("SECRET.BIN", Binary("SECRET.BIN", 5)));
        disk.Track(0, 0).Sectors.Single(s => s.R == 0xC1).Copies[0][0] = 1;   // move it to user 1
        var store = new FileStore([disk]);
        Assert.Null(Open(store, "SECRET.BIN"));
        Assert.NotNull(Open(store, "1:SECRET.BIN"));
        Assert.NotNull(store.Open(AmsdosName.Parse("SECRET.BIN")!, defaultUser: 1));
    }

    [Fact]
    public void Saved_files_come_first_and_are_kept_in_the_saves_folder()
    {
        using var folder = new TempFolder();
        var disks = new[] { DiskBuilder.AmsdosData(("HISCORE.DAT", Binary("HISCORE.DAT", 1))) };
        var store = new FileStore(disks, folder.Path);
        var saved = Binary("HISCORE.DAT", 7);
        store.Save(0, "HISCORE", "DAT", saved);

        Assert.Equal(saved, File.ReadAllBytes(folder.File("HISCORE.DAT")));
        var file = Open(store, "HISCORE.DAT")!;
        Assert.Equal(-1, file.Disk);
        Assert.Equal(7, file.Data[0]);

        var later = new FileStore(disks, folder.Path);   // the next run
        Assert.Equal(7, Open(later, "HISCORE.DAT")!.Data[0]);
        Assert.Single(later.SavedFiles);
    }

    /// <summary>Software that writes sectors itself, then loads the file through AMSDOS.</summary>
    [Fact]
    public void A_disk_written_to_is_read_again()
    {
        var disk = DiskBuilder.AmsdosData(("DATA.BIN", Binary("DATA.BIN", 1, 300)));
        var store = new FileStore([disk]);
        Assert.Equal(1, Open(store, "DATA.BIN")!.Data[0]);

        var sector = disk.Track(0, 0).Sectors.Single(s => s.R == 0xC5);   // block 2, where the file starts
        var data = sector.Copies[0].ToArray();
        data[AmsdosHeader.Size] = 9;   // the first byte after the header
        sector.Copies = [data];
        disk.NoteWrite();

        Assert.Equal(9, Open(store, "DATA.BIN")!.Data[0]);
    }

    [Fact]
    public void With_the_save_disk_in_its_files_come_before_saved_files()
    {
        using var folder = new TempFolder();
        var saveDisk = DiskBuilder.AmsdosData(("SGAME1.BIN", Binary("SGAME1.BIN", 5)));
        var store = new FileStore([DiskBuilder.AmsdosData(("GAME.BIN", Binary("GAME.BIN", 1))), saveDisk], folder.Path, saveDisk: 1);
        store.Save(0, "SGAME1", "BIN", Binary("SGAME1.BIN", 7));   // saved without the save disk
        Assert.Equal(1, store.GameDisks);

        Assert.Equal(7, Open(store, "SGAME1.BIN")!.Data[0]);   // a game disk in: the saved file, and no change
        Assert.Equal(0, store.CurrentDisk);
        store.CurrentDisk = 1;
        Assert.True(store.SaveDiskIn);
        Assert.Equal(5, Open(store, "SGAME1.BIN")!.Data[0]);

        Assert.Throws<ArgumentOutOfRangeException>(() => new FileStore([saveDisk, DiskBuilder.AmsdosData()], saveDisk: 0));
    }

    [Fact]
    public void A_header_s_length_cuts_the_data()
    {
        var file = new StoredFile(0, "X", "BIN", [.. Binary("X.BIN", 4, 10), .. DiskBuilder.Filled(118, 0x1A)], 0);
        Assert.True(file.HasHeader);
        Assert.Equal(10, file.Data.Length);
    }
}

public class AmsdosTrapsTests
{
    /// <summary>
    /// <c>10 POKE &amp;4000,123:GOTO 10</c>, tokenised by BASIC 1.1. It loops
    /// because when a protected program ends, BASIC wipes memory below HIMEM.
    /// </summary>
    private static readonly byte[] PokeProgram =
        [0x13, 0x00, 0x0A, 0x00, 0xBE, 0x20, 0x1C, 0x00, 0x40, 0x2C, 0x19, 0x7B, 0x01, 0xA0, 0x20, 0x1E, 0x0A, 0x00, 0x00, 0x00, 0x00];

    private static CpcMachine Boot(FileStore store)
    {
        var machine = TestMachines.Create();
        machine.UseFiles(store);
        return machine.RunTo(TestMachines.BootFrames);
    }

    private static void Type(CpcMachine machine, string text, int settleFrames = 50)
    {
        Assert.Equal("", machine.Typing.Enqueue(text));
        while (machine.Typing.IsTyping) machine.RunFrame();
        machine.RunTo(machine.Frame + settleFrames);
    }

    /// <summary>A byte of the base 64K (where BASIC's POKE and LOAD put things).</summary>
    private static byte Peek(CpcMachine machine, int address) => machine.Memory.Bank(address >> 14)[address & 0x3FFF];

    [Fact]
    public void Loads_a_binary_instantly_from_whichever_disk_has_it()
    {
        var disk2 = DiskBuilder.AmsdosData(("DATA.BIN", DiskBuilder.WithHeader("DATA.BIN", AmsdosHeader.TypeBinary, 0x4000, DiskBuilder.Filled(300, 0x5A))));
        var store = new FileStore([DiskBuilder.AmsdosData(), disk2]);
        var machine = Boot(store);
        long diskCommands = machine.Fdc!.CommandsExecuted;

        Type(machine, "MEMORY &4FFF:LOAD\"data\",&5000\n");   // BASIC won't load a binary below HIMEM

        Assert.Equal(0x5A, Peek(machine, 0x5000));
        Assert.Equal(0x5A, Peek(machine, 0x5000 + 299));
        Assert.Equal(0x00, Peek(machine, 0x5000 + 300));
        Assert.Equal(1, store.CurrentDisk);
        Assert.Same(disk2, machine.Fdc.Drives[0].Disk);   // the drive agrees with the store
        Assert.Equal(diskCommands, machine.Fdc.CommandsExecuted);   // not a sector read
        Assert.True(machine.Files!.CallsAnswered > 0);
    }

    /// <summary>Calls a jumpblock entry as a game would: name at &amp;4000, 2K buffer at <paramref name="buffer"/>.</summary>
    private static void CallOpen(CpcMachine machine, ushort entry, string name, ushort buffer)
    {
        var (cpu, memory) = (machine.Cpu, machine.Memory);
        for (int i = 0; i < name.Length; i++) memory.Write((ushort)(0x4000 + i), (byte)name[i]);
        cpu.SP -= 2;
        memory.Write(cpu.SP, 0x34);
        memory.Write((ushort)(cpu.SP + 1), 0x12);
        (cpu.H, cpu.L, cpu.B, cpu.D, cpu.E) = (0x40, 0x00, (byte)name.Length, (byte)(buffer >> 8), (byte)buffer);
        cpu.PC = entry;
        Assert.True(machine.Files!.TryHandle());
        Assert.Equal(0x1234, cpu.PC);
    }

    /// <summary>
    /// Countdown to Doom reads its headerless data file a character at a time,
    /// carrying on past soft ends of file (&amp;1A) until the hard end. Without
    /// that it read &amp;1A for ever, over the firmware.
    /// </summary>
    [Fact]
    public void Reading_carries_on_past_a_soft_end_of_file_as_AMSDOS_does()
    {
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData(("DYN", [1, 0x1A, 2, .. DiskBuilder.Filled(125, 3)]))]));
        var cpu = machine.Cpu;
        CallOpen(machine, AmsdosTraps.InOpen, "DYN", 0x5000);

        (byte A, bool Carry) ReadChar()
        {
            cpu.SP -= 2;
            machine.Memory.Write(cpu.SP, 0x34);
            machine.Memory.Write((ushort)(cpu.SP + 1), 0x12);
            cpu.PC = AmsdosTraps.InChar;
            Assert.True(machine.Files!.TryHandle());
            return (cpu.A, (cpu.F & Z80Core.Z80Cpu.FLAG_C) != 0);
        }

        Assert.Equal((1, true), ReadChar());
        Assert.Equal((AmsdosTraps.ErrorSoftEndOfFile, false), ReadChar());
        Assert.Equal((2, true), ReadChar());
        for (int i = 0; i < 125; i++) Assert.Equal((3, true), ReadChar());
        Assert.Equal((AmsdosTraps.ErrorHardEndOfFile, false), ReadChar());   // the end of its one record
    }

    [Fact]
    public void Opening_a_file_leaves_the_buffer_alone_and_puts_the_header_where_AMSDOS_does()
    {
        // Pirates opens SHIPS.SPR with its BASIC variables as the "buffer", then reads it whole.
        var store = new FileStore([DiskBuilder.AmsdosData(("SHIPS.SPR", DiskBuilder.WithHeader("SHIPS.SPR", AmsdosHeader.TypeBinary, 0x0D01, DiskBuilder.Filled(300, 0x5A))))]);
        var machine = Boot(store);
        var memory = machine.Memory;
        for (int i = 0; i < 0x800; i++) memory.Write((ushort)(0x5000 + i), 0xEE);

        CallOpen(machine, AmsdosTraps.InOpen, "SHIPS.SPR", 0x5000);

        Assert.All(Enumerable.Range(0x5000, 0x800), a => Assert.Equal(0xEE, memory.Read((ushort)a)));
        int hl = machine.Cpu.H << 8 | machine.Cpu.L;
        Assert.Equal(0xA755, hl);   // AMSDOS's workspace (&A700) + &55, as the real AMSDOS returns
        Assert.Equal((byte)'S', memory.Read((ushort)(hl + 1)));
        Assert.Equal(AmsdosHeader.TypeBinary, memory.Read((ushort)(hl + AmsdosHeader.Type)));
        Assert.Equal(0x0D01, machine.Cpu.D << 8 | machine.Cpu.E);   // the load address
    }

    [Fact]
    public void Opening_a_file_to_write_leaves_the_buffer_alone()
    {
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData()]));
        var memory = machine.Memory;
        for (int i = 0; i < 0x800; i++) memory.Write((ushort)(0x5000 + i), 0xEE);

        CallOpen(machine, AmsdosTraps.OutOpen, "SAVED.BIN", 0x5000);

        Assert.All(Enumerable.Range(0x5000, 0x800), a => Assert.Equal(0xEE, memory.Read((ushort)a)));
        Assert.Equal(0xA79F, machine.Cpu.H << 8 | machine.Cpu.L);   // &A700 + &9F, as the real AMSDOS returns
    }

    /// <summary>A game that draws its own "insert disk 2, press the trigger": nothing goes through the firmware.</summary>
    [Fact]
    public void A_profile_can_change_disk_on_a_key_press_before_a_disk_check()
    {
        var store = new FileStore([
            DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.WithHeader("ID.BIN", AmsdosHeader.TypeBinary, 0x5000, [1]))),
            DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.WithHeader("ID.BIN", AmsdosHeader.TypeBinary, 0x5000, [2])))]);
        store.Choosers.Insert(0, new ProfileDiskChooser(new GameProfile { Name = "Test", Path = "test.ini", NextDiskOnAnyPress = true }));
        var machine = Boot(store);

        // Called directly, so that BASIC prints nothing in between.
        CallOpen(machine, AmsdosTraps.InOpen, "ID.BIN", 0x5000);
        CallOpen(machine, AmsdosTraps.InClose, "", 0);
        Assert.Equal(0, store.CurrentDisk);
        var keyboard = machine.Keyboard;
        keyboard.Press(CPCRaku.Core.Input.CpcKey.Shift);
        keyboard.NotePresses();
        keyboard.Release(CPCRaku.Core.Input.CpcKey.Shift);
        CallOpen(machine, AmsdosTraps.InOpen, "ID.BIN", 0x5000);
        Assert.Equal(1, store.CurrentDisk);
    }

    [Fact]
    public void The_text_printed_since_the_last_file_opened_is_kept()
    {
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.Filled(10, 1)))]));
        Type(machine, "PRINT\"INSERT\";CHR$(&C4);\"ISK\"\n");
        Assert.Contains("INSERT\u00C4ISK", machine.Files!.Printed);
        Type(machine, "OPENIN\"ID\":CLOSEIN\n");
        Assert.DoesNotContain("INSERT", machine.Files.Printed);
    }

    [Fact]
    public void Runs_an_ASCII_program_read_a_character_at_a_time()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("P.BAS", DiskBuilder.AsciiBasic("10 POKE &4000,99", "20 POKE &4001,98")))]);
        var machine = Boot(store);
        Type(machine, "RUN\"P\n");
        Assert.Equal(99, Peek(machine, 0x4000));
        Assert.Equal(98, Peek(machine, 0x4001));
    }

    [Fact]
    public void Runs_a_protected_BASIC_program()
    {
        var data = PokeProgram.ToArray();
        AmsdosProtection.Apply(data);   // as AMSDOS stores it
        var store = new FileStore([DiskBuilder.AmsdosData(("PROT.BAS", DiskBuilder.WithHeader("PROT.BAS", AmsdosHeader.TypeProtectedBasic, 0x0170, data)))]);
        var machine = Boot(store);
        Type(machine, "RUN\"PROT\n");
        Assert.Equal(123, Peek(machine, 0x4000));
    }

    [Fact]
    public void Saves_go_to_the_saves_folder_and_load_back()
    {
        using var folder = new TempFolder();
        var store = new FileStore([DiskBuilder.AmsdosData()], folder.Path);
        var machine = Boot(store);

        Type(machine, "POKE &4000,1:POKE &4001,2:SAVE\"out\",B,&4000,2\n");
        var saved = File.ReadAllBytes(folder.File("OUT.BIN"));   // AMSDOS's default extension for binary
        Assert.True(AmsdosHeader.IsPresent(saved));
        Assert.Equal(AmsdosHeader.TypeBinary, saved[AmsdosHeader.Type]);
        Assert.Equal(0x4000, AmsdosHeader.Word(saved, AmsdosHeader.LoadAddress));
        Assert.Equal(2, AmsdosHeader.Length(saved));
        Assert.Equal(new byte[] { 1, 2 }, saved[AmsdosHeader.Size..]);

        Type(machine, "MEMORY &5FFF:LOAD\"out\",&6000\n");
        Assert.Equal(1, Peek(machine, 0x6000));
        Assert.Equal(2, Peek(machine, 0x6001));
    }

    [Fact]
    public void An_ASCII_save_has_no_header_and_ends_with_ctrl_Z()
    {
        using var folder = new TempFolder();
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData()], folder.Path));
        Type(machine, "10 PRINT 1\n");
        Type(machine, "SAVE\"prog\",A\n");
        var saved = File.ReadAllBytes(folder.File("PROG"));
        Assert.False(AmsdosHeader.IsPresent(saved));
        Assert.StartsWith("10 PRINT 1\r\n", Encoding.ASCII.GetString(saved));
        Assert.Equal(0, saved.Length % 128);
        Assert.Equal(0x1A, saved[^1]);
    }

    /// <summary>The classic <c>OPENOUT"d"</c> sets BASIC's buffer aside and writes nothing.</summary>
    [Fact]
    public void Opening_and_closing_an_output_file_saves_nothing()
    {
        using var folder = new TempFolder();
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData()], folder.Path));
        Type(machine, "OPENOUT\"d\":CLOSEOUT\n");
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void A_missing_file_is_left_to_AMSDOS()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("OTHER.BIN", DiskBuilder.Filled(100, 1)))]);
        var machine = Boot(store);
        long diskCommands = machine.Fdc!.CommandsExecuted;
        machine.HasWaitedForKey = false;
        Type(machine, "LOAD\"nope\"\n", 100);
        Assert.True(machine.Fdc.CommandsExecuted > diskCommands);   // AMSDOS read the directory itself
        Assert.True(machine.HasWaitedForKey);                       // and BASIC is back at Ready
    }

    [Fact]
    public void A_profile_can_change_disk_when_the_software_reads_the_directory_itself()
    {
        var store = new FileStore([DiskBuilder.AmsdosData(("ONE.BIN", DiskBuilder.Filled(10, 1))),
                                   DiskBuilder.AmsdosData(("TWO.BIN", DiskBuilder.Filled(10, 2)))]);
        store.Choosers.Insert(0, new ProfileDiskChooser(GameProfile.Parse("""
            [Match]
            ONE.BIN
            [Disk Changes]
            next disk on any press = yes
            """, "press.ini", message => Assert.Fail(message))));
        var machine = Boot(store);

        Type(machine, "CAT\n", 100);    // AMSDOS reads the directory, with no press
        Assert.Equal(0, store.CurrentDisk);
        Assert.Same(store.Disks[0], machine.Fdc!.Drives[0].Disk);

        PressFire(machine);
        Type(machine, "CAT\n", 100);    // a press, then a directory read: the next disk
        Assert.Equal(1, store.CurrentDisk);
        Assert.Same(store.Disks[1], machine.Fdc.Drives[0].Disk);

        Type(machine, "CAT\n", 100);    // the press is used up
        Assert.Equal(1, store.CurrentDisk);
    }

    private static void PressFire(CpcMachine machine)
    {
        machine.Keyboard.Press(CPCRaku.Core.Input.CpcKey.Shift);
        machine.RunFrame();
        machine.Keyboard.Release(CPCRaku.Core.Input.CpcKey.Shift);
        machine.RunFrame();
    }

    /// <summary>A profile like Pirates': a save disk, and prompts for each disk.</summary>
    private static GameProfile PiratesLike => GameProfile.Parse("""
        [Match]
        ID.BIN
        [Saving]
        method = save disk
        [Prompts]
        GAME SAVE DISK = save
        A FORMATTED DISK = save
        SIDE 1 = 1
        SIDE 2 = 2
        """, "pirates-like.ini", message => Assert.Fail(message));

    private static FileStore WithSaveDisk(string? savesFolder = null, DskImage? saveDisk = null)
    {
        var store = new FileStore(
            [DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.WithHeader("ID.BIN", AmsdosHeader.TypeBinary, 0x5000, [1]))),
             DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.WithHeader("ID.BIN", AmsdosHeader.TypeBinary, 0x5000, [2]))),
             saveDisk ?? DskImage.BlankData("Save disk.dsk")],
            savesFolder, saveDisk: 2);
        store.Choosers.Insert(0, new ProfileDiskChooser(PiratesLike));
        return store;
    }

    [Fact]
    public void A_save_disk_prompt_puts_in_the_save_disk_and_AMSDOS_writes_to_it()
    {
        using var folder = new TempFolder();
        var store = WithSaveDisk(folder.Path);
        var machine = Boot(store);
        Type(machine, "MEMORY &4FFF:POKE &5000,0\n");

        Type(machine, "PRINT\"INSERT A FORMATTED DISK\"\n");
        PressFire(machine);
        Type(machine, "LOAD\"ID\"\n", 150);
        Assert.True(store.SaveDiskIn);
        Assert.Same(store.Disks[2], machine.Fdc!.Drives[0].Disk);
        Assert.Equal(0, Peek(machine, 0x5000));   // not on the blank disk, and not taken from a game disk

        Type(machine, "POKE &5000,3:SAVE\"ID.BIN\",B,&5000,1\n", 250);
        var onDisk = AmsdosDirectory.Read(store.Disks[2]).Files.Select(f => f.FullName);
        Assert.Contains("ID.BIN", onDisk);
        Assert.Empty(Directory.GetFiles(folder.Path));   // on the save disk, not kept as a file

        Type(machine, "POKE &5000,0:LOAD\"ID\"\n");
        Assert.Equal(3, Peek(machine, 0x5000));
    }

    [Fact]
    public void A_game_disk_prompt_takes_the_save_disk_out_again()
    {
        var store = WithSaveDisk(saveDisk: DiskBuilder.AmsdosData(("ID.BIN", DiskBuilder.WithHeader("ID.BIN", AmsdosHeader.TypeBinary, 0x5000, [3]))));
        var machine = Boot(store);
        Type(machine, "MEMORY &4FFF\n");

        Type(machine, "PRINT\"INSERT GAME SAVE DISK\"\n");
        PressFire(machine);
        Type(machine, "LOAD\"ID\"\n");
        Assert.Equal(3, Peek(machine, 0x5000));

        Type(machine, "PRINT\"INSERT GAME DISK SIDE 2\"\n");
        PressFire(machine);
        Type(machine, "LOAD\"ID\"\n");
        Assert.Equal(2, Peek(machine, 0x5000));

        Type(machine, "PRINT\"SAVE GAME\"\n");   // a menu, then a check that the disk is still in
        PressFire(machine);
        Type(machine, "LOAD\"ID\"\n");
        Assert.Equal(2, Peek(machine, 0x5000));
    }

    [Fact]
    public void Only_AMSDOS_s_own_jumpblock_entries_are_trapped()
    {
        var machine = Boot(new FileStore([DiskBuilder.AmsdosData()]));
        machine.Cpu.PC = AmsdosTraps.InClose;
        machine.Memory.Write(AmsdosTraps.InClose, 0xC9);   // a program's own RET in the jumpblock
        Assert.False(machine.Files!.TryHandle());
    }
}

public class DiskSavesTests
{
    private static LoadedDisk Disk(string name) => new(DiskBuilder.AmsdosData(("GAME.BIN", DiskBuilder.Filled(100, 1))), name);

    private static void Write(DskImage disk, byte value)
    {
        var sector = disk.Track(5, 0).Sectors[0];
        sector.Copies = [DiskBuilder.Filled(512, value)];
        disk.NoteWrite();
    }

    [Fact]
    public void A_written_disk_is_saved_once_the_drive_is_quiet_and_used_next_time()
    {
        using var folder = new TempFolder();
        var saves = new DiskSaves(folder.Path);
        var disks = saves.Restore([Disk("Side A.dsk"), Disk("Side B.dsk")]);
        string savedPath = folder.File("Side B.dsk");

        Write(disks[1].Disk, 0x77);
        saves.Update(diskCommands: 10);                         // the frame of the write
        for (int frame = 0; frame < DiskSaves.QuietFrames - 1; frame++) saves.Update(diskCommands: 10);
        Assert.False(File.Exists(savedPath));                  // the drive has only just stopped
        saves.Update(diskCommands: 10);
        Assert.True(File.Exists(savedPath));
        Assert.False(File.Exists(folder.File("Side A.dsk")));   // never written to

        var nextRun = new DiskSaves(folder.Path).Restore([Disk("Side A.dsk"), Disk("Side B.dsk")]);
        Assert.Equal(0x77, nextRun[1].Disk.Track(5, 0).Sectors[0].Copies[0][0]);
        Assert.NotEqual(0x77, nextRun[0].Disk.Track(5, 0).Sectors[0].Copies[0][0]);
    }

    [Fact]
    public void Save_writes_whatever_is_left_at_the_end()
    {
        using var folder = new TempFolder();
        var saves = new DiskSaves(folder.Path);
        var disks = saves.Restore([Disk("game.dsk")]);
        saves.Save();
        Assert.Empty(Directory.GetFiles(folder.Path));          // nothing written yet
        Write(disks[0].Disk, 0x12);
        saves.Save();
        Assert.True(File.Exists(folder.File("game.dsk")));
    }

    [Fact]
    public void File_names_are_safe_and_distinct() =>
        Assert.Equal(["1 Disk.dsk", "2 disk.DSK", "a_b.dsk", "Game (Side 1).dsk"],
            DiskSaves.FileNames(["Disk.dsk", "disk.DSK", "a:b", "Game (Side 1).dsk"]));
}

public class PlaylistTests
{
    private static byte[] DiskWith(string fileName) => DiskBuilder.AmsdosBytes(false, (fileName, DiskBuilder.Filled(10, 1)));

    private static string FirstFile(LoadedDisk disk) => AmsdosDirectory.Read(disk.Disk).Files.Single().FullName;

    [Fact]
    public void Reads_entries_and_settings()
    {
        var settings = new Dictionary<string, string>();
        var entries = MediaLoader.ReadPlaylist(
            ["#EXTM3U", "#CPCRAKU:run=PIRATES.BIN", "#CPCRAKU: Model = 6128", "", "a.dsk", "# a comment", @"sub\b.dsk", "#CPCRAKU:run=OTHER.BIN"],
            settings).ToList();
        Assert.Equal(["a.dsk", @"sub\b.dsk"], entries);
        Assert.Equal("PIRATES.BIN", settings["run"]);   // the first one wins
        Assert.Equal("6128", settings["model"]);
    }

    [Fact]
    public void Loads_a_playlist_s_images_relative_to_it()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("sub"));
        File.WriteAllBytes(folder.File("a.dsk"), DiskWith("ONE.BIN"));
        File.WriteAllBytes(Path.Combine(folder.Path, "sub", "b.dsk"), DiskWith("TWO.BIN"));
        File.WriteAllLines(folder.File("Game.m3u"), ["#CPCRAKU:run=ONE.BIN", "a.dsk", @"sub\b.dsk"]);

        var media = MediaLoader.Load([folder.File("Game.m3u")]);
        Assert.Equal(["ONE.BIN", "TWO.BIN"], media.Disks.Select(FirstFile));
        Assert.Equal("Game", media.Name);
        Assert.Equal("ONE.BIN", media.Settings["run"]);
    }

    [Fact]
    public void Several_files_load_in_the_order_given()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.File("Game (Disk 1 of 2).dsk"), DiskWith("ONE.BIN"));
        File.WriteAllBytes(folder.File("Game (Disk 2 of 2).dsk"), DiskWith("TWO.BIN"));
        var media = MediaLoader.Load([folder.File("Game (Disk 2 of 2).dsk"), folder.File("Game (Disk 1 of 2).dsk")]);
        Assert.Equal(["TWO.BIN", "ONE.BIN"], media.Disks.Select(FirstFile));
        Assert.Equal("Game (Disk 2 of 2)", media.Name);
    }

    [Fact]
    public void A_zip_s_disks_load_in_name_order()
    {
        using var folder = new TempFolder();
        WriteZip(folder.File("Game.zip"),
            ("Game (Disk 2 of 2).dsk", DiskWith("TWO.BIN")), ("readme.txt", "hello"u8.ToArray()), ("Game (Disk 1 of 2).dsk", DiskWith("ONE.BIN")));
        var media = MediaLoader.Load([folder.File("Game.zip")]);
        Assert.Equal(["ONE.BIN", "TWO.BIN"], media.Disks.Select(FirstFile));
    }

    [Fact]
    public void A_zip_with_a_playlist_follows_it()
    {
        using var folder = new TempFolder();
        WriteZip(folder.File("Game.zip"),
            ("a.dsk", DiskWith("ONE.BIN")), ("b.dsk", DiskWith("TWO.BIN")),
            ("order.m3u", Encoding.ASCII.GetBytes("#CPCRAKU:model=6128\r\nb.dsk\r\na.dsk\r\n")));
        var media = MediaLoader.Load([folder.File("Game.zip")]);
        Assert.Equal(["TWO.BIN", "ONE.BIN"], media.Disks.Select(FirstFile));
        Assert.Equal("6128", media.Settings["model"]);
    }

    [Fact]
    public void Problems_are_reported()
    {
        using var folder = new TempFolder();
        File.WriteAllLines(folder.File("inner.m3u"), ["a.dsk"]);
        File.WriteAllLines(folder.File("outer.m3u"), ["inner.m3u"]);
        Assert.Throws<InvalidDataException>(() => MediaLoader.Load([folder.File("outer.m3u")]));   // playlists don't nest

        WriteZip(folder.File("Bad.zip"), ("a.dsk", DiskWith("ONE.BIN")), ("list.m3u", "missing.dsk"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => MediaLoader.Load([folder.File("Bad.zip")]));

        File.WriteAllLines(folder.File("empty.m3u"), ["# nothing here"]);
        Assert.Throws<InvalidDataException>(() => MediaLoader.Load([folder.File("empty.m3u")]));
    }

    private static void WriteZip(string path, params (string Name, byte[] Bytes)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
    }
}
