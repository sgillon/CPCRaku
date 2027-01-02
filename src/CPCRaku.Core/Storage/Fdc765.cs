using CPCRaku.Core.Media;

namespace CPCRaku.Core.Storage;

/// <summary>A sector read or write the disk controller is about to do.</summary>
/// <param name="Drive">0 for drive A, 1 for B.</param>
/// <param name="Cylinder">The cylinder the drive's head is on.</param>
/// <param name="SectorId">The sector ID asked for (R).</param>
public readonly record struct SectorAccess(int Drive, int Cylinder, int Head, byte SectorId, bool Write);

/// <summary>
/// The NEC µPD765A floppy disk controller, as wired in the CPC 6128: two
/// drives (only the US0 line is connected, so drives 2 and 3 are 0 and 1),
/// polled transfers with no DMA, and no terminal count line.
/// </summary>
/// <remarks>
/// <para>Seeks and transfers happen at once: bytes are ready as soon as the
/// CPU asks, and there's no overrun. The result codes follow the data sheet,
/// including those copy protections look for: missing sectors, CRC errors,
/// deleted data, odd sizes and weak sectors.</para>
/// <para>With no terminal count, a read or write always runs on past the
/// sector EOT names and stops with "end of cylinder" (ST0 &amp;40, ST1 &amp;80).
/// AMSDOS expects that and treats it as success.</para>
/// <para>See docs/developer/fdc-765.md.</para>
/// </remarks>
public sealed class Fdc765
{
    // Main status register bits.
    private const byte RequestForMaster = 0x80, DataToCpu = 0x40, ExecutionMode = 0x20, Busy = 0x10;

    // Status register bits.
    private const byte St0Abnormal = 0x40, St0Invalid = 0x80, St0SeekEnd = 0x20, St0NotReady = 0x08;
    private const byte St1EndOfCylinder = 0x80, St1DataError = 0x20, St1NoData = 0x04, St1MissingAddressMark = 0x01;
    private const byte St2ControlMark = 0x40, St2DataError = 0x20, St2WrongCylinder = 0x10, St2ScanHit = 0x08,
        St2ScanNotSatisfied = 0x04, St2BadCylinder = 0x02, St2MissingDataMark = 0x01;
    private const byte St3Ready = 0x20, St3Track0 = 0x10, St3TwoSided = 0x08;

    private enum Phase { Command, Execution, Result }

    private enum Op { None, ReadData, ReadDeleted, ReadTrack, WriteData, WriteDeleted, Format, ScanEqual, ScanLowOrEqual, ScanHighOrEqual }

    private readonly byte[] _command = new byte[9];
    private readonly byte[] _result = new byte[7];
    private readonly Queue<(byte St0, byte Cylinder)> _seekResults = new();

    private Phase _phase;
    private int _commandLength, _commandCount, _resultLength, _resultIndex;

    // The command being executed.
    private Op _op;
    private int _drive, _head, _sectorsLeft;
    private byte _c, _h, _r, _n, _eot, _dtl;
    private bool _multiTrack, _skipDeleted;
    private byte _st0, _st1, _st2;
    private bool _stopAfterSector;
    private DskSector? _sector;

    // The execution phase's data.
    private byte[] _buffer = [];
    private int _bufferIndex;
    private bool _toCpu;

    public FloppyDrive[] Drives { get; } = [new FloppyDrive(), new FloppyDrive()];

    /// <summary>Commands executed since reset: a cheap way to see that the disk is in use.</summary>
    public long CommandsExecuted { get; private set; }

    /// <summary>If set, receives each command and result as hex bytes, for debugging.</summary>
    public Action<string>? Trace { get; set; }

    /// <summary>
    /// Called as a read, write or scan starts, before the sector is looked
    /// for: the drive, the cylinder its head is on, the head, the sector ID
    /// asked for, and true for a write. It may change the disk in the drive.
    /// </summary>
    public Action<SectorAccess>? BeforeTransfer { get; set; }

