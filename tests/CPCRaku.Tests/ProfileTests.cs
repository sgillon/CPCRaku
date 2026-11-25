using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Media;
using CPCRaku.Profiles;

namespace CPCRaku.Tests;

public class IniFileTests
{
    [Fact]
    public void Reads_sections_settings_and_bare_keys()
    {
        var warnings = new List<string>();
        var lines = IniFile.Parse("""
            ; a comment
            [Game]
            name = Pirates!

            [Match]
            PICK.BAS = 5D1F0A3C
              ID.BIN
            # another comment
            [Prompts]
            GAME SAVE DISK = save
            """, (n, m) => warnings.Add($"{n}: {m}"));

        Assert.Empty(warnings);
        var expected = new (string, string, string?, int)[]
        {
            ("Game", "name", "Pirates!", 3), ("Match", "PICK.BAS", "5D1F0A3C", 6), ("Match", "ID.BIN", null, 7),
            ("Prompts", "GAME SAVE DISK", "save", 10),
        };
        Assert.Equal(expected, lines.Select(l => (l.Section, l.Key, l.Value, l.LineNumber)));
    }

    [Fact]
    public void Says_which_lines_it_can_t_read()
    {
        var warnings = new List<int>();
        IniFile.Parse("[Game\n= nothing\n[]\n", (n, _) => warnings.Add(n));
        Assert.Equal([1, 2, 3], warnings);
    }
}

public class GameProfileTests
{
    private static GameProfile Parse(string text, List<string>? warnings = null) =>
        GameProfile.Parse(text, Path.Combine("profiles", "Test.ini"), m => (warnings ?? throw new Xunit.Sdk.XunitException(m)).Add(m));

    [Fact]
    public void Reads_every_setting()
    {
        var profile = Parse("""
            [game]
            name = Example
            [MATCH]
            example.bin = 1a2b3c4d
            LEVELS
            [Saving]
            method = Save Disk
            [Prompts]
            insert  side   b = 2
            Insert save disk = save
            [Disk Changes]
            next disk on any press = yes
            """);

        Assert.Equal("Example", profile.Name);
        Assert.Equal([new MatchFile("EXAMPLE.BIN", 0x1A2B3C4D), new MatchFile("LEVELS", null)], profile.Match);
        Assert.Equal(SavingMethod.SaveDisk, profile.Saving);
        Assert.Equal([new PromptRule("INSERT SIDE B", 2), new PromptRule("INSERT SAVE DISK", null)], profile.Prompts);
        Assert.True(profile.NextDiskOnAnyPress);
    }

    [Fact]
    public void Says_what_it_doesn_t_understand_and_carries_on()
    {
        var warnings = new List<string>();
        var profile = Parse("""
            name = outside
            [Game]
            colour = red
            [Saving]
            method = tape
            [Prompts]
            SIDE 3 = three
            [Match]
            *.BIN
            ID.BIN = not a checksum
            [Disk Changes]
            next disk on any press = maybe
            [Extras]
            anything = 1
            """, warnings);

        Assert.Equal("Test", profile.Name);   // from the file name
        Assert.Equal(SavingMethod.Files, profile.Saving);
        Assert.Empty(profile.Prompts);
        Assert.Equal([1, 3, 5, 7, 9, 10, 12, 14],
            warnings.SkipLast(1).Select(w => int.Parse(System.Text.RegularExpressions.Regex.Match(w, @"^Test\.ini line (\d+): ").Groups[1].Value)));
        Assert.StartsWith("Test.ini: no [Match] files", warnings[^1]);
    }

    private static StoredFile File(string fullName, byte fill, int disk = 0)
    {
        var name = AmsdosName.Parse(fullName)!;
        return new StoredFile(0, name.Name, name.Extension ?? "", DiskBuilder.WithHeader(fullName, AmsdosHeader.TypeBinary, 0x4000, DiskBuilder.Filled(10, fill)), disk);
    }

