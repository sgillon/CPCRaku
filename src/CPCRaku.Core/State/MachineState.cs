using System.IO.Compression;
using CPCRaku.Core.Media;
using Z80Core;

namespace CPCRaku.Core.State;

/// <summary>What a save state says about itself, before it's loaded.</summary>
/// <param name="Model">The CPC it was saved on: it loads only into the same model.</param>
/// <param name="Frame">The machine's frame count when it was saved.</param>
/// <param name="Disks">The names of the machine's disks, in order.</param>
/// <param name="Tapes">The names of its tapes (or tape sides), in order.</param>
/// <param name="SavedAt">When it was saved (UTC).</param>
public sealed record StateInfo(CpcModel Model, long Frame, IReadOnlyList<string> Disks, IReadOnlyList<string> Tapes, DateTime SavedAt);

/// <summary>
/// The whole machine, saved exactly, so that a loaded state carries on as
/// if the machine had never stopped: CPCRaku's own save state format.
/// </summary>
/// <remarks>
/// <para>The file is <see cref="Magic"/>, the format's <see cref="Version"/>
/// (a 32-bit number), then gzip-compressed sections, each a name and a
/// block of bytes. A state of another version is refused rather than
/// loaded wrongly.</para>
/// <para>The ROMs aren't in it, nor the disk and tape images' names beyond
/// a check: a state loads into a machine of the same model with the same
/// media in. The disks' contents are in it, and are put back as they were.
/// Files the game saved to the saves folder are left as they are.</para>
/// <para>The keys and joysticks the player is holding aren't kept, nor sound
/// waiting to be played: a loaded state starts with none.</para>
/// </remarks>
public static class MachineState
{
    /// <summary>The first bytes of every state file.</summary>
    public static ReadOnlySpan<byte> Magic => "CPCRakuState"u8;

    /// <summary>The format's version: change it whenever what's saved changes.</summary>
    public const int Version = 1;

    // Section names, in the order they're loaded: memory before the tape
    // traps (which look in it), disks before the drives and the file layer.
    private const string InfoSection = "info", MachineSection = "cpc", CpuSection = "z80", MemorySection = "memory",
        GateArraySection = "gate array", CrtcSection = "crtc", ScreenSection = "screen", PpiSection = "ppi",
        AySection = "ay", KeyboardSection = "keyboard", TypingSection = "typing", ModelCheckSection = "model check",
        DisksSection = "disks", FdcSection = "fdc", TapeSection = "tape", CassetteSection = "cassette traps",
        FilesSection = "files";

    /// <summary>The machine's state, as the bytes of a state file. Call between frames.</summary>
    /// <param name="savedAt">The time to record it as saved (UTC): now, if not given.</param>
    public static byte[] Save(CpcMachine machine, DateTime? savedAt = null)
    {
        var sections = new List<(string Name, byte[] Data)>();
        void Section(string name, Action<StateWriter> write)
        {
            using var stream = new MemoryStream();
            using (var w = new StateWriter(stream)) write(w);
            sections.Add((name, stream.ToArray()));
        }

        var disks = DiskList(machine);
        Section(InfoSection, w =>
        {
            w.Write((int)machine.Model);
            w.Write(machine.Frame);
            w.Write(machine.Disks.Count);
            foreach (var disk in machine.Disks) w.Write(disk.Name);
            w.Write(machine.Tapes.Count);
            foreach (var tape in machine.Tapes) w.Write(tape.Name);
            w.Write((savedAt ?? DateTime.UtcNow).Ticks);
        });
        Section(MachineSection, machine.SaveState);
        Section(CpuSection, w => SaveCpu(w, machine.Cpu));
        Section(MemorySection, machine.Memory.SaveState);
        Section(GateArraySection, machine.GateArray.SaveState);
        Section(CrtcSection, machine.Crtc.SaveState);
        Section(ScreenSection, machine.Screen.SaveState);
        Section(PpiSection, machine.Ppi.SaveState);
        Section(AySection, machine.Ay.SaveState);
        Section(KeyboardSection, machine.Keyboard.SaveState);
        Section(TypingSection, machine.Typing.SaveState);
        Section(ModelCheckSection, machine.ModelCheck.SaveState);
        Section(DisksSection, w =>
        {
            // The machine's own disks, then any put in a drive from elsewhere.
            w.Write(disks.Count);
            foreach (var disk in disks)
            {
                w.Write(disk.Name);
                w.WriteBlock(disk.StateBytes());
            }
        });
        if (machine.Fdc is { } fdc) Section(FdcSection, w => fdc.SaveState(w, disk => disk is null ? -1 : disks.IndexOf(disk)));
        Section(TapeSection, w =>
        {
            // -1: no tape; -2: one put in from elsewhere (left as it is).
            var tape = machine.Tape.Tape;
            w.Write(tape is null ? -1 : machine.Tapes.Contains(tape) ? machine.CurrentTape : -2);
            machine.Tape.SaveState(w);
        });
        Section(CassetteSection, machine.Cassette.SaveState);
        if (machine.Files is { } files) Section(FilesSection, files.SaveState);

        using var output = new MemoryStream();
        output.Write(Magic);
        output.Write(BitConverter.GetBytes(Version));
        using (var zip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var w = new StateWriter(zip))
        {
            foreach (var (name, data) in sections)
            {
                w.Write(name);
                w.WriteBlock(data);
            }
        }
        return output.ToArray();
    }

