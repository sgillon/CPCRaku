using System.IO.Compression;
using System.Text;
using CPCRaku.Core;
using CPCRaku.Core.Files;
using CPCRaku.Core.Launch;
using CPCRaku.Core.Media;
using CPCRaku.Core.State;

namespace CPCRaku.Tests;

/// <summary>
/// Save states: saved in the middle of something, and loaded into a fresh
/// machine, the machine must carry on exactly as the one that never stopped,
/// picture for picture and sample for sample. A part of the machine left out
/// of the state shows up as a difference.
/// </summary>
public class SaveStateTests
{
    private const int Frames = 100;
    private static readonly DateTime When = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Saves the machine, runs it on, then loads the state into a fresh one
    /// and runs that as far: every frame's picture and sound must match, and
    /// the two must end in the same state.
    /// </summary>
    private static CpcMachine AssertCarriesOn(CpcMachine machine, Func<CpcMachine> fresh, int frames = Frames)
    {
        Drain(machine);
        var state = MachineState.Save(machine, When);
        var original = Record(machine, frames);

        var copy = fresh();
        MachineState.Load(copy, state);
        var loaded = Record(copy, frames);

        for (int frame = 0; frame < frames; frame++)
        {
            Assert.True(original.Pictures[frame] == loaded.Pictures[frame], $"The picture differs {frame + 1} frames on.");
            Assert.True(original.Sound[frame] == loaded.Sound[frame], $"The sound differs {frame + 1} frames on.");
        }
        AssertSameState(MachineState.Save(machine, When), MachineState.Save(copy, When));
        return copy;
    }

    private static void Drain(CpcMachine machine) => machine.Ay.ReadSamples(new float[machine.Ay.BufferedSamples + 2]);

    private static (ulong[] Pictures, ulong[] Sound) Record(CpcMachine machine, int frames)
    {
        var pictures = new ulong[frames];
        var sound = new ulong[frames];
        var samples = new float[48_000];
        for (int frame = 0; frame < frames; frame++)
        {
            machine.RunFrame();
            pictures[frame] = Hash(machine.Picture.Pixels.AsSpan());
            int count = machine.Ay.ReadSamples(samples);
            sound[frame] = Hash(samples.AsSpan(0, count)) ^ (ulong)count;
        }
        return (pictures, sound);
    }

    private static ulong Hash<T>(ReadOnlySpan<T> values) where T : unmanaged
    {
        ulong hash = 14695981039346656037;
        foreach (byte b in System.Runtime.InteropServices.MemoryMarshal.AsBytes(values)) hash = (hash ^ b) * 1099511628211;
        return hash;
    }

    /// <summary>The two states must match, section by section (the failure names those that don't).</summary>
    private static void AssertSameState(byte[] expected, byte[] actual)
    {
        var a = Sections(expected);
        var b = Sections(actual);
        Assert.Equal(a.Keys.Order(), b.Keys.Order());
        var differing = a.Keys.Where(k => !a[k].AsSpan().SequenceEqual(b[k])).ToList();
        Assert.True(differing.Count == 0, $"These parts of the state differ: {string.Join(", ", differing)}.");
    }

    /// <summary>A state's sections by name (the format is in <see cref="MachineState"/>).</summary>
    private static Dictionary<string, byte[]> Sections(byte[] state)
    {
        int header = MachineState.Magic.Length + 4;
        using var zip = new GZipStream(new MemoryStream(state, header, state.Length - header), CompressionMode.Decompress);
        using var all = new MemoryStream();
        zip.CopyTo(all);
        all.Position = 0;
        using var r = new BinaryReader(all, Encoding.UTF8);
        var sections = new Dictionary<string, byte[]>();
        while (all.Position < all.Length) sections[r.ReadString()] = r.ReadBytes(r.ReadInt32());
        return sections;
    }

    private static CpcMachine Boot(CpcMachine machine, string text, int settleFrames)
    {
        machine.RunTo(TestMachines.BootFrames);
        Assert.Equal("", machine.Typing.Enqueue(text));
        while (machine.Typing.IsTyping) machine.RunFrame();
        return machine.RunTo(machine.Frame + settleFrames);
    }

