using System.Text.RegularExpressions;
using CPCRaku.Core.Files;

namespace CPCRaku.Core.Media;

/// <summary>How a block was saved: by the CPC firmware's routines (or a copy), or a Spectrum ROM routine's conversion.</summary>
public enum TapeBlockFormat { Firmware, Spectrum }

/// <summary>
/// Keeps the files software saves to tape through the firmware, each as a
/// CDT image of its own in <c>saves\&lt;name&gt;\tape</c>, and finds them by name
/// when the software loads them again. A file saved again replaces the copy
/// before, as a player would record over it.
/// </summary>
/// <remarks>
/// <para>The firmware writes a file as pairs of records: a header (sync &amp;2C:
/// the name, the block number, and flags for the first and last blocks), then
/// up to 2K of data (sync &amp;16). A file is kept once its last block's data
/// record is written.</para>
/// <para>A block saved without a header (by a game's own copy of the
/// firmware's routines, or a Spectrum ROM routine's conversion) has no name.
/// It's kept as a CDT of its own, named by its format, address, length and
/// sync byte (<c>firmware-0040-9DC0-16.cdt</c>), and found again by those:
/// a game loads its save with the same registers it saved it with. See
/// docs/developer/tapes.md.</para>
/// </remarks>
public sealed class TapeSaves
{
    /// <summary>The silence after a header record, as the firmware leaves, in milliseconds.</summary>
    private const int PauseAfterHeader = 15;

    /// <summary>The silence after a data record: the firmware stops and starts the motor.</summary>
    private const int PauseAfterData = 2500;

    private const int NameLength = 16, BlockNumber = 16, LastBlock = 17, FirstBlock = 23, HeaderLength = 64;

    private Dictionary<string, (string Path, IReadOnlyList<TapeBlock> Blocks)>? _files;
    private readonly Dictionary<(TapeBlockFormat, byte, ushort, int), byte[]> _blocks = [];

