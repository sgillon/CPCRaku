using CPCRaku.Core.Input;

namespace CPCRaku.Tests;

public class KeyboardTests
{
    [Theory]
    [InlineData("OS_6128.ROM", 0x1EEF)]
    [InlineData("OS_464.ROM", 0x1D69)]
    public void Layout_tables_are_the_firmwares(string rom, int address)
    {
        byte[] image = TestMachines.Rom(rom);

        Assert.Equal(image.AsSpan(address, 80).ToArray(), KeyboardLayout.Normal);
        Assert.Equal(image.AsSpan(address + 80, 80).ToArray(), KeyboardLayout.Shifted);
    }

    [Theory]
    [InlineData('a', CpcKey.A, false)]
    [InlineData('A', CpcKey.A, true)]
    [InlineData('+', CpcKey.Semicolon, true)]   // Shift+= on a PC
    [InlineData('@', CpcKey.At, false)]         // Shift+' on a UK PC
    [InlineData('£', CpcKey.Caret, true)]
    [InlineData('|', CpcKey.At, true)]
    [InlineData('"', CpcKey.D2, true)]
    [InlineData('_', CpcKey.D0, true)]
    [InlineData(' ', CpcKey.Space, false)]
    [InlineData('X', CpcKey.X, true)]           // not joystick 0's fire button, which the table also calls X
    [InlineData('\n', CpcKey.Return, false)]
    public void Characters_map_to_keys(char c, CpcKey key, bool shift)
    {
        Assert.True(KeyboardLayout.TryGetKey(c, out var actualKey, out bool actualShift));
        Assert.Equal((key, shift), (actualKey, actualShift));
    }

    [Theory]
    [InlineData('~')]
    [InlineData('€')]
    [InlineData('\t')]
    public void Characters_the_CPC_cant_type_have_no_key(char c) =>
        Assert.False(KeyboardLayout.TryGetKey(c, out _, out _));

    [Fact]
    public void Matrix_reads_pressed_keys_as_zero_bits()
    {
        var keyboard = new Keyboard();
        keyboard.Press(CpcKey.Space);     // row 5 bit 7
        keyboard.Press(CpcKey.Joy0Fire1); // row 9 bit 5

        Assert.Equal(0x7F, keyboard.ReadRow(5));
        Assert.Equal(0xDF, keyboard.ReadRow(9));
        Assert.Equal(0xFF, keyboard.ReadRow(0));
        Assert.Equal(0xFF, keyboard.ReadRow(12));
    }

    [Fact]
    public void Typed_key_adds_to_held_keys_with_shift()
    {
        var keyboard = new Keyboard();
        keyboard.Press(CpcKey.Q);
        keyboard.SetTyped(CpcKey.A, shift: true);

        Assert.True(keyboard.IsPressed(CpcKey.Q));
        Assert.True(keyboard.IsPressed(CpcKey.A));
        Assert.True(keyboard.IsPressed(CpcKey.Shift));

        keyboard.SetTyped(null, shift: false);
        Assert.False(keyboard.IsPressed(CpcKey.A));
        Assert.False(keyboard.IsPressed(CpcKey.Shift));
    }

    [Fact]
    public void Typing_holds_each_key_then_releases_it()
    {
        var keyboard = new Keyboard();
        var typing = new TypingQueue();
        Assert.Equal("~", typing.Enqueue("aa~"));

        var seen = new List<bool>();
        while (typing.IsTyping)
        {
            typing.NextFrame(keyboard);
            seen.Add(keyboard.IsPressed(CpcKey.A));
        }

        // Held for 2 frames, released for 2, twice; the last release is the final frames.
        Assert.Equal([true, true, false, false, true, true, false, false], seen);
    }
}