    /// <summary>Sound on all three channels (tone, noise, envelopes), changing inks and a scrolling screen.</summary>
    private const string Busy =
        "10 MODE 1:ENV 1,15,-1,4:ENT 1,20,5,2\n" +
        "20 FOR I=1 TO 3000\n" +
        "30 SOUND 1,100+(I MOD 200),20,15,1,1:SOUND 2,300,10,12,0,0,I MOD 16:SOUND 4,50+I MOD 30,5,8\n" +
        "40 INK 1,I MOD 27:BORDER (I*3) MOD 27\n" +
        "50 PRINT I;\n" +
        "60 NEXT\n" +
        "RUN\n";

    [Theory]
    [InlineData(CpcModel.Cpc6128)]
    [InlineData(CpcModel.Cpc464)]
    public void A_BASIC_program_with_sound_carries_on(CpcModel model)
    {
        var machine = Boot(TestMachines.Create(model), Busy, settleFrames: 100);
        AssertCarriesOn(machine, () => TestMachines.Create(model));
    }

    [Fact]
    public void Typing_carries_on_from_the_same_key()
    {
        var machine = TestMachines.Create().RunTo(TestMachines.BootFrames);
        machine.Typing.Enqueue("PRINT \"SAVED IN THE MIDDLE OF TYPING THIS\"\n");
        machine.RunTo(machine.Frame + 21);
        Assert.True(machine.Typing.IsTyping);
        AssertCarriesOn(machine, () => TestMachines.Create(), frames: 250);
    }

    private static readonly byte[] Big = DiskBuilder.WithHeader("BIG.BIN", 2, 0x4000, DiskBuilder.Filled(16000, 0x5A));

    [Fact]
    public void A_disk_read_carries_on_in_the_middle_of_a_sector()
    {
        var image = DiskBuilder.AmsdosBytes(system: false, ("BIG.BIN", Big));
        var machine = TestMachines.Create();
        machine.InsertDisk(0, DskImage.Parse(image, "big.dsk"));   // not one of the machine's disks: kept whole in the state
        Boot(machine, "MEMORY &3FFF:LOAD\"BIG.BIN\"\n", settleFrames: 0);
        // The controller's main status: bit 5 is set while a sector's bytes are moving.
        for (int i = 0; i < 300 && (machine.Fdc!.ReadStatus() & 0x20) == 0; i++) machine.RunFrame();
        Assert.NotEqual(0, machine.Fdc!.ReadStatus() & 0x20);

        var copy = AssertCarriesOn(machine, () =>
        {
            var fresh = TestMachines.Create();
            fresh.InsertDisk(0, DskImage.Parse(image, "big.dsk"));
            return fresh;
        }, frames: 300);
        Assert.Equal(0x5A, copy.Memory.ReadRam(0x4000 + 15999));
    }

    [Fact]
    public void A_disk_written_to_is_put_back_as_it_was()
    {
        var image = DiskBuilder.AmsdosBytes(system: false);
        var machine = TestMachines.Create();
        machine.UseDisks([DskImage.Parse(image, "save.dsk")]);
        Boot(machine, "SAVE\"OUT.BIN\",B,&4000,&3000\n", settleFrames: 100);   // in the middle of writing
        Assert.NotEqual(0, machine.Disks[0].Writes);

        var copy = AssertCarriesOn(machine, () =>
        {
            var fresh = TestMachines.Create();
            fresh.UseDisks([DskImage.Parse(image, "save.dsk")]);   // the disk as it was before the save
            return fresh;
        }, frames: 300);
        Assert.Equal(machine.Disks[0].ToBytes(), copy.Disks[0].ToBytes());
        Assert.Same(copy.Disks[0], copy.Fdc!.Drives[0].Disk);
    }

