namespace CPCRaku.Core.Media;

/// <summary>What a tape block is, as far as CPCRaku cares.</summary>
public enum TapeBlockKind
{
    /// <summary>A pilot tone, sync pulses and data (TZX &amp;10 and &amp;11).</summary>
    Data,
    /// <summary>Data with no pilot or sync (TZX &amp;14).</summary>
    PureData,
    /// <summary>A pure tone (&amp;12) or a pulse sequence (&amp;13).</summary>
    Pulses,
    /// <summary>A sampled signal (TZX &amp;15).</summary>
    DirectRecording,
    /// <summary>Silence (TZX &amp;20).</summary>
    Pause,
    /// <summary>Anything else: groups, loops, text and other information.</summary>
    Other,
}

/// <summary>One block of a tape image.</summary>
/// <param name="Id">The TZX block ID.</param>
/// <param name="Data">
/// The bytes of a data block (<see cref="TapeBlockKind.Data"/> or
/// <see cref="TapeBlockKind.PureData"/>), as recorded: for a firmware block,
/// the sync byte first. Empty for other blocks.
/// </param>
/// <param name="FirstPulse">Where the block's signal starts in <see cref="CdtImage.Pulses"/>.</param>
public sealed record TapeBlock(int Id, TapeBlockKind Kind, byte[] Data, int FirstPulse)
{
    /// <summary>A block's text (TZX &amp;30), group name (&amp;21), or empty.</summary>
    public string Text { get; init; } = "";

    /// <summary>The length of a zero bit's pulses, in T-states (data blocks only).</summary>
    public int ZeroPulse { get; init; }

    /// <summary>The length of a one bit's pulses, in T-states (data blocks only).</summary>
    public int OnePulse { get; init; }

    /// <summary>The pulses in the pilot tone before the data (data blocks only).</summary>
    public int PilotPulses { get; init; }

    /// <summary>Bits used in the last byte of the data (8 for a whole byte).</summary>
    public int UsedBits { get; init; } = 8;
}

/// <summary>
/// One period of a tape signal: the level held for a number of T-states, at
/// the ZX Spectrum's 3.5 MHz clock that CDT (TZX) timings are given in.
/// </summary>
public readonly record struct TapePulse(int TStates, bool High);

/// <summary>
/// A CDT tape image: the TZX format, used for CPC tapes. The blocks are kept,
/// and also turned into the signal a tape deck plays.
/// </summary>
/// <remarks>
/// <para>Every pulse is an edge: the level flips at its start and holds for
/// its length. A pause is low, after an edge that ends the last pulse and
/// 1 ms of the opposite level. A direct recording sets the level sample by
/// sample. Loops are
/// played out in full. See docs/developer/tapes.md.</para>
/// <para>The format is at https://worldofspectrum.net/TZXformat.html.</para>
/// </remarks>
public sealed class CdtImage
{
    /// <summary>The clock CDT timings are given at: the ZX Spectrum's.</summary>
    public const int TStatesPerSecond = 3_500_000;

    private const int TStatesPerMs = TStatesPerSecond / 1000;
    private static readonly byte[] Signature = "ZXTape!\x1A"u8.ToArray();

    private CdtImage(string name, List<TapeBlock> blocks, TapePulse[] pulses, List<string> warnings)
    {
        Name = name;
        Blocks = blocks;
        Pulses = pulses;
        Warnings = warnings;
    }

    /// <summary>The name the image was loaded under.</summary>
    public string Name { get; }

    /// <summary>The blocks in tape order (loops are not repeated here).</summary>
    public IReadOnlyList<TapeBlock> Blocks { get; }

    /// <summary>The whole tape's signal, start to end.</summary>
    public TapePulse[] Pulses { get; }

    /// <summary>Blocks CPCRaku skipped because it can't play them.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The tape's length in T-states.</summary>
    public long Length => Pulses.Sum(p => (long)p.TStates);