    /// <summary>The motor line, shared by both drives (port &amp;FA7E bit 0).</summary>
    public bool MotorOn
    {
        get => Drives[0].MotorOn;
        set { foreach (var drive in Drives) drive.MotorOn = value; }
    }

    /// <summary>The controller's state in a line, for a state dump.</summary>
    internal string Describe() =>
        $"phase {_phase}, op {_op}, drive {_drive} head {_head}, C {_c:X2} H {_h:X2} R {_r:X2} N {_n:X2} EOT {_eot:X2}, " +
        $"ST0 {_st0:X2} ST1 {_st1:X2} ST2 {_st2:X2}, motor {(MotorOn ? "on" : "off")}, commands {CommandsExecuted}";

    public void Reset()
    {
        _phase = Phase.Command;
        _commandCount = 0;
        _op = Op.None;
        _seekResults.Clear();
        MotorOn = false;
        CommandsExecuted = 0;
    }

    /// <summary>The main status register (&amp;FB7E).</summary>
    public byte ReadStatus()
    {
        byte seeking = 0;
        foreach (var (st0, _) in _seekResults) seeking |= (byte)(1 << (st0 & 1));
        return (byte)(seeking | _phase switch
        {
            Phase.Command => RequestForMaster | (_commandCount > 0 ? Busy : 0),
            Phase.Execution => RequestForMaster | ExecutionMode | Busy | (_toCpu ? DataToCpu : 0),
            _ => RequestForMaster | DataToCpu | Busy,
        });
    }

    /// <summary>Reads the data register (&amp;FB7F).</summary>
    public byte ReadData()
    {
        switch (_phase)
        {
            case Phase.Execution when _toCpu:
                byte value = _buffer[_bufferIndex++];
                if (_bufferIndex == _buffer.Length) BufferDone();
                return value;
            case Phase.Result:
                byte result = _result[_resultIndex++];
                if (_resultIndex == _resultLength) _phase = Phase.Command;
                return result;
            default:
                return 0xFF;
        }
    }

    /// <summary>Writes the data register (&amp;FB7F).</summary>
    public void WriteData(byte value)
    {
        switch (_phase)
        {
            case Phase.Command:
                if (_commandCount == 0) _commandLength = CommandLength(value);
                _command[_commandCount++] = value;
                if (_commandCount == _commandLength)
                {
                    _commandCount = 0;
                    Execute();
                }
                break;
            case Phase.Execution when !_toCpu:
                _buffer[_bufferIndex++] = value;
                if (_bufferIndex == _buffer.Length) BufferDone();
                break;
        }
    }

    private static int CommandLength(byte command) => (command & 0x1F) switch
    {
        0x02 or 0x05 or 0x06 or 0x09 or 0x0C or 0x11 or 0x19 or 0x1D => 9,
        0x0D => 6,
        0x03 or 0x0F => 3,
        0x04 or 0x07 or 0x0A => 2,
        _ => 1,
    };

    private FloppyDrive Drive => Drives[_drive];

    /// <summary>ST0's head and unit bits, as the command gave them.</summary>
    private byte HeadAndUnit => (byte)(_command[1] & 0x07);

    private void Execute()
    {
        CommandsExecuted++;
        Trace?.Invoke("command " + Convert.ToHexString(_command, 0, _commandLength));
        byte command = _command[0];
        _drive = _command[1] & 1;
        _head = (_command[1] >> 2) & 1;
        _multiTrack = (command & 0x80) != 0;
        _skipDeleted = (command & 0x20) != 0;
        _st0 = HeadAndUnit;
        _st1 = _st2 = 0;
        _stopAfterSector = false;

        switch (command & 0x1F)
        {
            case 0x02: StartTransfer(Op.ReadTrack); break;
            case 0x03: _phase = Phase.Command; break;                     // Specify: timings, not modelled
            case 0x04: SenseDriveStatus(); break;
            case 0x05: StartTransfer(Op.WriteData); break;
            case 0x06: StartTransfer(Op.ReadData); break;
            case 0x07: Seek(0); break;                                    // Recalibrate
            case 0x08: SenseInterruptStatus(); break;
            case 0x09: StartTransfer(Op.WriteDeleted); break;
            case 0x0A: ReadId(); break;
            case 0x0C: StartTransfer(Op.ReadDeleted); break;
            case 0x0D: StartFormat(); break;
            case 0x0F: Seek(_command[2]); break;
            case 0x11: StartTransfer(Op.ScanEqual); break;
            case 0x19: StartTransfer(Op.ScanLowOrEqual); break;
            case 0x1D: StartTransfer(Op.ScanHighOrEqual); break;
            default: SetResult(St0Invalid); break;
        }
    }