    [Fact]
    public void Matches_by_name_and_by_checksum()
    {
        var files = new[] { File("PICK.BAS", 1), File("ID.BIN", 2) };
        uint pick = GameProfile.Checksum(files[0]);
        Assert.Equal(Crc32.Of(DiskBuilder.Filled(10, 1)), pick);   // the data, not the header

        Assert.True(Parse("[Match]\npick.bas\nID.BIN").Matches(files));
        Assert.True(Parse($"[Match]\nPICK.BAS = {pick:X8}").Matches(files));
        Assert.False(Parse("[Match]\nPICK.BAS = 12345678").Matches(files));   // another version
        Assert.False(Parse("[Match]\nPICK.BAS\nTOWN.BAS").Matches(files));    // not all there
    }

    [Theory]
    // Pirates: bit 7 marks the ends of its lines, and &A3 is a box character.
    [InlineData("\u00A3INSERT GAME SAVE DIS\u00CBTHEN..\u00AE PRESS THE TRIGGER\u00AE", "save")]
    [InlineData("INSERT A FORMATTED DISK THEN.. PRESS THE TRIGGER", "save")]
    [InlineData("INSERT YOUR GAME SAVE DISK\u00A3 THEN  PRESS TRIGGER", "save")]
    [InlineData("\u00A3INSERT GAME DISK SIDE 2\u00A3THEN..\u00AE PRESS THE TRIGGER", "2")]
    [InlineData("LOAD COMPLETED, NOW\r\n\u001F\u0002\u0003INSERT  GAME DISK (SIDE 1)", "1")]
    [InlineData("INSERT GAME DISK SIDE 2 ... INSERT A FORMATTED DISK", "save")]   // the last one printed counts
    [InlineData("INSERT A FORMATTED DISK ... INSERT GAME DISK SIDE 2", "2")]
    [InlineData(" CITIES TAKE SUN SIGHT SAVE GAME", null)]   // Pirates' town menu
    [InlineData("", null)]
    public void Finds_the_prompt_printed_last(string printed, string? disk)
    {
        var profile = Parse("""
            [Match]
            ID.BIN
            [Prompts]
            GAME SAVE DISK = save
            A FORMATTED DISK = save
            SIDE 1 = 1
            SIDE 2 = 2
            """);
        var prompt = profile.LatestPrompt(printed);
        Assert.Equal(disk, prompt is null ? null : prompt.Disk?.ToString() ?? "save");
    }

    /// <summary>The profiles that come with CPCRaku, and the template, read with no complaints.</summary>
    [Fact]
    public void The_shipped_profiles_and_the_template_are_understood()
    {
        string folder = Path.Combine(RepoPaths.Root, "profiles");
        var files = Directory.GetFiles(folder, "*.ini");
        Assert.Contains(files, f => Path.GetFileName(f) == "_template.ini");
        foreach (string path in files)
        {
            var warnings = new List<string>();
            var profile = GameProfile.Load(path, warnings.Add);
            Assert.Empty(warnings);
            Assert.NotEmpty(profile.Match);
        }
    }
}

public class ProfileLibraryTests
{
    private static void Write(string folder, string fileName, string text)
    {
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(Path.Combine(folder, fileName), text);
    }

    private static StoredFile Named(string fullName)
    {
        var name = AmsdosName.Parse(fullName)!;
        return new StoredFile(0, name.Name, name.Extension ?? "", DiskBuilder.Filled(128, 0x1A), 0);
    }

    [Fact]
    public void The_user_s_own_profiles_win_and_the_template_is_skipped()
    {
        using var temp = new TempFolder();
        string shipped = Path.Combine(temp.Path, "profiles"), user = Path.Combine(shipped, "user");
        Write(shipped, "_template.ini", "[Game]\nname = Template\n[Match]\nA.BIN");
        Write(shipped, "Game.ini", "[Game]\nname = Shipped\n[Match]\nA.BIN");
        Write(user, "Game.ini", "[Game]\nname = Mine\n[Match]\nA.BIN");
        Write(shipped, "Other.ini", "[Game]\nname = Other\n[Match]\nA.BIN\nB.BIN");

        var warnings = new List<string>();
        var library = ProfileLibrary.Load(shipped, user, warnings.Add);
        Assert.Empty(warnings);
        Assert.Equal(["Mine", "Other"], library.Profiles.Select(p => p.Name).Order());

        Assert.Equal("Mine", library.Find([Named("A.BIN"), Named("B.BIN")])!.Name);   // the user's, though Other names more
        Assert.Null(library.Find([Named("C.BIN")]));
    }

