namespace CPCRaku.Core.Input;

/// <summary>
/// The keyboard matrix: 10 rows of 8 keys, read a row at a time through the
/// AY's I/O port. A pressed key reads as 0.
/// </summary>
/// <remarks>
/// Two layers are combined: the keys the player holds, and one key (with or
/// without SHIFT) from a <see cref="TypingQueue"/> typing for them. A key is
/// down if either layer holds it.
/// </remarks>
public sealed class Keyboard
{
    public const int Rows = 10;

    private readonly byte[] _rows = new byte[Rows];
    private CpcKey? _typedKey;
    private bool _typedShift;

    public Keyboard() => ReleaseAll();

    public bool IsPressed(CpcKey key) => (ReadRow((int)key >> 3) & (1 << ((int)key & 7))) == 0;

    public void Set(CpcKey key, bool pressed)
    {
        int row = (int)key >> 3, mask = 1 << ((int)key & 7);
        _rows[row] = (byte)(pressed ? _rows[row] & ~mask : _rows[row] | mask);
    }

    public void Press(CpcKey key) => Set(key, true);

    public void Release(CpcKey key) => Set(key, false);

    /// <summary>Releases every key the player holds (not the typed one).</summary>
    public void ReleaseAll() => Array.Fill(_rows, (byte)0xFF);

    /// <summary>The key being typed for the player, or null for none.</summary>
    public void SetTyped(CpcKey? key, bool shift)
    {
        _typedKey = key;
        _typedShift = shift && key is not null;
    }

    /// <summary>The row as the CPU reads it; rows 10 to 15 have nothing on them.</summary>
    public byte ReadRow(int row)
    {
        if (row >= Rows) return 0xFF;
        int value = _rows[row];
        if (_typedKey is CpcKey key && (int)key >> 3 == row) value &= ~(1 << ((int)key & 7));
        if (_typedShift && row == (int)CpcKey.Shift >> 3) value &= ~(1 << ((int)CpcKey.Shift & 7));
        return (byte)value;
    }
}
