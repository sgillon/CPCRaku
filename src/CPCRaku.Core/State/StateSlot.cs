using CPCRaku.Core.Video;

namespace CPCRaku.Core.State;

/// <summary>
/// A place to keep a save state: <c>&lt;name&gt;.state</c> in a folder, with
/// <c>&lt;name&gt;.png</c>, the picture when it was saved (for choosing
/// between states later).
/// </summary>
/// <param name="folder">The game's states folder (<c>saves\&lt;game&gt;\states</c>); made when first saved to.</param>
/// <param name="name">The slot's name: <c>quick</c> for F5 and F6.</param>
public sealed class StateSlot(string folder, string name = "quick")
{
    public string Folder { get; } = folder;

    public string Name { get; } = name;

    public string StatePath => Path.Combine(Folder, Name + ".state");

    public string PicturePath => Path.Combine(Folder, Name + ".png");

    /// <summary>True if something has been saved here.</summary>
    public bool Exists => File.Exists(StatePath);

    /// <summary>
    /// Saves the machine's state here, replacing what was. The old state
    /// stays until the new one is wholly written, so a failure part way
    /// leaves it as it was.
    /// </summary>
    /// <exception cref="IOException">The folder can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written.</exception>
    public void Save(CpcMachine machine)
    {
        var state = MachineState.Save(machine);
        Directory.CreateDirectory(Folder);
        string temporary = StatePath + ".new";
        File.WriteAllBytes(temporary, state);
        File.Move(temporary, StatePath, overwrite: true);
        PngWriter.Write(PicturePath, machine.Picture, scaleY: 2);
    }

    /// <summary>The state saved here.</summary>
    /// <exception cref="IOException">It can't be read (or there isn't one).</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be read.</exception>
    public byte[] Read() => File.ReadAllBytes(StatePath);
}