    [Fact]
    public void A_file_being_read_through_the_file_layer_carries_on()
    {
        var text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(1, 60).Select(i => $"LINE {i} OF THE FILE\r\n")));
        var image = DiskBuilder.AmsdosBytes(system: false, ("TEXT.TXT", text));
        CpcMachine Build()
        {
            var built = TestMachines.Create();
            built.UseFiles(new FileStore([DskImage.Parse(image, "text.dsk")]));
            return built;
        }

        var machine = Boot(Build(),
            "10 OPENIN \"TEXT.TXT\"\n" +
            "20 WHILE NOT EOF:LINE INPUT #9,A$:PRINT A$:FOR D=1 TO 40:NEXT:WEND\n" +
            "30 CLOSEIN\n" +
            "RUN\n", settleFrames: 60);
        Assert.True(machine.Files!.CallsAnswered > 0);
        AssertCarriesOn(machine, Build, frames: 300);
    }

    [Fact]
    public void A_tape_carries_on_from_the_same_pulse()
    {
        byte[] cdt = TapeTests.Cdt([[0x20, 0xA0, 0x0F], .. TapeTests.BinaryFile("TEST", 0x4000, 0x4000, DiskBuilder.Filled(2048, 0x33))]);
        CpcMachine Build()
        {
            var built = TestMachines.Create();
            built.InstantTape = false;
            built.UseTapes([CdtImage.Parse(cdt, "t.cdt")]);
            return built;
        }

        var machine = Boot(Build(), AutoStart.ChooseForTape(CpcModel.Cpc6128).Command!, settleFrames: 400);
        Assert.True(machine.Tape.Moving);
        int position = machine.Tape.Position;
        Assert.InRange(position, 1, machine.Tape.Tape!.Pulses.Length - 1);
        AssertCarriesOn(machine, Build, frames: 200);
    }

    // ---- What's refused -----------------------------------------------------

    [Fact]
    public void A_state_says_what_it_was_saved_on()
    {
        var machine = TestMachines.Create(CpcModel.Cpc464Ddi1);
        machine.UseDisks([DiskBuilder.AmsdosData()]);
        machine.UseTapes([CdtImage.Parse(TapeTests.Cdt([0x20, 0xE8, 0x03]), "side a.cdt")]);
        machine.RunTo(10);
        var info = MachineState.ReadInfo(MachineState.Save(machine, When));
        Assert.Equal((CpcModel.Cpc464Ddi1, 10L, When), (info.Model, info.Frame, info.SavedAt));
        Assert.Equal([machine.Disks[0].Name], info.Disks);
        Assert.Equal(["side a.cdt"], info.Tapes);
    }

    [Fact]
    public void A_state_from_another_model_is_refused()
    {
        var state = MachineState.Save(TestMachines.Create(CpcModel.Cpc464).RunTo(5));
        var machine = TestMachines.Create(CpcModel.Cpc6128).RunTo(5);
        var ram = machine.Memory.Bank(1).ToArray();
        var ex = Assert.Throws<InvalidDataException>(() => MachineState.Load(machine, state));
        Assert.Contains("464", ex.Message);
        Assert.Equal(ram, machine.Memory.Bank(1).ToArray());   // nothing changed
    }

    [Fact]
    public void A_state_for_other_disks_is_refused()
    {
        var saved = TestMachines.Create();
        saved.UseDisks([DskImage.Parse(DiskBuilder.AmsdosBytes(false), "one.dsk")]);
        var machine = TestMachines.Create();
        machine.UseDisks([DskImage.Parse(DiskBuilder.AmsdosBytes(false), "two.dsk")]);
        Assert.Throws<InvalidDataException>(() => MachineState.Load(machine, MachineState.Save(saved)));
    }

    [Fact]
    public void A_state_from_another_version_of_the_format_is_refused()
    {
        var state = MachineState.Save(TestMachines.Create());
        BitConverter.GetBytes(MachineState.Version + 1).CopyTo(state, MachineState.Magic.Length);
        var ex = Assert.Throws<InvalidDataException>(() => MachineState.Load(TestMachines.Create(), state));
        Assert.Contains("newer version", ex.Message);
    }

    [Fact]
    public void Anything_else_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => MachineState.ReadInfo([1, 2, 3]));
        var state = MachineState.Save(TestMachines.Create());
        Assert.Throws<InvalidDataException>(() => MachineState.ReadInfo(state[..^20]));   // cut short
    }

    // ---- Real software (local only) -------------------------------------------

    /// <summary>Ghostbusters playing its music, saved and loaded: the music carries on, note for note.</summary>
    [Fact]
    public void Ghostbusters_carries_on_playing()
    {
        string path = Path.Combine(RepoPaths.ExampleSoftware, "disk", "Ghostbusters (1985)(Activision).dsk");
        if (!File.Exists(path)) return;
        var loaded = MediaLoader.LoadDisk(path);
        CpcMachine Build()
        {
            var built = TestMachines.Create();
            built.UseDisks([MediaLoader.LoadDisk(path).Disk]);
            return built;
        }

        var machine = Build();
        var autoStart = new AutoStarter(AutoStart.Choose(loaded.Disk, loaded.Name).Command!);
        while (machine.Frame < 900)
        {
            autoStart.BeforeFrame(machine);
            machine.RunFrame();
        }
        AssertCarriesOn(machine, Build, frames: 250);
    }
}