    private void SenseDriveStatus()
    {
        var drive = Drive;
        byte st3 = HeadAndUnit;
        if (drive.Ready) st3 |= St3Ready;
        if (drive.Cylinder == 0) st3 |= St3Track0;
        if (drive.Disk?.Sides > 1) st3 |= St3TwoSided;
        SetResult(st3);
    }

    private void Seek(int cylinder)
    {
        var drive = Drive;
        drive.SeekTo(cylinder);
        byte st0 = (byte)(St0SeekEnd | HeadAndUnit);
        if (!drive.Ready) st0 |= St0Abnormal | St0NotReady;
        _seekResults.Enqueue((st0, (byte)drive.Cylinder));
        _phase = Phase.Command;
    }

    private void SenseInterruptStatus()
    {
        if (_seekResults.TryDequeue(out var seek)) SetResult(seek.St0, seek.Cylinder);
        else SetResult(St0Invalid);
    }

    private void ReadId()
    {
        var drive = Drive;
        if (!drive.Ready) { Finish(St0Abnormal | St0NotReady, 0, 0); return; }
        var track = drive.CurrentTrack(_head);
        if (track.Sectors.Count == 0) { Finish(St0Abnormal, St1MissingAddressMark, 0); return; }

        int index = drive.NextSectorIndex(track);
        var sector = track.Sectors[index];
        drive.Passed(track, index);
        _c = sector.C; _h = sector.H; _r = sector.R; _n = sector.N;
        Finish(0, 0, 0);
    }

    // ---- Read, write and scan --------------------------------------------

    private void StartTransfer(Op op)
    {
        _op = op;
        _c = _command[2]; _h = _command[3]; _r = _command[4]; _n = _command[5];
        _eot = _command[6]; _dtl = _command[8];
        _sectorsLeft = _eot;

        BeforeTransfer?.Invoke(new SectorAccess(_drive, Drive.Cylinder, _head, _r, op is Op.WriteData or Op.WriteDeleted));
        if (!Drive.Ready) { Finish(St0Abnormal | St0NotReady, 0, 0); return; }
        if (op == Op.ReadTrack) StartReadTrack();
        else NextSector();
    }

    /// <summary>The data length a command's N asks for: DTL when N is 0.</summary>
    private int TransferLength => _n == 0 ? Math.Max((int)_dtl, 1) : DskImage.SizeOf(_n);

    /// <summary>Finds the sector C H R N on the current track and starts transferring it.</summary>
    private void NextSector()
    {
        while (true)
        {
            var sector = FindSector();
            if (sector is null) return;   // finished with an error

            bool isDeleted = (sector.St2 & St2ControlMark) != 0;
            bool readsDeleted = _op is Op.ReadDeleted;
            if (_op is Op.ReadData or Op.ReadDeleted && isDeleted != readsDeleted)
            {
                // The other kind of data mark: skip it, or read it and stop.
                if (_skipDeleted)
                {
                    if (!AdvanceSector()) return;
                    continue;
                }
                _st2 |= St2ControlMark;
                _stopAfterSector = true;
            }

            _sector = sector;
            if (_op is Op.ReadData or Op.ReadDeleted)
            {
                if ((sector.St2 & St2MissingDataMark) != 0)
                {
                    Finish(St0Abnormal, (byte)(_st1 | St1MissingAddressMark), (byte)(_st2 | St2MissingDataMark));
                    return;
                }
                if ((sector.St1 & St1DataError) != 0 || (sector.St2 & St2DataError) != 0)
                {
                    _st1 |= St1DataError;
                    _st2 |= (byte)(sector.St2 & St2DataError);
                    _stopAfterSector = true;
                }
                BeginBuffer(ReadSector(sector), toCpu: true);
            }
            else
            {
                BeginBuffer(new byte[TransferLength], toCpu: false);
            }
            return;
        }
    }