    [Fact]
    public void The_profile_naming_the_most_files_wins()
    {
        var one = GameProfile.Parse("[Match]\nA.BIN", "One.ini", _ => { });
        var two = GameProfile.Parse("[Match]\nA.BIN\nB.BIN", "Two.ini", _ => { });
        Assert.Same(two, ProfileLibrary.Of(one, two).Find([Named("A.BIN"), Named("B.BIN")]));
        Assert.Same(one, ProfileLibrary.Of(one, two).Find([Named("A.BIN")]));
    }

    [Fact]
    public void Missing_folders_mean_no_profiles() =>
        Assert.Empty(ProfileLibrary.Load(@"Z:\nowhere\profiles", @"Z:\nowhere\profiles\user", _ => { }).Profiles);
}

public class ProfileDiskChooserTests
{
    private static byte[] Binary(string name, byte fill, int length = 100) =>
        DiskBuilder.WithHeader(name, AmsdosHeader.TypeBinary, 0x4000, DiskBuilder.Filled(length, fill));

    private static readonly GameProfile Pirates = GameProfile.Load(Path.Combine(RepoPaths.Root, "profiles", "Pirates.ini"), m => Assert.Fail(m));

    /// <summary>Pirates' two game disks, with ID.BIN holding 1 and 2, then a save disk.</summary>
    private static FileStore PiratesDisks(DskImage? saveDisk = null)
    {
        var store = new FileStore(
            [DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 1, 1)), ("PICK.BAS", Binary("PICK.BAS", 9)), ("PIRATES.BIN", Binary("PIRATES.BIN", 9))),
             DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 2, 1)), ("TOWN.BAS", Binary("TOWN.BAS", 9))),
             saveDisk ?? DskImage.BlankData("Save disk.dsk")],
            saveDisk: 2);
        store.Choosers.Insert(0, new ProfileDiskChooser(Pirates));
        return store;
    }

    private static StoredFile? Check(FileStore store, string printed, bool pressed = true) =>
        store.Open(AmsdosName.Parse("ID")!, context: new OpenContext(pressed, printed));

    [Fact]
    public void Pirates_profile_matches_Pirates()
    {
        Assert.Equal(SavingMethod.SaveDisk, Pirates.Saving);
        Assert.True(Pirates.Matches(PiratesDisks().DiskFiles));
    }

    /// <summary>Pirates' saves, as the game asks for each disk.</summary>
    [Fact]
    public void Each_disk_goes_in_when_the_game_asks_for_it()
    {
        var store = PiratesDisks();

        Assert.Equal(2, Check(store, "INSERT GAME DISK SIDE 2 THEN PRESS THE TRIGGER")!.Data[0]);
        Assert.Equal(2, Check(store, "CITIES TAKE SUN SIGHT SAVE GAME")!.Data[0]);   // a menu pick, then a check: the disk stays
        Assert.Equal(2, Check(store, "RETURN")!.Data[0]);                            // and again: no repeated-open rule
        Assert.Equal(1, store.CurrentDisk);

        Assert.Null(Check(store, "INSERT A FORMATTED DISK THEN.. PRESS THE TRIGGER"));   // blank: nothing to read
        Assert.True(store.SaveDiskIn);                                                   // and no looking on other disks
        Assert.Null(Check(store, "SAVED GAME 1"));
        Assert.True(store.SaveDiskIn);

        Assert.Equal(1, Check(store, "INSERT GAME DISK (SIDE 1) THEN PRESS THE TRIGGER")!.Data[0]);
        Assert.Equal(1, Check(store, "INSERT GAME DISK SIDE 2", pressed: false)!.Data[0]);   // not answered yet
    }

    [Fact]
    public void A_save_disk_with_an_ID_file_answers_for_itself()
    {
        var store = PiratesDisks(DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 3, 1)), ("SGAME1.BIN", Binary("SGAME1.BIN", 5))));
        Assert.Equal(3, Check(store, "INSERT GAME SAVE DISK THEN.. PRESS THE TRIGGER")!.Data[0]);
        Assert.Equal(5, store.Open(AmsdosName.Parse("SGAME1")!)!.Data[0]);
        Assert.Null(store.Open(AmsdosName.Parse("SGAME2")!));   // not saved: AMSDOS looks on the save disk
        Assert.True(store.SaveDiskIn);
        Assert.Equal(9, store.Open(AmsdosName.Parse("TOWN.BAS")!)!.Data[0]);   // only on another disk: the standard rules fetch it
        Assert.Equal(1, store.CurrentDisk);
    }

    [Fact]
    public void A_prompt_for_a_disk_there_isn_t_is_ignored()
    {
        var profile = GameProfile.Parse("[Match]\nID.BIN\n[Prompts]\nSAVE DISK = save\nSIDE 3 = 3", "x.ini", m => Assert.Fail(m));
        var store = new FileStore([DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 1, 1))), DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 2, 1)))]);
        store.Choosers.Insert(0, new ProfileDiskChooser(profile));
        Assert.Equal(1, Check(store, "INSERT SAVE DISK")!.Data[0]);   // no save disk
        Assert.Equal(1, Check(store, "INSERT SIDE 3")!.Data[0]);      // and two disks
        Assert.Equal(0, store.CurrentDisk);
    }

    [Fact]
    public void Next_disk_on_any_press_goes_round_the_disks_with_the_file()
    {
        var store = PiratesDisks(DiskBuilder.AmsdosData(("ID.BIN", Binary("ID.BIN", 3, 1))));
        store.Choosers[0] = new ProfileDiskChooser(new GameProfile { Name = "Press", Path = "press.ini", NextDiskOnAnyPress = true });
        Assert.Equal(1, Check(store, "", pressed: false)!.Data[0]);
        Assert.Equal(2, Check(store, "")!.Data[0]);
        Assert.Equal(3, Check(store, "")!.Data[0]);
        Assert.Equal(1, Check(store, "")!.Data[0]);
        Assert.Equal(9, store.Open(AmsdosName.Parse("PICK.BAS")!, context: new OpenContext(true, ""))!.Data[0]);   // not a disk check: too big
        Assert.Equal(0, store.CurrentDisk);
    }

    [Fact]
    public void Next_disk_on_any_press_goes_round_the_disks_when_the_directory_is_read()
    {
        var store = PiratesDisks();
        store.Choosers[0] = new ProfileDiskChooser(new GameProfile { Name = "Press", Path = "press.ini", NextDiskOnAnyPress = true });
        var pressed = new OpenContext(true, "");

        store.ChooseForSector(0, 0, 0xC1, false, default);   // no press
        Assert.Equal(0, store.CurrentDisk);
        store.ChooseForSector(10, 0, 0x71, false, pressed);  // not the directory
        store.ChooseForSector(0, 0, 0xC1, true, pressed);    // a write
        Assert.Equal(0, store.CurrentDisk);

        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(1, store.CurrentDisk);
        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(2, store.CurrentDisk);
        store.ChooseForSector(0, 0, 0xC1, false, pressed);
        Assert.Equal(0, store.CurrentDisk);
    }

    [Fact]
    public void A_prompt_puts_in_its_disk_before_the_game_reads_a_sector()
    {
        var store = PiratesDisks();
        store.ChooseForSector(10, 0, 0xC5, false, new OpenContext(false, "INSERT GAME DISK SIDE 2"));
        Assert.Equal(0, store.CurrentDisk);   // not answered yet
        store.ChooseForSector(10, 0, 0xC5, false, new OpenContext(true, "INSERT GAME DISK SIDE 2"));
        Assert.Equal(1, store.CurrentDisk);
        store.ChooseForSector(10, 0, 0xC5, true, new OpenContext(true, "A FORMATTED DISK"));
        Assert.Equal(2, store.CurrentDisk);
    }
}
