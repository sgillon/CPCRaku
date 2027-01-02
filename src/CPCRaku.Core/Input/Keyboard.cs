namespace CPCRaku.Core.Input;

/// <summary>
/// The keyboard matrix: 10 rows of 8 keys, read a row at a time through the
/// AY's I/O port. A pressed key reads as 0.
/// </summary>
/// <remarks>
/// Three layers are combined: the keys the player holds, one key (with or
/// without SHIFT) from a <see cref="TypingQueue"/> typing for them, and the
/// two joysticks. A key is down if any layer holds it.
/// </remarks>
public sealed class Keyboard
{
    public const int Rows = 10;

    private readonly byte[] _rows = new byte[Rows];
    private readonly JoystickState[] _joysticks = new JoystickState[2];
    private readonly byte[] _notedRows = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    private readonly JoystickState[] _notedJoysticks = new JoystickState[2];
    private CpcKey? _typedKey;
    private bool _typedShift;

    /// <summary>The rows the joysticks are wired to: joystick 0 has row 9 to itself, joystick 1 shares row 6 with keys.</summary>
    private static readonly int[] JoystickRows = [9, 6];

    public Keyboard() => ReleaseAll();

    public bool IsPressed(CpcKey key) => (ReadRow((int)key >> 3) & (1 << ((int)key & 7))) == 0;

    /// <summary>
    /// Frames in which the player pressed something new: a key going down, or
    /// a joystick direction or button coming on. Keys typed for the player
    /// don't count. Updated by <see cref="NotePresses"/>.
    /// </summary>
    public long PlayerPresses { get; private set; }

    /// <summary>
    /// Counts a press if anything has gone down since the last call. Once a
    /// frame (<see cref="CpcMachine.RunFrame"/>), because the front end sets
    /// the held keys afresh each frame.
    /// </summary>
    public void NotePresses()
    {
        bool pressed = false;
        for (int row = 0; row < Rows; row++)
        {
            pressed |= (~_rows[row] & _notedRows[row] & 0xFF) != 0;   // down now, up before
            _notedRows[row] = _rows[row];
        }
        for (int i = 0; i < _joysticks.Length; i++)
        {
            pressed |= (_joysticks[i] & ~_notedJoysticks[i]) != 0;
            _notedJoysticks[i] = _joysticks[i];
        }
        if (pressed) PlayerPresses++;
    }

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

    /// <summary>Sets what joystick 0 or 1 is doing.</summary>
    public void SetJoystick(int index, JoystickState state) => _joysticks[index] = state;

    public JoystickState Joystick(int index) => _joysticks[index];

    /// <summary>
    /// The key being typed and what <see cref="NotePresses"/> saw last. The
    /// keys and joysticks the player is holding aren't kept: they come from
    /// the player, as they are when the state is loaded.
    /// </summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_typedKey is { } key ? (int)key : -1);
        w.Write(_typedShift);
        w.WriteBlock(_notedRows);
        w.Write((byte)_notedJoysticks[0]);
        w.Write((byte)_notedJoysticks[1]);
        w.Write(PlayerPresses);
    }

    internal void LoadState(State.StateReader r)
    {
        int key = r.ReadInt(-1, Rows * 8 - 1);
        _typedKey = key < 0 ? null : (CpcKey)key;
        _typedShift = r.ReadBoolean();
        r.ReadBlockInto(_notedRows);
        _notedJoysticks[0] = (JoystickState)r.ReadByte();
        _notedJoysticks[1] = (JoystickState)r.ReadByte();
        PlayerPresses = r.ReadInt64();
    }

    /// <summary>The row as the CPU reads it; rows 10 to 15 have nothing on them.</summary>
    public byte ReadRow(int row)
    {
        if (row >= Rows) return 0xFF;
        int value = _rows[row];
        if (_typedKey is CpcKey key && (int)key >> 3 == row) value &= ~(1 << ((int)key & 7));
        if (_typedShift && row == (int)CpcKey.Shift >> 3) value &= ~(1 << ((int)CpcKey.Shift & 7));
        if (row == JoystickRows[0]) value &= ~(int)_joysticks[0];
        else if (row == JoystickRows[1]) value &= ~(int)_joysticks[1];
        return (byte)value;
    }
}

/// <summary>
/// A joystick's switches, as bits of its keyboard row: up, down, left, right,
/// fire 2, fire 1 (bits 0 to 5), on both joysticks.
/// </summary>
[Flags]
public enum JoystickState : byte
{
    None = 0,
    Up = 0x01,
    Down = 0x02,
    Left = 0x04,
    Right = 0x08,
    Fire2 = 0x10,
    Fire1 = 0x20,
}