    /// <summary>
    /// Searches two turns of the track for a sector whose ID matches. Returns
    /// null after setting the result if there isn't one.
    /// </summary>
    private DskSector? FindSector()
    {
        var drive = Drive;
        var track = drive.CurrentTrack(_head);
        int count = track.Sectors.Count;
        if (count == 0)
        {
            Finish(St0Abnormal, (byte)(_st1 | St1MissingAddressMark), _st2);
            return null;
        }

        bool wrongCylinder = false, badCylinder = false;
        int start = drive.NextSectorIndex(track);
        for (int i = 0; i < count * 2; i++)
        {
            int index = (start + i) % count;
            var sector = track.Sectors[index];
            if (sector.C == _c && sector.H == _h && sector.R == _r && sector.N == _n)
            {
                drive.Passed(track, index);
                return sector;
            }
            if (sector.C != _c)
            {
                wrongCylinder = true;
                badCylinder |= sector.C == 0xFF;
            }
        }

        byte st2 = _st2;
        if (wrongCylinder) st2 |= St2WrongCylinder;
        if (badCylinder) st2 |= St2BadCylinder;
        Finish(St0Abnormal, (byte)(_st1 | St1NoData), st2);
        return null;
    }

    /// <summary>The bytes a read returns: the sector's data, cut or padded to the length asked for.</summary>
    private byte[] ReadSector(DskSector sector)
    {
        var data = sector.NextRead();
        var bytes = new byte[TransferLength];
        data.AsSpan(0, Math.Min(data.Length, bytes.Length)).CopyTo(bytes);
        return bytes;
    }

    private void BeginBuffer(byte[] buffer, bool toCpu)
    {
        _buffer = buffer;
        _bufferIndex = 0;
        _toCpu = toCpu;
        _phase = Phase.Execution;
    }

    /// <summary>The CPU has read or written the last byte of the buffer.</summary>
    private void BufferDone()
    {
        switch (_op)
        {
            case Op.Format:
                FinishFormat();
                return;
            case Op.ReadTrack:
                Finish(St0Abnormal, (byte)(_st1 | St1EndOfCylinder), _st2);
                return;
            case Op.WriteData or Op.WriteDeleted:
                WriteSector(_sector!);
                Drive.Disk?.NoteWrite();
                break;
            case Op.ScanEqual or Op.ScanLowOrEqual or Op.ScanHighOrEqual:
                if (Scan(_sector!)) return;
                break;
        }

        if (_stopAfterSector) { Finish(St0Abnormal, _st1, _st2); return; }
        if (AdvanceSector()) NextSector();
    }

    private void WriteSector(DskSector sector)
    {
        sector.Copies = [(byte[])_buffer.Clone()];
        sector.St1 &= unchecked((byte)~St1DataError);
        sector.St2 = (byte)((sector.St2 & ~(St2DataError | St2ControlMark)) | (_op == Op.WriteDeleted ? St2ControlMark : 0));
    }