    private static readonly Regex BlockFileName = new(@"^(firmware|spectrum)-([0-9A-F]{4})-([0-9A-F]{4})-([0-9A-F]{2})\.cdt$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly List<(byte Sync, byte[] Data)> _writing = [];
    private string? _writingName;
    private bool _lastBlockHeader;

    /// <param name="folder">Where the files go: <c>saves\&lt;name&gt;\tape</c>.</param>
    public TapeSaves(string folder) => Folder = folder;

    public string Folder { get; }

    /// <summary>Reports problems reading the saved files.</summary>
    public Action<string>? Warn { get; set; }

    /// <summary>Raised with the file's name and where it went when a file is saved.</summary>
    public event Action<string, string>? Saved;

    /// <summary>Raised with the file's name and the error when a file can't be saved.</summary>
    public event Action<string, string>? SaveFailed;

    /// <summary>
    /// The blocks of the saved file with this name (letter case and trailing
    /// spaces aside), header and data records in order; or null if there isn't one.
    /// </summary>
    public IReadOnlyList<TapeBlock>? Find(string name)
    {
        string key = Key(name);
        if (key.Length == 0) return null;
        return Files().TryGetValue(key, out var file) ? file.Blocks : null;
    }

    /// <summary>
    /// The data of the block saved without a header in this format, with this
    /// sync (or flag) byte, address and length; or null if there isn't one.
    /// </summary>
    public byte[]? FindBlock(TapeBlockFormat format, byte sync, ushort address, int length)
    {
        Files();
        return _blocks.TryGetValue((format, sync, address, length), out var data) ? data : null;
    }

    /// <summary>
    /// Takes a record the firmware is writing (as CAS WRITE is asked to), and
    /// saves the file once its last record arrives. A header that starts a
    /// file drops any file left unfinished. A record outside any file is kept
    /// as a block of its own.
    /// </summary>
    public void Write(byte sync, ushort address, byte[] data)
    {
        if (sync == TapeRecord.HeaderSync && data.Length >= FirstBlock + 1)
        {
            if (data[FirstBlock] != 0 || data[BlockNumber] == 1)
            {
                _writing.Clear();
                _writingName = HeaderName(data);
            }
            _lastBlockHeader = data[LastBlock] != 0;
        }
        if (_writingName is null)
        {
            WriteBlock(TapeBlockFormat.Firmware, sync, address, data);   // a record outside any file
            return;
        }
        _writing.Add((sync, data));
        if (sync != TapeRecord.HeaderSync && _lastBlockHeader) Finish();
    }

    private void Finish()
    {
        string name = _writingName!;
        var records = _writing.Select(r => (TapeRecord.Write(r.Sync, r.Data),
            r.Sync == TapeRecord.HeaderSync ? PauseAfterHeader : PauseAfterData)).ToList();
        _writing.Clear();
        _writingName = null;
        _lastBlockHeader = false;

        byte[] image = CdtWriter.Build(records);
        string path = Path.Combine(Folder, FileName(name));
        // Kept for this run even if the file can't be written.
        Files()[Key(name)] = (path, CdtImage.Parse(image, Path.GetFileName(path)).Blocks);
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(path, image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(name, ex.Message);
            return;
        }
        Saved?.Invoke(name, path);
    }

    /// <summary>
    /// Keeps a block saved without a header, replacing any saved before with
    /// the same format, sync byte, address and length.
    /// </summary>
    public void WriteBlock(TapeBlockFormat format, byte sync, ushort address, byte[] data)
    {
        Files();
        _blocks[(format, sync, address, data.Length)] = data;
        string name = $"{data.Length} bytes";
        string path = Path.Combine(Folder, $"{(format == TapeBlockFormat.Firmware ? "firmware" : "spectrum")}-{address:X4}-{data.Length:X4}-{sync:X2}.cdt");
        byte[] image = format == TapeBlockFormat.Firmware
            ? CdtWriter.Build([(TapeRecord.Write(sync, data), PauseAfterData)])
            : CdtWriter.BuildSpectrum(sync, data);
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(path, image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(name, ex.Message);
            return;
        }
        Saved?.Invoke(name, path);
    }

    /// <summary>A block file's data, checked: a firmware record's CRCs, or a Spectrum block's flag and checksum.</summary>
    private static byte[]? ReadBlock(TapeBlockFormat format, byte sync, int length, TapeBlock block)
    {
        if (format == TapeBlockFormat.Firmware) return TapeRecord.Read(block, sync, length);
        var bytes = block.Data;
        if (bytes.Length != length + 2 || bytes[0] != sync) return null;
        byte check = 0;
        foreach (byte b in bytes) check ^= b;
        return check == 0 ? bytes[1..^1] : null;
    }

    /// <summary>The saved files, read from the folder the first time they're needed.</summary>
    private Dictionary<string, (string Path, IReadOnlyList<TapeBlock> Blocks)> Files()
    {
        if (_files is not null) return _files;
        _files = [];
        if (!Directory.Exists(Folder)) return _files;
        foreach (string path in Directory.EnumerateFiles(Folder, "*.cdt").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var tape = CdtImage.Load(path);
                if (BlockFileName.Match(Path.GetFileName(path)) is { Success: true } block)
                {
                    var format = block.Groups[1].Value.Equals("firmware", StringComparison.OrdinalIgnoreCase) ? TapeBlockFormat.Firmware : TapeBlockFormat.Spectrum;
                    ushort address = Convert.ToUInt16(block.Groups[2].Value, 16);
                    int length = Convert.ToInt32(block.Groups[3].Value, 16);
                    byte sync = Convert.ToByte(block.Groups[4].Value, 16);
                    var data = tape.Blocks.Where(b => b.Kind == TapeBlockKind.Data).Select(b => ReadBlock(format, sync, length, b)).FirstOrDefault(d => d is not null);
                    if (data is null) Warn?.Invoke($"The saved tape file {Path.GetFileName(path)} doesn't hold the block its name says: left out.");
                    else _blocks[(format, sync, address, length)] = data;
                    continue;
                }
                var header = tape.Blocks.Select(b => TapeRecord.Read(b, TapeRecord.HeaderSync, HeaderLength)).FirstOrDefault(h => h is not null);
                if (header is null) { Warn?.Invoke($"The saved tape file {Path.GetFileName(path)} has no file header: left out."); continue; }
                _files[Key(HeaderName(header))] = (path, tape.Blocks);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Warn?.Invoke($"The saved tape file {Path.GetFileName(path)} can't be read: {ex.Message}");
            }
        }
        return _files;
    }

    /// <summary>A file name as the firmware matches it: upper case, without the padding.</summary>
    private static string Key(string name) => name.TrimEnd(' ', '\0').ToUpperInvariant();

    /// <summary>The name in a header record: up to 16 characters, padded with nulls.</summary>
    private static string HeaderName(ReadOnlySpan<byte> header)
    {
        var name = new System.Text.StringBuilder();
        foreach (byte b in header[..NameLength])
        {
            if (b == 0) break;
            name.Append((char)(b & 0x7F));
        }
        return name.ToString().TrimEnd();
    }

    /// <summary>The CDT's file name: the tape name, with characters Windows or Linux can't take replaced.</summary>
    private static string FileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|").ToHashSet();
        string safe = new(name.Select(c => c < ' ' || invalid.Contains(c) ? '_' : c).ToArray());
        safe = safe.Trim().TrimEnd('.');
        return (safe.Length > 0 ? safe : "unnamed") + ".cdt";
    }
}
