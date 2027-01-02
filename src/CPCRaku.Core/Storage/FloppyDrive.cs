using CPCRaku.Core.Media;

namespace CPCRaku.Core.Storage;

/// <summary>
/// A 3" drive: the disk in it, where its head is, and where the disk has
/// turned to (which sector comes under the head next).
/// </summary>
public sealed class FloppyDrive
{
    /// <summary>The highest cylinder the head can reach.</summary>
    public const int LastCylinder = 82;

    private int _rotation;

    public DskImage? Disk { get; private set; }

    /// <summary>The cylinder the head is over.</summary>
    public int Cylinder { get; private set; }

    /// <summary>Set by the CPC's motor control (one line for both drives).</summary>
    public bool MotorOn { get; set; }

    public bool Ready => Disk is not null && MotorOn;

    public void Insert(DskImage disk)
    {
        Disk = disk;
        _rotation = 0;
    }

    public void Eject() => Disk = null;

    /// <summary>Moves the head to a cylinder (at once: seek time isn't modelled).</summary>
    public void SeekTo(int target) => Cylinder = Math.Clamp(target, 0, LastCylinder);

    /// <summary>
    /// The track under the head. The CPC's drives have one head, so a
    /// single-sided image always reads side 0; a double-sided image (from a
    /// double-sided drive) offers the side asked for.
    /// </summary>
    public DskTrack CurrentTrack(int head) =>
        Disk is null ? DskTrack.Unformatted(Cylinder, 0) : Disk.Track(Cylinder, Disk.Sides > 1 ? head & 1 : 0);

    /// <summary>The index, in the current track, of the sector coming under the head next.</summary>
    public int NextSectorIndex(DskTrack track) => track.Sectors.Count == 0 ? 0 : _rotation % track.Sectors.Count;

    /// <summary>The head's place and the motor (the disk in it is the machine's to keep).</summary>
    internal void SaveState(State.StateWriter w)
    {
        w.Write(_rotation);
        w.Write(Cylinder);
        w.Write(MotorOn);
    }

    internal void LoadState(State.StateReader r, DskImage? disk)
    {
        Disk = disk;
        _rotation = r.ReadInt(0, int.MaxValue);
        Cylinder = r.ReadInt(0, LastCylinder);
        MotorOn = r.ReadBoolean();
    }

    /// <summary>Records that the sector at <paramref name="index"/> has just passed under the head.</summary>
    public void Passed(DskTrack track, int index) =>
        _rotation = track.Sectors.Count == 0 ? 0 : (index + 1) % track.Sectors.Count;
}