    /// <summary>Compares the sector with the CPU's bytes. True if the scan has finished.</summary>
    private bool Scan(DskSector sector)
    {
        var data = sector.NextRead();
        int comparison = 0;
        for (int i = 0; i < _buffer.Length && comparison == 0; i++)
        {
            if (_buffer[i] == 0xFF) continue;   // &FF matches anything
            byte disk = i < data.Length ? data[i] : (byte)0;
            comparison = disk.CompareTo(_buffer[i]);
        }
        bool hit = _op switch
        {
            Op.ScanEqual => comparison == 0,
            Op.ScanLowOrEqual => comparison <= 0,
            _ => comparison >= 0,
        };
        if (!hit) return false;
        Finish(0, _st1, (byte)(_st2 | (comparison == 0 ? St2ScanHit : 0)));
        return true;
    }

    /// <summary>
    /// Moves on to the next sector number. False (after setting the result)
    /// once the sector EOT names has been done: with no terminal count on the
    /// CPC, that's always "end of cylinder".
    /// </summary>
    private bool AdvanceSector()
    {
        if (_r != _eot)
        {
            _r++;
            return true;
        }
        if (_multiTrack && _head == 0)
        {
            _head = 1;
            _h ^= 1;
            _r = 1;
            return true;
        }
        if (_op is Op.ScanEqual or Op.ScanLowOrEqual or Op.ScanHighOrEqual)
        {
            Finish(0, _st1, (byte)(_st2 | St2ScanNotSatisfied));
            return false;
        }
        _c++;
        _r = 1;
        Finish(St0Abnormal, (byte)(_st1 | St1EndOfCylinder), _st2);
        return false;
    }

    /// <summary>Read Track: EOT sectors in the order they pass the head, from the index hole.</summary>
    private void StartReadTrack()
    {
        var track = Drive.CurrentTrack(_head);
        if (track.Sectors.Count == 0) { Finish(St0Abnormal, St1MissingAddressMark, 0); return; }

        int length = TransferLength;
        var bytes = new byte[length * Math.Max((int)_eot, 1)];
        bool idMismatch = true;
        for (int i = 0; i * length < bytes.Length; i++)
        {
            var sector = track.Sectors[i % track.Sectors.Count];
            if (sector.C == _c && sector.H == _h && sector.R == _r && sector.N == _n) idMismatch = false;
            var data = sector.NextRead();
            data.AsSpan(0, Math.Min(data.Length, length)).CopyTo(bytes.AsSpan(i * length));
        }
        if (idMismatch) _st1 |= St1NoData;
        BeginBuffer(bytes, toCpu: true);
    }

    // ---- Format ------------------------------------------------------------

    private void StartFormat()
    {
        _op = Op.Format;
        _n = _command[2];
        if (!Drive.Ready) { Finish(St0Abnormal | St0NotReady, 0, 0); return; }
        // The CPU supplies C, H, R and N for each sector.
        BeginBuffer(new byte[4 * Math.Max((int)_command[3], 1)], toCpu: false);
    }

    private void FinishFormat()
    {
        var drive = Drive;
        byte filler = _command[5];
        var sectors = new List<DskSector>();
        for (int i = 0; i < _buffer.Length; i += 4)
        {
            var data = new byte[DskImage.SizeOf(_buffer[i + 3])];
            Array.Fill(data, filler);
            sectors.Add(new DskSector(_buffer[i], _buffer[i + 1], _buffer[i + 2], _buffer[i + 3], 0, 0, [data]));
        }
        var last = sectors[^1];
        int side = drive.Disk!.Sides > 1 ? _head : 0;
        drive.Disk.SetTrack(drive.Cylinder, side, new DskTrack(drive.Cylinder, side, _command[4], filler, sectors));
        _c = last.C; _h = last.H; _r = last.R; _n = last.N;
        Finish(0, 0, 0);
    }

    // ---- Save states -------------------------------------------------------

