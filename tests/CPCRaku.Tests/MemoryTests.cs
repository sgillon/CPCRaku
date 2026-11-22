using CPCRaku.Core.Memory;

namespace CPCRaku.Tests;

public class MemoryTests
{
    private static byte[] Filled(byte value) => Enumerable.Repeat(value, CpcMemory.BankSize).ToArray();

    private static CpcMemory Create(int banks = 8)
    {
        var memory = new CpcMemory(banks, Filled(0xAA));
        memory.InstallUpperRom(0, Filled(0xB0));
        memory.InstallUpperRom(7, Filled(0xB7));
        return memory;
    }

    [Fact]
    public void Roms_are_read_but_writes_go_to_the_ram_beneath()
    {
        var memory = Create();
        memory.Write(0x0010, 0x12);
        memory.Write(0xC010, 0x34);

        Assert.Equal(0xAA, memory.Read(0x0010));
        Assert.Equal(0xB0, memory.Read(0xC010));

        memory.SetRomEnables(lower: false, upper: false);
        Assert.Equal(0x12, memory.Read(0x0010));
        Assert.Equal(0x34, memory.Read(0xC010));
    }

    [Fact]
    public void Upper_rom_numbers_nothing_answers_give_basic()
    {
        var memory = Create();

        memory.SelectUpperRom(7);
        Assert.Equal(0xB7, memory.Read(0xC000));
        memory.SelectUpperRom(3);
        Assert.Equal(0xB0, memory.Read(0xC000));
    }

    [Theory]
    [InlineData(0, 0, 1, 2, 3)]
    [InlineData(1, 0, 1, 2, 7)]
    [InlineData(2, 4, 5, 6, 7)]
    [InlineData(3, 0, 3, 2, 7)]
    [InlineData(4, 0, 4, 2, 3)]
    [InlineData(5, 0, 5, 2, 3)]
    [InlineData(6, 0, 6, 2, 3)]
    [InlineData(7, 0, 7, 2, 3)]
    public void Ram_configurations_page_the_expected_banks(int configuration, int q0, int q1, int q2, int q3)
    {
        var memory = Create();
        memory.SetRomEnables(lower: false, upper: false);

        // Mark every bank with its own number, through configurations whose mapping is known.
        for (int bank = 0; bank < 4; bank++) memory.Write((ushort)(bank * CpcMemory.BankSize), (byte)bank);
        memory.SetRamConfiguration(2);
        for (int bank = 4; bank < 8; bank++) memory.Write((ushort)((bank - 4) * CpcMemory.BankSize), (byte)bank);

        memory.SetRamConfiguration(configuration);

        Assert.Equal([q0, q1, q2, q3], Enumerable.Range(0, 4).Select(q => (int)memory.Read((ushort)(q * CpcMemory.BankSize))));
    }

    [Fact]
    public void Video_always_reads_the_base_64K()
    {
        var memory = Create();
        memory.SetRamConfiguration(2);
        memory.Write(0xC000, 0x77);    // bank 7

        Assert.Equal(0, memory.VideoRead(0xC000));
        Assert.Equal(0x77, memory.Bank(7)[0]);
    }

    [Fact]
    public void A_464_ignores_ram_configurations()
    {
        var memory = Create(banks: 4);
        memory.SetRamConfiguration(2);

        Assert.Equal(0, memory.RamConfiguration);
    }
}