    /// <summary>What the state says about itself.</summary>
    /// <exception cref="InvalidDataException">It isn't a save state, it's from another version of the format, or it's damaged.</exception>
    public static StateInfo ReadInfo(byte[] state) => ParseInfo(ReadSections(state)[InfoSection]);

    /// <summary>
    /// Puts the machine back as the state has it. The machine must be the
    /// same model, with the same disks and tapes, as the one saved.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// It isn't a save state, it's from another version, it's damaged, or it
    /// was saved on another model or with other media (nothing is changed then).
    /// </exception>
    public static void Load(CpcMachine machine, byte[] state)
    {
        var sections = ReadSections(state);
        CheckFits(machine, ParseInfo(sections[InfoSection]));
        if (sections.ContainsKey(FilesSection) != machine.Files is not null)
            throw new InvalidDataException(machine.Files is null
                ? "The save state was made with CPCRaku's file layer on, and it's off now (--traps=off)."
                : "The save state was made with CPCRaku's file layer off (--traps=off), and it's on now.");
        if (sections.ContainsKey(FdcSection) != machine.Fdc is not null) throw StateReader.Damaged();

        void Section(string name, Action<StateReader> read)
        {
            if (!sections.TryGetValue(name, out var data)) throw StateReader.Damaged();
            using var stream = new MemoryStream(data);
            using var r = new StateReader(stream);
            try
            {
                read(r);
            }
            catch (EndOfStreamException)
            {
                throw StateReader.Damaged();
            }
        }

        Section(MachineSection, machine.LoadState);
        Section(CpuSection, r => LoadCpu(r, machine.Cpu));
        Section(MemorySection, machine.Memory.LoadState);
        Section(GateArraySection, machine.GateArray.LoadState);
        Section(CrtcSection, machine.Crtc.LoadState);
        Section(ScreenSection, machine.Screen.LoadState);
        Section(PpiSection, machine.Ppi.LoadState);
        Section(AySection, machine.Ay.LoadState);
        Section(KeyboardSection, machine.Keyboard.LoadState);
        Section(TypingSection, machine.Typing.LoadState);
        Section(ModelCheckSection, machine.ModelCheck.LoadState);
        var disks = new List<DskImage>(machine.Disks);
        Section(DisksSection, r =>
        {
            int count = r.ReadInt(machine.Disks.Count, 64);
            for (int i = 0; i < count; i++)
            {
                string name = r.ReadString();
                var bytes = r.ReadBlock();
                if (i < machine.Disks.Count) machine.Disks[i].RestoreState(bytes);
                else disks.Add(DskImage.FromState(name, bytes));
            }
        });
        if (machine.Fdc is { } fdc) Section(FdcSection, r => fdc.LoadState(r, n => n < 0 ? null : n < disks.Count ? disks[n] : throw StateReader.Damaged()));
        Section(TapeSection, r =>
        {
            int tape = r.ReadInt(-2, machine.Tapes.Count - 1);
            machine.Tape.LoadState(r, tape switch
            {
                -1 => null,
                -2 => machine.Tape.Tape,
                _ => machine.Tapes[tape],
            });
        });
        Section(CassetteSection, machine.Cassette.LoadState);
        if (machine.Files is { } files) Section(FilesSection, files.LoadState);
    }

