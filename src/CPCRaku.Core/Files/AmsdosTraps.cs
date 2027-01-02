using Z80Core;

namespace CPCRaku.Core.Files;

/// <summary>What happened to a file the software asked for.</summary>
public enum FileEventKind
{
    /// <summary>Opened to read, from the store.</summary>
    Opened,
    /// <summary>Asked for, but on none of the disks (or saves): AMSDOS will say it's not found.</summary>
    Missing,
    /// <summary>Written to the saves folder.</summary>
    Saved,
    /// <summary>Written, but the saves folder couldn't take it.</summary>
    SaveFailed,
}

/// <param name="Name">The file's name, as NAME.EXT.</param>
/// <param name="Detail">Why a save failed.</param>
public readonly record struct FileEvent(FileEventKind Kind, string Name, string? Detail = null);

/// <summary>
/// Answers the firmware's file calls (the cassette jumpblock, which AMSDOS
/// takes over) from the <see cref="FileStore"/>, so files load instantly
/// from whichever disk has them.
/// </summary>
/// <remarks>
/// <para>A call is trapped when the CPU reaches a jumpblock entry that still
/// holds AMSDOS's far call (<c>RST 3</c> to an address in ROM 7). The trap does
/// the work, sets the registers AMSDOS would return, and returns to the caller.
/// No ROM byte changes.</para>
/// <para>A trap only answers when it can: a file the store doesn't have, drive
/// B, wildcards, and <c>CAT</c> go to AMSDOS as normal, and so does every call
/// on a file AMSDOS opened itself. See docs/developer/file-layer.md.</para>
/// </remarks>
public sealed class AmsdosTraps
{
    public const ushort InOpen = 0xBC77, InClose = 0xBC7A, InAbandon = 0xBC7D, InChar = 0xBC80, InDirect = 0xBC83,
        Return = 0xBC86, TestEof = 0xBC89, OutOpen = 0xBC8C, OutClose = 0xBC8F, OutAbandon = 0xBC92,
        OutChar = 0xBC95, OutDirect = 0xBC98;

    // AMSDOS's error numbers.
    public const byte ErrorNotOpenAsExpected = 0x0E, ErrorHardEndOfFile = 0x0F, ErrorSoftEndOfFile = 0x1A;

    /// <summary>TXT OUTPUT: what BASIC's PRINT, and most firmware text, goes through.</summary>
    public const ushort TxtOutput = 0xBB5A;

    /// <summary>The most printed text kept between files opened: enough for a few prompts and menus.</summary>
    private const int PrintedKept = 1024;

    private const byte FarCall = 0xDF;                  // RST 3
    private const int AmsdosRom = 7;
    private const ushort WorkspacePointer = 0xBE7D;     // AMSDOS's workspace (normally &A700): drive, then user
    private const int InHeaderOffset = 0x55;            // where AMSDOS keeps the header of the file being read
    private const int OutHeaderOffset = 0x9F;           // and of the file being written
    private const byte Success = Z80Cpu.FLAG_C;         // Carry true, Zero false
    private const byte Failure = 0;                     // Carry false, Zero false

    private readonly CpcMachine _machine;
    private InStream? _in;
    private long _pressesAtLastCall;   // the player's presses as of the last file opened
    private readonly System.Text.StringBuilder _printed = new();   // text printed since the last file opened
    private OutStream? _out;

    private enum InState { Opened, Char, Direct }

    private sealed class InStream(StoredFile file, byte[] header)
    {
        public StoredFile File { get; } = file;
        public byte[] Header { get; } = header;
        public byte[] Data { get; } = Unscrambled(file, header);
        public bool Ascii { get; } = !file.HasHeader;
        public int Position { get; set; }
        public InState State { get; set; }

        /// <summary>At the end: past the last byte, or (in an ASCII file) at a Ctrl+Z.</summary>
        public bool AtEnd => Position >= Data.Length || (Ascii && Data[Position] == 0x1A);

        private static byte[] Unscrambled(StoredFile file, byte[] header)
        {
            var data = file.Data.ToArray();
            if (file.HasHeader && AmsdosProtection.IsProtected(header[AmsdosHeader.Type])) AmsdosProtection.Apply(data);
            return data;
        }
    }

