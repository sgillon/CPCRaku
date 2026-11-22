using CPCRaku.Core.Memory;

namespace CPCRaku.Tests;

public class RomCatalogueTests
{
    public static TheoryData<string> RomFiles => new(RomCatalogue.All.Select(rom => rom.FileName));

    [Theory]
    [MemberData(nameof(RomFiles))]
    public void Bundled_rom_is_present_and_recognised(string fileName)
    {
        byte[] image = File.ReadAllBytes(Path.Combine(RepoPaths.Roms, fileName));

        var rom = RomCatalogue.Identify(image);

        Assert.NotNull(rom);
        Assert.Equal(fileName, rom.FileName);
    }

    [Fact]
    public void Permission_notice_ships_with_the_roms()
    {
        Assert.True(File.Exists(Path.Combine(RepoPaths.Roms, "amstrad-rom-permissions.txt")));
    }

    [Fact]
    public void Firmware_copyright_messages_are_intact()
    {
        // Amstrad's permission depends on the copyright messages being unaltered.
        foreach (var name in new[] { "OS_464.ROM", "OS_6128.ROM" })
        {
            string text = new(File.ReadAllBytes(Path.Combine(RepoPaths.Roms, name)).Select(b => (char)(b & 0x7F)).ToArray());
            Assert.Contains("Amstrad Consumer Electronics plc", text);
            Assert.Contains("Locomotive Software Ltd.", text);
        }
    }

    [Fact]
    public void Unknown_or_wrongly_sized_images_are_not_identified()
    {
        Assert.Null(RomCatalogue.Identify(new byte[RomCatalogue.RomSize]));
        Assert.Null(RomCatalogue.Identify(new byte[100]));
    }

    [Fact]
    public void Each_machine_has_an_os_and_a_basic()
    {
        Assert.Equal(2, RomCatalogue.All.Count(rom => rom.Role == RomRole.Os));
        Assert.Equal(2, RomCatalogue.All.Count(rom => rom.Role == RomRole.Basic));
        Assert.Single(RomCatalogue.All, rom => rom.Role == RomRole.Amsdos);
    }
}
