using System.Text;

namespace CPCRaku.Core.State;

/// <summary>
/// Writes one section of a save state: plain values, in an order the
/// matching <see cref="StateReader"/> reads them back in.
/// </summary>
internal sealed class StateWriter(Stream stream) : BinaryWriter(stream, Encoding.UTF8, leaveOpen: true)
{
    /// <summary>A block of bytes, with its length first.</summary>
    public void WriteBlock(ReadOnlySpan<byte> bytes)
    {
        Write(bytes.Length);
        Write(bytes);
    }

    /// <summary>A string that may be null.</summary>
    public void WriteOptional(string? text)
    {
        Write(text is not null);
        if (text is not null) Write(text);
    }

    public void WriteAll(ReadOnlySpan<int> values)
    {
        Write(values.Length);
        foreach (int value in values) Write(value);
    }

    public void WriteAll(ReadOnlySpan<bool> values)
    {
        Write(values.Length);
        foreach (bool value in values) Write(value);
    }

    public void WriteAll(ReadOnlySpan<uint> values)
    {
        Write(values.Length);
        foreach (uint value in values) Write(value);
    }
}

/// <summary>Reads back what a <see cref="StateWriter"/> wrote.</summary>
/// <remarks>A state that ends early, or holds sizes that don't fit, is an <see cref="InvalidDataException"/>.</remarks>
internal sealed class StateReader(Stream stream) : BinaryReader(stream, Encoding.UTF8, leaveOpen: true)
{
    public byte[] ReadBlock()
    {
        int length = ReadInt32();
        if (length < 0 || length > BaseStream.Length - BaseStream.Position) throw Damaged();
        return ReadBytes(length);
    }

    /// <summary>A block that must be exactly as long as the destination (a RAM bank, say).</summary>
    public void ReadBlockInto(Span<byte> destination)
    {
        var block = ReadBlock();
        if (block.Length != destination.Length) throw Damaged();
        block.CopyTo(destination);
    }

    public string? ReadOptional() => ReadBoolean() ? ReadString() : null;

    public void ReadAllInto(Span<int> destination)
    {
        Check(ReadInt32(), destination.Length);
        for (int i = 0; i < destination.Length; i++) destination[i] = ReadInt32();
    }

    public void ReadAllInto(Span<bool> destination)
    {
        Check(ReadInt32(), destination.Length);
        for (int i = 0; i < destination.Length; i++) destination[i] = ReadBoolean();
    }

    public void ReadAllInto(Span<uint> destination)
    {
        Check(ReadInt32(), destination.Length);
        for (int i = 0; i < destination.Length; i++) destination[i] = ReadUInt32();
    }

    /// <summary>A count or index read from the state, checked against what it may be.</summary>
    public int ReadInt(int min, int max)
    {
        int value = ReadInt32();
        if (value < min || value > max) throw Damaged();
        return value;
    }

    public static InvalidDataException Damaged() => new("The save state is damaged.");

    private static void Check(int length, int expected)
    {
        if (length != expected) throw Damaged();
    }
}