    /// <summary>Checks that a state can be loaded into the machine: the same model (unless <paramref name="anyModel"/>), with the same disks and tapes.</summary>
    /// <exception cref="InvalidDataException">It can't, and why.</exception>
    public static void CheckFits(CpcMachine machine, StateInfo info, bool anyModel = false)
    {
        if (!anyModel && info.Model != machine.Model)
            throw new InvalidDataException($"The save state is for the CPC {info.Model.DisplayName()}, not the {machine.Model.DisplayName()}.");
        if (!info.Disks.SequenceEqual(machine.Disks.Select(d => d.Name)) || !info.Tapes.SequenceEqual(machine.Tapes.Select(t => t.Name)))
            throw new InvalidDataException("The save state is for other disks or tapes.");
    }

    /// <summary>The machine's disks, then any disk in a drive that isn't one of them.</summary>
    private static List<DskImage> DiskList(CpcMachine machine)
    {
        var disks = new List<DskImage>(machine.Disks);
        if (machine.Fdc is { } fdc)
            foreach (var drive in fdc.Drives)
                if (drive.Disk is { } disk && !disks.Contains(disk)) disks.Add(disk);
        return disks;
    }

    private static Dictionary<string, byte[]> ReadSections(byte[] state)
    {
        int headerLength = Magic.Length + sizeof(int);
        if (state.Length < headerLength || !state.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("This isn't a CPCRaku save state.");
        int version = BitConverter.ToInt32(state, Magic.Length);
        if (version != Version)
            throw new InvalidDataException(
                $"The save state was made by {(version < Version ? "an older" : "a newer")} version of CPCRaku, so it can't be loaded.");

        var sections = new Dictionary<string, byte[]>();
        try
        {
            using var input = new MemoryStream(state, headerLength, state.Length - headerLength);
            using var zip = new GZipStream(input, CompressionMode.Decompress);
            using var all = new MemoryStream();
            zip.CopyTo(all);
            all.Position = 0;
            using var r = new StateReader(all);
            while (all.Position < all.Length) sections[r.ReadString()] = r.ReadBlock();
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException)
        {
            throw StateReader.Damaged();
        }
        if (!sections.ContainsKey(InfoSection)) throw StateReader.Damaged();
        return sections;
    }

    private static StateInfo ParseInfo(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var r = new StateReader(stream);
        try
        {
            var model = (CpcModel)r.ReadInt32();
            if (!Enum.IsDefined(model)) throw StateReader.Damaged();
            long frame = r.ReadInt64();
            var disks = Enumerable.Range(0, r.ReadInt(0, 64)).Select(_ => r.ReadString()).ToList();
            var tapes = Enumerable.Range(0, r.ReadInt(0, 64)).Select(_ => r.ReadString()).ToList();
            var savedAt = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
            return new StateInfo(model, frame, disks, tapes, savedAt);
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentOutOfRangeException)
        {
            throw StateReader.Damaged();
        }
    }

    private static void SaveCpu(StateWriter w, Z80Cpu cpu)
    {
        w.Write(cpu.AF);
        w.Write(cpu.BC);
        w.Write(cpu.DE);
        w.Write(cpu.HL);
        w.Write(cpu.AF_);
        w.Write(cpu.BC_);
        w.Write(cpu.DE_);
        w.Write(cpu.HL_);
        w.Write(cpu.IX);
        w.Write(cpu.IY);
        w.Write(cpu.SP);
        w.Write(cpu.PC);
        w.Write(cpu.I);
        w.Write(cpu.R);
        w.Write(cpu.IFF1);
        w.Write(cpu.IFF2);
        w.Write(cpu.IM);
        w.Write(cpu.Halted);
        w.Write(cpu.WZ);
        w.Write(cpu.TotalCycles);
    }

    private static void LoadCpu(StateReader r, Z80Cpu cpu)
    {
        cpu.AF = r.ReadUInt16();
        cpu.BC = r.ReadUInt16();
        cpu.DE = r.ReadUInt16();
        cpu.HL = r.ReadUInt16();
        cpu.AF_ = r.ReadUInt16();
        cpu.BC_ = r.ReadUInt16();
        cpu.DE_ = r.ReadUInt16();
        cpu.HL_ = r.ReadUInt16();
        cpu.IX = r.ReadUInt16();
        cpu.IY = r.ReadUInt16();
        cpu.SP = r.ReadUInt16();
        cpu.PC = r.ReadUInt16();
        cpu.I = r.ReadByte();
        cpu.R = r.ReadByte();
        cpu.IFF1 = r.ReadBoolean();
        cpu.IFF2 = r.ReadBoolean();
        cpu.IM = r.ReadByte();
        cpu.Halted = r.ReadBoolean();
        cpu.WZ = r.ReadUInt16();
        cpu.TotalCycles = r.ReadInt64();
        cpu.ClearInterrupt();   // requests are made and taken at once, between steps
    }
}