    private sealed class OutStream(int user, AmsdosName name, ushort headerAddress)
    {
        public int User { get; } = user;
        public AmsdosName Name { get; } = name;
        public ushort HeaderAddress { get; } = headerAddress;
        public List<byte> Chars { get; } = [];
        public byte[]? Direct { get; set; }
    }

    public AmsdosTraps(CpcMachine machine, FileStore store)
    {
        _machine = machine;
        Store = store;
    }

    public FileStore Store { get; }

    /// <summary>Calls answered so far: a way to see that files are in use, as disk commands are.</summary>
    public long CallsAnswered { get; private set; }

    /// <summary>If set, receives a line for each file opened or written through the traps.</summary>
    public Action<string>? Trace { get; set; }

    /// <summary>Reports problems, such as a save that couldn't be written.</summary>
    public Action<string>? Warn { get; set; }

    /// <summary>Raised for each file opened, missing or saved through the traps.</summary>
    public event Action<FileEvent>? FileEvent;

    /// <summary>Forgets any open files, as a reset does.</summary>
    public void Reset()
    {
        _in = null;
        _out = null;
        _printed.Clear();
    }

    /// <summary>
    /// Called before each instruction. Returns true if the CPU was at a
    /// trapped entry and the call has been answered (and returned from).
    /// </summary>
    public bool TryHandle()
    {
        var cpu = _machine.Cpu;
        ushort pc = cpu.PC;
        if (pc == TxtOutput)
        {
            NotePrinted((char)cpu.A);
            return false;
        }
        if (pc < InOpen || pc > OutDirect || (pc - InOpen) % 3 != 0 || !IsAmsdosEntry(pc)) return false;

        bool answered = pc switch
        {
            InOpen => OpenIn(cpu),
            InClose => CloseIn(cpu),
            InAbandon => AbandonIn(),
            InChar => ReadChar(cpu),
            InDirect => ReadDirect(cpu),
            Return => ReturnChar(),
            TestEof => TestEndOfFile(cpu),
            OutOpen => OpenOut(cpu),
            OutClose => CloseOut(cpu),
            OutAbandon => AbandonOut(),
            OutChar => WriteChar(cpu),
            OutDirect => WriteDirect(cpu),
            _ => false,
        };

        // A file opened, here or by AMSDOS: start afresh on what the player
        // has pressed and the game has printed. Only opens count, because
        // BASIC's LOAD abandons any file first, just after the player answered.
        if (pc is InOpen or OutOpen)
        {
            _pressesAtLastCall = _machine.Keyboard.PlayerPresses;
            _printed.Clear();
        }
        if (!answered) return false;

        CallsAnswered++;
        var memory = _machine.Memory;
        cpu.PC = (ushort)(memory.Read(cpu.SP) | memory.Read((ushort)(cpu.SP + 1)) << 8);
        cpu.SP += 2;
        return true;
    }