    /// <summary>
    /// The drives and the controller, mid-command if need be. Disks are
    /// written as numbers, from <paramref name="diskNumber"/> (-1 for none):
    /// the machine keeps the disks themselves.
    /// </summary>
    internal void SaveState(State.StateWriter w, Func<DskImage?, int> diskNumber)
    {
        foreach (var drive in Drives)
        {
            w.Write(diskNumber(drive.Disk));
            drive.SaveState(w);
        }
        w.WriteBlock(_command);
        w.WriteBlock(_result);
        w.Write(_seekResults.Count);
        foreach (var (st0, cylinder) in _seekResults)
        {
            w.Write(st0);
            w.Write(cylinder);
        }
        w.Write((int)_phase);
        w.Write(_commandLength);
        w.Write(_commandCount);
        w.Write(_resultLength);
        w.Write(_resultIndex);
        w.Write((int)_op);
        w.Write(_drive);
        w.Write(_head);
        w.Write(_sectorsLeft);
        w.Write(_c);
        w.Write(_h);
        w.Write(_r);
        w.Write(_n);
        w.Write(_eot);
        w.Write(_dtl);
        w.Write(_multiTrack);
        w.Write(_skipDeleted);
        w.Write(_st0);
        w.Write(_st1);
        w.Write(_st2);
        w.Write(_stopAfterSector);
        // The sector being read or written is always on the current track.
        w.Write(_sector is null ? -1 : Drive.CurrentTrack(_head).Sectors.IndexOf(_sector));
        w.WriteBlock(_buffer);
        w.Write(_bufferIndex);
        w.Write(_toCpu);
        w.Write(CommandsExecuted);
    }

    /// <param name="diskAt">The disk for a number <see cref="SaveState"/> wrote (null for -1).</param>
    internal void LoadState(State.StateReader r, Func<int, DskImage?> diskAt)
    {
        foreach (var drive in Drives) drive.LoadState(r, diskAt(r.ReadInt32()));
        r.ReadBlockInto(_command);
        r.ReadBlockInto(_result);
        _seekResults.Clear();
        int seeks = r.ReadInt(0, 64);
        for (int i = 0; i < seeks; i++) _seekResults.Enqueue((r.ReadByte(), r.ReadByte()));
        _phase = (Phase)r.ReadInt((int)Phase.Command, (int)Phase.Result);
        _commandLength = r.ReadInt(0, _command.Length);
        _commandCount = r.ReadInt(0, _command.Length);
        _resultLength = r.ReadInt(0, _result.Length);
        _resultIndex = r.ReadInt(0, _result.Length);
        _op = (Op)r.ReadInt((int)Op.None, (int)Op.ScanHighOrEqual);
        _drive = r.ReadInt(0, Drives.Length - 1);
        _head = r.ReadInt(0, 1);
        _sectorsLeft = r.ReadInt32();
        _c = r.ReadByte();
        _h = r.ReadByte();
        _r = r.ReadByte();
        _n = r.ReadByte();
        _eot = r.ReadByte();
        _dtl = r.ReadByte();
        _multiTrack = r.ReadBoolean();
        _skipDeleted = r.ReadBoolean();
        _st0 = r.ReadByte();
        _st1 = r.ReadByte();
        _st2 = r.ReadByte();
        _stopAfterSector = r.ReadBoolean();
        var sectors = Drive.CurrentTrack(_head).Sectors;
        int sector = r.ReadInt(-1, sectors.Count - 1);
        _sector = sector < 0 ? null : sectors[sector];
        _buffer = r.ReadBlock();
        _bufferIndex = r.ReadInt(0, _buffer.Length);
        _toCpu = r.ReadBoolean();
        CommandsExecuted = r.ReadInt64();
    }

    // ---- Results -----------------------------------------------------------

    /// <summary>Ends a command with the standard seven-byte result.</summary>
    private void Finish(byte st0, byte st1, byte st2)
    {
        _op = Op.None;
        SetResult((byte)(st0 | _st0 | (_head << 2 & 0x04)), st1, st2, _c, _h, _r, _n);
    }

    private void SetResult(params ReadOnlySpan<byte> bytes)
    {
        Trace?.Invoke("result  " + Convert.ToHexString(bytes));
        bytes.CopyTo(_result);
        _resultLength = bytes.Length;
        _resultIndex = 0;
        _phase = Phase.Result;
    }
}
