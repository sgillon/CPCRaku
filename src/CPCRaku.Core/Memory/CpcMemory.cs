using Z80Core;

namespace CPCRaku.Core.Memory;

/// <summary>
/// The CPU's view of memory: RAM in 16K banks, with the lower ROM (the OS) and
/// the selected upper ROM paged over it for reading. Writes always go to RAM.
/// </summary>
/// <remarks>
/// The 6128 has eight banks of RAM: 0 to 3 are the base 64K, 4 to 7 the
/// extra 64K that the RAM configurations page in. The video hardware always
/// reads the base 64K (<see cref="VideoRead"/>), whatever the CPU sees.
/// </remarks>
public sealed class CpcMemory : IMemory
{
    public const int BankSize = 0x4000;

    /// <summary>Which bank appears in each quarter of the address space, for each RAM configuration.</summary>
    private static readonly int[][] Configurations =
    [
        [0, 1, 2, 3],
        [0, 1, 2, 7],
        [4, 5, 6, 7],
        [0, 3, 2, 7],
        [0, 4, 2, 3],
        [0, 5, 2, 3],
        [0, 6, 2, 3],
        [0, 7, 2, 3],
    ];

    private readonly byte[][] _ram;
    private readonly byte[] _lowerRom;
    private readonly byte[]?[] _upperRoms = new byte[]?[256];
    private readonly byte[][] _read = new byte[4][];
    private readonly byte[][] _write = new byte[4][];

    public CpcMemory(int ramBanks, byte[] lowerRom)
    {
        if (ramBanks is not (4 or 8)) throw new ArgumentOutOfRangeException(nameof(ramBanks), "A CPC has 64K or 128K.");
        if (lowerRom.Length != BankSize) throw new ArgumentException("The lower ROM must be 16K.", nameof(lowerRom));
        _ram = new byte[ramBanks][];
        for (int i = 0; i < ramBanks; i++) _ram[i] = new byte[BankSize];
        _lowerRom = lowerRom;
        Reset();
    }

    public bool LowerRomEnabled { get; private set; }
    public bool UpperRomEnabled { get; private set; }

    /// <summary>The lower ROM (the firmware), whether or not it's paged in.</summary>
    public ReadOnlySpan<byte> LowerRom => _lowerRom;

    /// <summary>The upper ROM number last written to &amp;DFxx.</summary>
    public int SelectedUpperRom { get; private set; }

    /// <summary>The 6128 RAM configuration, 0 to 7 (always 0 on a 464).</summary>
    public int RamConfiguration { get; private set; }

    public bool Has128K => _ram.Length == 8;

    /// <summary>The 16K RAM banks: 4, or 8 with the extra 64K.</summary>
    public int RamBanks => _ram.Length;

    /// <summary>
    /// Called when software chooses a RAM configuration other than 0 on a 64K
    /// machine, which ignores it: a sign it wants a 6128's extra 64K.
    /// </summary>
    public Action? ExtraMemoryIgnored { get; set; }

    /// <summary>Installs an upper ROM. ROM 0 (BASIC) must be present: it answers for any number nothing else does.</summary>
    public void InstallUpperRom(int number, byte[] rom)
    {
        if (rom.Length != BankSize) throw new ArgumentException("An upper ROM must be 16K.", nameof(rom));
        _upperRoms[number] = rom;
        Remap();
    }

    public void Reset()
    {
        foreach (var bank in _ram) Array.Clear(bank);
        LowerRomEnabled = UpperRomEnabled = true;
        SelectedUpperRom = 0;
        RamConfiguration = 0;
        Remap();
    }

    public void SetRomEnables(bool lower, bool upper)
    {
        LowerRomEnabled = lower;
        UpperRomEnabled = upper;
        Remap();
    }

    public void SelectUpperRom(int number)
    {
        SelectedUpperRom = number & 0xFF;
        Remap();
    }

    public void SetRamConfiguration(int configuration)
    {
        if (!Has128K)
        {
            if ((configuration & 7) != 0) ExtraMemoryIgnored?.Invoke();
            return;
        }
        RamConfiguration = configuration & 7;
        Remap();
    }

    public byte Read(ushort address) => _read[address >> 14][address & 0x3FFF];

    public void Write(ushort address, byte value) => _write[address >> 14][address & 0x3FFF] = value;

    /// <summary>
    /// The RAM the CPU sees at an address with the ROMs switched off: what a
    /// write would change. AMSDOS saves from RAM like this even under a ROM.
    /// </summary>
    public byte ReadRam(ushort address) => _write[address >> 14][address & 0x3FFF];

    /// <summary>A byte of the base 64K, as the video hardware sees it.</summary>
    public byte VideoRead(int address) => _ram[(address >> 14) & 3][address & 0x3FFF];

    /// <summary>A RAM bank, for tests and diagnostics.</summary>
    public ReadOnlySpan<byte> Bank(int bank) => _ram[bank];

    /// <summary>The RAM and what's switched in, for a save state (the ROMs come with the machine).</summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_ram.Length);
        foreach (var bank in _ram) w.WriteBlock(bank);
        w.Write(LowerRomEnabled);
        w.Write(UpperRomEnabled);
        w.Write(SelectedUpperRom);
        w.Write(RamConfiguration);
    }

    internal void LoadState(State.StateReader r)
    {
        if (r.ReadInt32() != _ram.Length) throw State.StateReader.Damaged();
        foreach (var bank in _ram) r.ReadBlockInto(bank);
        LowerRomEnabled = r.ReadBoolean();
        UpperRomEnabled = r.ReadBoolean();
        SelectedUpperRom = r.ReadInt(0, 255);
        RamConfiguration = r.ReadInt(0, 7);
        Remap();
    }

    private void Remap()
    {
        var banks = Configurations[RamConfiguration];
        for (int quarter = 0; quarter < 4; quarter++) _read[quarter] = _write[quarter] = _ram[banks[quarter]];
        if (LowerRomEnabled) _read[0] = _lowerRom;
        if (UpperRomEnabled) _read[3] = _upperRoms[SelectedUpperRom] ?? _upperRoms[0] ?? _ram[banks[3]];
    }
}