    /// <summary>
    /// The files open for reading and writing, and what counts towards the
    /// next disk choice, for a save state. A file being read is kept whole,
    /// as it was opened.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_in is not null);
        if (_in is { } stream)
        {
            WriteFile(w, stream.File);
            w.WriteBlock(stream.Header);
            w.Write(stream.Position);
            w.Write((int)stream.State);
        }
        w.Write(_out is not null);
        if (_out is { } output)
        {
            w.Write(output.User);
            w.Write(output.Name.User ?? -1);
            w.Write(output.Name.Drive is { } drive ? (int)drive : -1);
            w.Write(output.Name.Name);
            w.WriteOptional(output.Name.Extension);
            w.Write(output.HeaderAddress);
            w.WriteBlock(output.Chars.ToArray());
            w.Write(output.Direct is not null);
            if (output.Direct is not null) w.WriteBlock(output.Direct);
        }
        w.Write(_pressesAtLastCall);
        w.Write(_printed.ToString());
        w.Write(CallsAnswered);
        Store.SaveState(w);
    }

    internal void LoadState(State.StateReader r)
    {
        _in = null;
        if (r.ReadBoolean())
        {
            var file = ReadFile(r);
            _in = new InStream(file, r.ReadBlock());
            _in.Position = r.ReadInt(0, int.MaxValue);
            _in.State = (InState)r.ReadInt((int)InState.Opened, (int)InState.Direct);
        }
        _out = null;
        if (r.ReadBoolean())
        {
            int user = r.ReadInt32();
            int nameUser = r.ReadInt32(), drive = r.ReadInt32();
            var name = new AmsdosName(nameUser < 0 ? null : nameUser, drive < 0 ? null : (char)drive, r.ReadString(), r.ReadOptional());
            _out = new OutStream(user, name, r.ReadUInt16());
            _out.Chars.AddRange(r.ReadBlock());
            if (r.ReadBoolean()) _out.Direct = r.ReadBlock();
        }
        _pressesAtLastCall = r.ReadInt64();
        _printed.Clear().Append(r.ReadString());
        CallsAnswered = r.ReadInt64();
        Store.LoadState(r);
    }

    private static void WriteFile(State.StateWriter w, StoredFile file)
    {
        w.Write(file.User);
        w.Write(file.Name);
        w.Write(file.Extension);
        w.WriteBlock(file.Contents);
        w.Write(file.Disk);
    }

    private static StoredFile ReadFile(State.StateReader r) =>
        new(r.ReadInt32(), r.ReadString(), r.ReadString(), r.ReadBlock(), r.ReadInt32());

    /// <summary>
    /// Called as the disk controller starts a read or write of drive A that
    /// the software asked for itself (or AMSDOS did, for a call left to it).
    /// The store's choosers may change the disk first. The player's presses
    /// and the text printed count from here afresh, as after a file opened.
    /// </summary>
    public void BeforeSectorAccess(Storage.SectorAccess access)
    {
        if (access.Drive != 0) return;
        Store.ChooseForSector(access.Cylinder, access.Head, access.SectorId, access.Write, Context);
        _pressesAtLastCall = _machine.Keyboard.PlayerPresses;
        _printed.Clear();
    }

    /// <summary>Keeps a character the game printed, for reading disk prompts.</summary>
    private void NotePrinted(char c)
    {
        if (_printed.Length >= PrintedKept) _printed.Remove(0, PrintedKept / 2);
        _printed.Append(c);
    }

    /// <summary>What the player and the game have done since the last file opened, for the store's disk choosers.</summary>
    private OpenContext Context => new(_machine.Keyboard.PlayerPresses != _pressesAtLastCall, _printed.ToString());

    /// <summary>What the game has printed through TXT OUTPUT since the last file opened.</summary>
    public string Printed => _printed.ToString();

    /// <summary>True if the entry still holds AMSDOS's far call: <c>RST 3</c> and a far address in ROM 7.</summary>
    private bool IsAmsdosEntry(ushort pc)
    {
        var memory = _machine.Memory;
        if (memory.Read(pc) != FarCall) return false;
        ushort far = (ushort)(memory.Read((ushort)(pc + 1)) | memory.Read((ushort)(pc + 2)) << 8);
        return memory.Read((ushort)(far + 2)) == AmsdosRom;
    }

    /// <summary>AMSDOS's workspace, if the pointer to it looks right.</summary>
    private ushort? Workspace()
    {
        var memory = _machine.Memory;
        ushort workspace = (ushort)(memory.Read(WorkspacePointer) | memory.Read(WorkspacePointer + 1) << 8);
        return workspace is < 0x8000 or > 0xBF00 ? null : workspace;
    }

    /// <summary>AMSDOS's current drive (0 is A) and user number, from its workspace.</summary>
    private (int Drive, int User) Defaults()
    {
        if (Workspace() is not { } workspace) return (0, 0);
        var memory = _machine.Memory;
        return (memory.Read(workspace) & 1, memory.Read((ushort)(workspace + 1)) & 15);
    }

    /// <summary>
    /// Puts a header where AMSDOS keeps it, in its workspace, and returns the
    /// address. Not in the caller's 2K buffer: AMSDOS only fills that when
    /// characters are read, and games that load whole files pass any address
    /// for it (Pirates passes the screen, or its BASIC variables).
    /// </summary>
    private ushort PutHeader(byte[] header, int offset, ushort buffer)
    {
        ushort address = Workspace() is { } workspace ? (ushort)(workspace + offset) : buffer;
        for (int i = 0; i < AmsdosHeader.MemorySize; i++) _machine.Memory.Write((ushort)(address + i), header[i]);
        return address;
    }

    /// <summary>The name at HL, B characters long, if it's one the store should answer.</summary>
    private (AmsdosName Name, int User)? RequestedName(Z80Cpu cpu)
    {
        if (cpu.B == 0) return null;   // "the next file": tape only
        var raw = new byte[cpu.B];
        for (int i = 0; i < raw.Length; i++) raw[i] = _machine.Memory.Read((ushort)(cpu.HL + i));
        if (AmsdosName.Parse(raw) is not { } name) return null;
        var (drive, user) = Defaults();
        if ((name.Drive is { } d ? d - 'A' : drive) != 0) return null;   // drive B: left to AMSDOS
        return (name, name.User ?? user);
    }

    // ---- Reading ----

    private bool OpenIn(Z80Cpu cpu)
    {
        if (_in is not null) return Fail(cpu, ErrorNotOpenAsExpected);
        if (RequestedName(cpu) is not var (name, user)) return false;
        if (Store.Open(name, user, Context) is not { } file)
        {
            // AMSDOS looks on the disk in drive A, and reports "not found".
            if (Store.SaveDiskIn) Trace?.Invoke($"{name} isn't on the save disk");
            else FileEvent?.Invoke(new(FileEventKind.Missing, name.ToString()));
            return false;
        }

        ushort buffer = cpu.DE;
        byte[] header = file.HasHeader
            ? file.Contents[..AmsdosHeader.Size]
            : AmsdosHeader.Fake(file.User, file.Name, file.Extension, buffer);
        _in = new InStream(file, header);

        cpu.HL = PutHeader(header, InHeaderOffset, buffer);
        cpu.DE = (ushort)AmsdosHeader.Word(header, AmsdosHeader.LoadAddress);
        cpu.BC = (ushort)AmsdosHeader.Word(header, AmsdosHeader.LogicalLength);
        cpu.A = header[AmsdosHeader.Type];
        cpu.F = Success;
        Trace?.Invoke(file.Disk < 0 ? $"Open {file.FullName} (saved)" : $"Open {file.FullName} (disk {file.Disk + 1})");
        FileEvent?.Invoke(new(FileEventKind.Opened, file.FullName));
        return true;
    }

    private bool CloseIn(Z80Cpu cpu)
    {
        if (_in is null) return false;
        _in = null;
        cpu.F = Success;
        return true;
    }

    private bool AbandonIn()
    {
        if (_in is null) return false;
        _in = null;
        return true;
    }

    private bool ReadChar(Z80Cpu cpu)
    {
        if (_in is not { } stream) return false;
        if (stream.State == InState.Direct) return Fail(cpu, ErrorNotOpenAsExpected);
        stream.State = InState.Char;
        if (stream.Position >= stream.Data.Length) return Fail(cpu, ErrorHardEndOfFile);
        byte value = stream.Data[stream.Position++];
        // As AMSDOS does, the &1A is read: software that carries on past a
        // soft end of file gets the bytes after it (Countdown to Doom reads
        // its headerless COUNTDWN.DYN this way, until the hard end).
        if (stream.Ascii && value == 0x1A) return Fail(cpu, ErrorSoftEndOfFile);
        cpu.A = value;
        cpu.F = Success;
        return true;
    }

    private bool ReadDirect(Z80Cpu cpu)
    {
        if (_in is not { } stream) return false;
        if (stream.State == InState.Char) return Fail(cpu, ErrorNotOpenAsExpected);
        stream.State = InState.Direct;
        ushort address = cpu.HL;
        foreach (byte b in stream.Data) _machine.Memory.Write(address++, b);
        stream.Position = stream.Data.Length;
        cpu.HL = (ushort)AmsdosHeader.Word(stream.Header, AmsdosHeader.EntryAddress);
        cpu.F = Success;
        return true;
    }

    private bool ReturnChar()
    {
        if (_in is not { } stream) return false;
        if (stream.Position > 0) stream.Position--;
        return true;
    }

    private bool TestEndOfFile(Z80Cpu cpu)
    {
        if (_in is not { } stream) return false;
        cpu.F = stream.AtEnd ? Failure : Success;
        return true;
    }

    // ---- Writing ----

    private bool OpenOut(Z80Cpu cpu)
    {
        if (_out is not null) return Fail(cpu, ErrorNotOpenAsExpected);
        if (RequestedName(cpu) is not var (name, user)) return false;
        Store.OpenForWriting(name, user, Context);
        if (Store.SaveDiskIn)
        {
            // Onto the save disk: AMSDOS writes it, so that it's a disk like
            // any other, which the game can also erase from or catalogue.
            Trace?.Invoke($"Save {name} to the save disk");
            return false;
        }

        // The header the caller may fill in (type, addresses) before writing.
        ushort buffer = cpu.DE;
        var header = AmsdosHeader.Fake(user, name.Name, name.Extension ?? "", buffer);
        ushort address = PutHeader(header, OutHeaderOffset, buffer);
        _out = new OutStream(user, name, address);

        cpu.HL = address;
        cpu.F = Success;
        return true;
    }

    private bool WriteChar(Z80Cpu cpu)
    {
        if (_out is not { } stream) return false;
        if (stream.Direct is not null) return Fail(cpu, ErrorNotOpenAsExpected);
        stream.Chars.Add(cpu.A);
        cpu.F = Success;
        return true;
    }

    private bool WriteDirect(Z80Cpu cpu)
    {
        if (_out is not { } stream) return false;
        if (stream.Chars.Count > 0 || stream.Direct is not null) return Fail(cpu, ErrorNotOpenAsExpected);
        var data = new byte[cpu.DE];
        for (int i = 0; i < data.Length; i++) data[i] = _machine.Memory.ReadRam((ushort)(cpu.HL + i));
        if (AmsdosProtection.IsProtected(cpu.A)) AmsdosProtection.Apply(data);
        stream.Direct = AmsdosHeader.Create(stream.User, stream.Name.Name, ExtensionFor(stream.Name, cpu.A), cpu.A,
            cpu.HL, data.Length, cpu.BC).Concat(data).ToArray();
        cpu.F = Success;
        return true;
    }

    private bool CloseOut(Z80Cpu cpu)
    {
        if (_out is not { } stream) return false;
        _out = null;
        cpu.F = Success;

        byte[] contents;
        byte type;
        if (stream.Direct is { } direct)
        {
            type = direct[AmsdosHeader.Type];
            contents = direct;
        }
        else if (stream.Chars.Count > 0)
        {
            var memory = _machine.Memory;
            type = memory.Read((ushort)(stream.HeaderAddress + AmsdosHeader.Type));
            var data = stream.Chars.ToArray();
            if (AmsdosHeader.IsAscii(type))
            {
                // No header; the last record is padded with Ctrl+Z, the soft end of file.
                contents = new byte[(data.Length + 127) / 128 * 128];
                Array.Fill(contents, (byte)0x1A);
                data.CopyTo(contents, 0);
            }
            else
            {
                if (AmsdosProtection.IsProtected(type)) AmsdosProtection.Apply(data);
                int Word(int offset) => memory.Read((ushort)(stream.HeaderAddress + offset)) |
                                        memory.Read((ushort)(stream.HeaderAddress + offset + 1)) << 8;
                contents = AmsdosHeader.Create(stream.User, stream.Name.Name, ExtensionFor(stream.Name, type), type,
                    Word(AmsdosHeader.LoadAddress), data.Length, Word(AmsdosHeader.EntryAddress)).Concat(data).ToArray();
            }
        }
        else return true;   // Nothing written: OPENOUT"d" reserves BASIC's buffer, and saves no file.

        string extension = ExtensionFor(stream.Name, type);
        try
        {
            Store.Save(stream.User, stream.Name.Name, extension, contents);
            Trace?.Invoke($"Save {stream.Name.Name}{(extension.Length > 0 ? "." + extension : "")}");
            FileEvent?.Invoke(new(FileEventKind.Saved, extension.Length > 0 ? $"{stream.Name.Name}.{extension}" : stream.Name.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn?.Invoke($"Couldn't save {stream.Name}: {ex.Message}");
            FileEvent?.Invoke(new(FileEventKind.SaveFailed, stream.Name.ToString(), ex.Message));
        }
        return true;
    }

    /// <summary>The name's extension, or AMSDOS's default for the type: BAS for BASIC, BIN for binary, none for ASCII.</summary>
    private static string ExtensionFor(AmsdosName name, byte type) =>
        name.Extension ?? (AmsdosHeader.IsAscii(type) ? "" : (type & 0x0E) == 0 ? "BAS" : "BIN");

    private bool AbandonOut()
    {
        if (_out is null) return false;
        _out = null;
        return true;
    }

    private static bool Fail(Z80Cpu cpu, byte error)
    {
        cpu.A = error;
        cpu.F = Failure;
        return true;
    }
}