    public static CdtImage Load(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    /// <exception cref="InvalidDataException">Not a CDT (TZX) image, or cut short.</exception>
    public static CdtImage Parse(byte[] image, string name)
    {
        if (image.Length < 10 || !image.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException($"{name} isn't a CDT tape image.");
        try
        {
            return new Builder(image, name).Build();
        }
        catch (IndexOutOfRangeException)
        {
            throw new InvalidDataException($"{name} is cut short: its last block is incomplete.");
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException($"{name} is cut short: its last block is incomplete.");
        }
    }

    /// <summary>Reads the blocks, and plays them into pulses as it goes.</summary>
    private sealed class Builder(byte[] b, string name)
    {
        private readonly List<TapeBlock> _blocks = [];
        private readonly List<TapePulse> _pulses = [];
        private readonly List<string> _warnings = [];
        private bool _level;

        public CdtImage Build()
        {
            // Read every block first, then play them, so loops can repeat.
            var blocks = new List<(TapeBlock Block, int Start, int Repeat)>();
            int at = 10;
            while (at < b.Length)
            {
                int start = at;
                var (block, next, repeat) = ReadBlock(at);
                blocks.Add((block, start, repeat));
                at = next;
            }

            var firstPulse = new int[blocks.Count];
            Array.Fill(firstPulse, -1);
            int loopStart = -1, loopCount = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                var (block, start, repeat) = blocks[i];
                if (firstPulse[i] < 0) firstPulse[i] = _pulses.Count;
                switch (block.Id)
                {
                    case 0x24:
                        loopStart = i + 1;
                        loopCount = repeat;
                        break;
                    case 0x25 when loopStart >= 0:
                        if (--loopCount > 0) i = loopStart - 1;
                        else loopStart = -1;
                        break;
                    default:
                        Play(start);
                        break;
                }
            }

            for (int i = 0; i < blocks.Count; i++)
                _blocks.Add(blocks[i].Block with { FirstPulse = firstPulse[i] });
            return new CdtImage(name, _blocks, [.. _pulses], _warnings);
        }

        private int U16(int at) => b[at] | b[at + 1] << 8;
        private int U24(int at) => b[at] | b[at + 1] << 8 | b[at + 2] << 16;
        private int U32(int at) => U16(at) | U16(at + 2) << 16;

        private string Ascii(int at, int length) =>
            new(b.AsSpan(at, length).ToArray().Select(c => c is >= 32 and < 127 ? (char)c : ' ').ToArray());

        /// <summary>One block's description, where the next starts, and a loop's count.</summary>
        private (TapeBlock, int Next, int Repeat) ReadBlock(int at)
        {
            int id = b[at++];
            TapeBlock Block(TapeBlockKind kind, byte[]? data = null) => new(id, kind, data ?? [], 0);
            switch (id)
            {
                case 0x10:
                {
                    int length = U16(at + 2);
                    return (Block(TapeBlockKind.Data, b[(at + 4)..(at + 4 + length)]) with
                    {
                        ZeroPulse = 855, OnePulse = 1710, PilotPulses = length > 0 && b[at + 4] < 0x80 ? 8063 : 3223,
                    },
                        at + 4 + length, 0);
                }
                case 0x11:
                {
                    int length = U24(at + 15);
                    return (Block(TapeBlockKind.Data, b[(at + 18)..(at + 18 + length)]) with
                    {
                        ZeroPulse = U16(at + 6), OnePulse = U16(at + 8), UsedBits = b[at + 12], PilotPulses = U16(at + 10),
                    }, at + 18 + length, 0);
                }
                case 0x12: return (Block(TapeBlockKind.Pulses), at + 4, 0);
                case 0x13: return (Block(TapeBlockKind.Pulses), at + 1 + 2 * b[at], 0);
                case 0x14:
                {
                    int length = U24(at + 7);
                    return (Block(TapeBlockKind.PureData, b[(at + 10)..(at + 10 + length)]) with
                    {
                        ZeroPulse = U16(at), OnePulse = U16(at + 2), UsedBits = b[at + 4],
                    }, at + 10 + length, 0);
                }
                case 0x15: return (Block(TapeBlockKind.DirectRecording), at + 8 + U24(at + 5), 0);
                case 0x20: return (Block(TapeBlockKind.Pause), at + 2, 0);
                case 0x21: return (Block(TapeBlockKind.Other) with { Text = Ascii(at + 1, b[at]) }, at + 1 + b[at], 0);
                case 0x22 or 0x25 or 0x27: return (Block(TapeBlockKind.Other), at, 0);
                case 0x23: return (Block(TapeBlockKind.Other), at + 2, 0);
                case 0x24: return (Block(TapeBlockKind.Other), at + 2, U16(at));
                case 0x26: return (Block(TapeBlockKind.Other), at + 2 + 2 * U16(at), 0);
                case 0x28 or 0x32: return (Block(TapeBlockKind.Other), at + 2 + U16(at), 0);
                case 0x2A or 0x2B or 0x18 or 0x19: return (Block(TapeBlockKind.Other), at + 4 + U32(at), 0);
                case 0x30: return (Block(TapeBlockKind.Other) with { Text = Ascii(at + 1, b[at]) }, at + 1 + b[at], 0);
                case 0x31: return (Block(TapeBlockKind.Other) with { Text = Ascii(at + 2, b[at + 1]) }, at + 2 + b[at + 1], 0);
                case 0x33: return (Block(TapeBlockKind.Other), at + 1 + 3 * b[at], 0);
                case 0x35: return (Block(TapeBlockKind.Other), at + 20 + U32(at + 16), 0);
                case 0x5A: return (Block(TapeBlockKind.Other), at + 9, 0);
                default:
                    // TZX 1.10 on: every new block starts with its length.
                    return (Block(TapeBlockKind.Other), at + 4 + U32(at), 0);
            }
        }

        /// <summary>Adds the signal of the block at <paramref name="at"/> (its ID byte).</summary>
        private void Play(int at)
        {
            int id = b[at++];
            switch (id)
            {
                case 0x10:
                {
                    int length = U16(at + 2);
                    int pilots = length > 0 && b[at + 4] < 0x80 ? 8063 : 3223;
                    Tone(2168, pilots);
                    Pulse(667);
                    Pulse(735);
                    Bits(at + 4, length, 8, 855, 1710);
                    Pause(U16(at));
                    break;
                }
                case 0x11:
                    Tone(U16(at), U16(at + 10));
                    Pulse(U16(at + 2));
                    Pulse(U16(at + 4));
                    Bits(at + 18, U24(at + 15), b[at + 12], U16(at + 6), U16(at + 8));
                    Pause(U16(at + 13));
                    break;
                case 0x12:
                    Tone(U16(at), U16(at + 2));
                    break;
                case 0x13:
                    for (int i = 0; i < b[at]; i++) Pulse(U16(at + 1 + 2 * i));
                    break;
                case 0x14:
                    Bits(at + 10, U24(at + 7), b[at + 4], U16(at), U16(at + 2));
                    Pause(U16(at + 5));
                    break;
                case 0x15:
                    Samples(at + 8, U24(at + 5), b[at + 4], U16(at));
                    Pause(U16(at + 2));
                    break;
                case 0x20:
                    // A pause of 0 means "stop the tape". On a CPC the motor
                    // relay does that, so it's just a gap of nothing.
                    Pause(U16(at));
                    break;
                case 0x2B:
                    _level = b[at + 4] != 0;
                    break;
                case 0x18 or 0x19:
                    _warnings.Add($"{name}: block &{id:X2} ({(id == 0x18 ? "CSW recording" : "generalized data")}) can't be played yet, so it was skipped.");
                    break;
                case 0x23 or 0x26 or 0x27 or 0x28:
                    _warnings.Add($"{name}: block &{id:X2} (a jump, call or choice) was ignored, and the tape plays straight on.");
                    break;
            }
        }

        private void Pulse(int tStates)
        {
            if (tStates <= 0) return;
            _level = !_level;
            _pulses.Add(new TapePulse(tStates, _level));
        }

        private void Tone(int tStates, int count)
        {
            for (int i = 0; i < count; i++) Pulse(tStates);
        }

        /// <summary>Each bit is two pulses, most significant bit first.</summary>
        private void Bits(int at, int length, int usedBits, int zero, int one)
        {
            for (int i = 0; i < length; i++)
            {
                int bits = i == length - 1 && usedBits is > 0 and < 8 ? usedBits : 8;
                for (int bit = 0; bit < bits; bit++)
                {
                    int pulse = (b[at + i] & 0x80 >> bit) != 0 ? one : zero;
                    Pulse(pulse);
                    Pulse(pulse);
                }
            }
        }

        /// <summary>Each bit is the level for one sample, most significant bit first.</summary>
        private void Samples(int at, int length, int usedBits, int tStatesPerSample)
        {
            for (int i = 0; i < length; i++)
            {
                int bits = i == length - 1 && usedBits is > 0 and < 8 ? usedBits : 8;
                for (int bit = 0; bit < bits; bit++) Hold((b[at + i] & 0x80 >> bit) != 0, tStatesPerSample);
            }
        }

        /// <summary>Holds a level, joining it to the last period if that's the same level.</summary>
        private void Hold(bool high, int tStates)
        {
            if (tStates <= 0) return;
            _level = high;
            if (_pulses.Count > 0 && _pulses[^1].High == high)
                _pulses[^1] = _pulses[^1] with { TStates = _pulses[^1].TStates + tStates };
            else
                _pulses.Add(new TapePulse(tStates, high));
        }

        /// <summary>
        /// Silence, which is low. The last pulse still ends with an edge, so a
        /// loader timing it sees it end: 1 ms of the opposite level comes first
        /// (as the TZX format says), then low for the rest.
        /// </summary>
        private void Pause(int ms)
        {
            if (ms <= 0) return;
            int tStates = ms * TStatesPerMs;
            if (_pulses.Count > 0)
            {
                Hold(!_level, TStatesPerMs);
                tStates -= TStatesPerMs;
            }
            Hold(false, tStates);
        }
    }
}
