using CPCRaku.Core.Files;
using CPCRaku.Core.State;
using CPCRaku.Core.Video;

namespace CPCRaku.Core.Launch;

/// <summary>
/// The running machine and its autostart, and what to tell the player: the
/// disk and tape lights, notices, and (with <see cref="Verbose"/>) status
/// lines. When software on a 464 is sure to need a 6128 (see
/// <see cref="ModelCheck"/>), the session starts it again on a 6128; when it
/// only might, it shows a notice saying so.
/// </summary>
/// <remarks>
/// Times are milliseconds of the CPC's time, or in a window
/// (<see cref="RealTime"/>) of the player's, as the CPC's time races while a
/// tape loads or the software starts.
/// </remarks>
/// <param name="start">Builds a machine of the given model, with the media in, and its autostart.</param>
public sealed class GameSession(Func<CpcModel, (CpcMachine Machine, AutoStarter? AutoStart)> start)
{
    /// <summary>How long a notice stays on the screen.</summary>
    public const int NoticeMilliseconds = 10_000;

    /// <summary>How long a status line stays.</summary>
    public const int StatusMilliseconds = 4_000;

    /// <summary>Status lines shown at once, at most.</summary>
    public const int StatusLinesShown = 4;

    /// <summary>A light stays lit this long after the disk or tape is used, so even an instant load shows.</summary>
    public const int LitMilliseconds = 300;

    /// <summary>A light stays on the screen this long after the disk or tape is used.</summary>
    public const int LightShownMilliseconds = 2_000;

    /// <summary>A light stays on the screen this long after the disk or tape changes, to show which is in.</summary>
    public const int ChangeShownMilliseconds = 4_000;

    private string? _needs6128;
    private long _timeBefore;   // microseconds run by machines before this one
    private string? _notice;
    private long _noticeUntil;
    private readonly List<(string Text, long Until)> _status = [];
    private long _diskCount, _tapeCount;
    private long _diskUsedAt = long.MinValue / 2, _tapeUsedAt = long.MinValue / 2;
    private long _diskChangedUntil, _tapeChangedUntil;

    /// <summary>Where to report what happens (the console, in the app).</summary>
    public Action<string>? Log { get; init; }

    public CpcMachine Machine { get; private set; } = null!;
    public AutoStarter? AutoStart { get; private set; }

    /// <summary>True in a window: times are the player's, not the CPC's.</summary>
    public bool RealTime { get; init; }

    /// <summary>Show status lines for what happens (disks and tapes going in, files loading and saving).</summary>
    public bool Verbose { get; init; }

    /// <summary>Set while the front end has paused the machine: the picture says so.</summary>
    public bool Paused { get; set; }

    /// <summary>Now, in milliseconds.</summary>
    private long Now => RealTime ? Environment.TickCount64 : (_timeBefore + Machine.Microseconds) / 1000;

    /// <summary>The message for the player, while it's showing, or null.</summary>
    public string? Notice => Now < _noticeUntil ? _notice : null;

    /// <summary>The status lines showing, oldest first.</summary>
    public IReadOnlyList<string> StatusLines
    {
        get
        {
            long now = Now;
            _status.RemoveAll(s => s.Until <= now);
            return _status.Select(s => s.Text).ToList();
        }
    }

    /// <summary>The disk and tape lights showing (updated by <see cref="Update"/>).</summary>
    public IReadOnlyList<ActivityLight> Lights { get; private set; } = [];

    /// <summary>Builds the first machine.</summary>
    public GameSession Begin(CpcModel model)
    {
        Use(start(model));
        return this;
    }

    /// <summary>
    /// Starts the software again on a 6128 if the machine found it needs one.
    /// True if the machine was replaced: callers must pick up the new
    /// <see cref="Machine"/> and <see cref="AutoStart"/>.
    /// </summary>
    public bool RestartIfNeeded()
    {
        if (_needs6128 is null) return false;
        string reason = _needs6128;
        _needs6128 = null;
        long frame = Machine.Frame;
        if (!TryUse(CpcModel.Cpc6128)) return false;
        Log?.Invoke($"[frame {frame}] This software needs a 6128: {reason}. Started again on the 6128.");
        Tell("This game needs a CPC 6128, so it has been started again on one.");
        return true;
    }

    /// <summary>
    /// Starts the software again from the beginning, on the same model, as
    /// switching off and on would (the reset key). Disks keep what was
    /// written to them. Callers must pick up the new <see cref="Machine"/>
    /// and <see cref="AutoStart"/>.
    /// </summary>
    public bool Restart()
    {
        long frame = Machine.Frame;
        if (!TryUse(Machine.Model)) return false;
        Log?.Invoke($"[frame {frame}] Started again (reset).");
        Status("Started again", always: true);
        return true;
    }

    /// <summary>
    /// Carries on from a save state: on this machine, or on a new one if the
    /// state is for another model. The autostart is over (the state carries
    /// on from wherever it was). Callers must pick up the new
    /// <see cref="Machine"/> and <see cref="AutoStart"/>.
    /// </summary>
    /// <param name="error">Why the state couldn't be loaded, for the player.</param>
    /// <returns>True if it was loaded.</returns>
    public bool TryLoadState(byte[] state, out string error)
    {
        try
        {
            var info = MachineState.ReadInfo(state);
            MachineState.CheckFits(Machine, info, anyModel: true);
            long frame = Machine.Frame;
            if (info.Model != Machine.Model && !TryUse(info.Model))
            {
                error = $"CPCRaku couldn't start the CPC {info.Model.DisplayName()} the save state is for.";
                return false;
            }
            MachineState.Load(Machine, state);
            AutoStart = null;
            _needs6128 = null;
            _diskCount = _tapeCount = -1;   // no lights for what the state did before
            Log?.Invoke($"[frame {frame}] Loaded a save state from {info.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}: " +
                        $"the CPC {info.Model.DisplayName()} carries on from its frame {info.Frame}.");
            error = "";
            return true;
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
            Log?.Invoke($"[frame {Machine.Frame}] Couldn't load the save state: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// F5: saves the machine's state in the slot, replacing what was there.
    /// Not while the software is still starting, behind the black screen.
    /// </summary>
    /// <returns>True if it was saved.</returns>
    public bool SaveState(StateSlot slot)
    {
        if (AutoStart?.Hidden == true)
        {
            Status("The game is still starting: save once it's going", always: true);
            return false;
        }
        try
        {
            slot.Save(Machine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke($"[frame {Machine.Frame}] Couldn't save the state as {slot.StatePath}: {ex.Message}");
            Tell($"The game couldn't be saved: {ex.Message}");
            return false;
        }
        Log?.Invoke($"[frame {Machine.Frame}] Saved the state as {slot.StatePath}.");
        Status("Saved: F6 carries on from here", always: true);
        return true;
    }

    /// <summary>
    /// F6: carries on from the state in the slot (see <see cref="TryLoadState"/>).
    /// Callers must pick up the new <see cref="Machine"/> and <see cref="AutoStart"/>.
    /// </summary>
    /// <param name="loaded">The status line once it's loaded.</param>
    /// <returns>True if it was loaded.</returns>
    public bool LoadState(StateSlot slot, string loaded = "Loaded the saved game")
    {
        if (!slot.Exists)
        {
            Status("Nothing saved yet: F5 saves", always: true);
            return false;
        }
        byte[] state;
        try
        {
            state = slot.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke($"[frame {Machine.Frame}] Couldn't read the state {slot.StatePath}: {ex.Message}");
            Tell($"The saved game couldn't be read: {ex.Message}");
            return false;
        }
        if (!TryLoadState(state, out string error))
        {
            Tell($"The saved game couldn't be loaded. {error}");
            return false;
        }
        Paused = false;
        _resumeOffer = null;
        Status(loaded, always: true);
        return true;
    }

    // ---- Carrying on after quitting ----------------------------------------

    /// <summary>How long the offer to carry on where the player left off stays up.</summary>
    public const int ResumeOfferMilliseconds = 5_000;

    private const string ResumedText = "Carrying on where you left off";

    private StateSlot? _resumeOffer;
    private long _resumeOfferUntil;

    /// <summary>True while the offer to carry on is showing: F6 (or Start) takes it up with <see cref="AcceptResume"/>.</summary>
    public bool ResumeOffered => _resumeOffer is not null && Now < _resumeOfferUntil;

    /// <summary>The whole seconds left to take up the offer to carry on, counting down to 1; 0 once it's gone.</summary>
    public int ResumeOfferSecondsLeft => ResumeOffered ? (int)((_resumeOfferUntil - Now + 999) / 1000) : 0;

    /// <summary>The offer to carry on, with its countdown, as the picture shows it; null while there isn't one.</summary>
    public string? ResumeOfferText => ResumeOfferSecondsLeft is > 0 and var left
        ? $"Carry on where you left off? {left}\nF6 (or Start on a pad): yes"
        : null;

    /// <summary>
    /// At the start, offers to carry on from the state saved when the player
    /// last quit (see <see cref="SaveOnQuit"/>), for <see cref="ResumeOfferMilliseconds"/>,
    /// while the game starts afresh behind it. Only if there is one, and it's
    /// for these disks or tapes.
    /// </summary>
    /// <returns>True if it's offered.</returns>
    public bool OfferResume(StateSlot slot)
    {
        if (!CanResume(slot)) return false;
        _resumeOffer = slot;
        _resumeOfferUntil = Now + ResumeOfferMilliseconds;
        Log?.Invoke($"[frame {Machine.Frame}] Offered to carry on where the player left off.");
        return true;
    }

    /// <summary>
    /// F6 (or Start) while the offer is showing: carries on from it. Callers
    /// must pick up the new <see cref="Machine"/> and <see cref="AutoStart"/>.
    /// </summary>
    /// <returns>True if it was loaded.</returns>
    public bool AcceptResume()
    {
        if (!ResumeOffered) return false;
        var slot = _resumeOffer!;
        _resumeOffer = null;
        return LoadState(slot, ResumedText);
    }

    /// <summary>
    /// At the start, carries on where the player left off without asking
    /// (<c>--resume</c>), if the state is for these disks or tapes; otherwise
    /// the game starts afresh. Callers must pick up the new <see cref="Machine"/>
    /// and <see cref="AutoStart"/>.
    /// </summary>
    /// <returns>True if it was loaded.</returns>
    public bool Resume(StateSlot slot) => CanResume(slot) && LoadState(slot, ResumedText);

    /// <summary>
    /// On quitting: saves the machine's state, to carry on from next time.
    /// Not while the software is still starting, nor while the offer to carry
    /// on is still showing, so a quick look doesn't lose where the player
    /// had got to: the last state stays.
    /// </summary>
    /// <returns>True if it was saved.</returns>
    public bool SaveOnQuit(StateSlot slot)
    {
        if (AutoStart?.Hidden == true || ResumeOffered)
        {
            Log?.Invoke($"[frame {Machine.Frame}] Not saved on quitting: {(ResumeOffered ? "the offer to carry on was still showing" : "the software was still starting")}.");
            return false;
        }
        try
        {
            slot.Save(Machine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke($"[frame {Machine.Frame}] Couldn't save the state on quitting, as {slot.StatePath}: {ex.Message}");
            return false;
        }
        Log?.Invoke($"[frame {Machine.Frame}] Saved the state on quitting, as {slot.StatePath}: next time carries on from here.");
        return true;
    }

    /// <summary>True if the slot holds a state for this machine's disks and tapes (any model).</summary>
    private bool CanResume(StateSlot slot)
    {
        if (!slot.Exists) return false;
        try
        {
            MachineState.CheckFits(Machine, MachineState.ReadInfo(slot.Read()), anyModel: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log?.Invoke($"[frame {Machine.Frame}] Not carrying on where the player left off: {ex.Message}");
            return false;
        }
    }

    private bool TryUse(CpcModel model)
    {
        try
        {
            Use(start(model));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            Log?.Invoke($"Can't start the {model.DisplayName()}: {ex.Message}");
            return false;
        }
    }

    private void Use((CpcMachine Machine, AutoStarter? AutoStart) started)
    {
        if (Machine is not null) _timeBefore += Machine.Microseconds;
        (Machine, AutoStart) = started;
        Paused = false;
        _diskCount = _tapeCount = -1;
        _diskUsedAt = _tapeUsedAt = long.MinValue / 2;
        var machine = Machine;

        machine.ModelCheck.Found += reason =>
        {
            if (!machine.ModelCheck.OnlyAHint)
            {
                _needs6128 = reason;
                return;
            }
            Log?.Invoke($"[frame {machine.Frame}] This software may need a 6128: {reason}.");
            Tell("This game may need a CPC 6128: it tried to use the 6128's extra memory. " +
                 "If it doesn't work, run it on the 6128, the default model.");
        };

        if (machine.Files is { } files)
        {
            var store = files.Store;
            store.CurrentDiskChanged += disk =>
            {
                _diskChangedUntil = Now + ChangeShownMilliseconds;
                if (!_changingByHand) Status($"Disk {disk + 1} in drive A: {store.Disks[disk].Name}");
            };
            files.FileEvent += e =>
            {
                switch (e.Kind)
                {
                    case FileEventKind.Opened:
                        Status($"Loading {e.Name}");
                        break;
                    case FileEventKind.Missing:
                        Log?.Invoke($"[frame {machine.Frame}] The software asked for {e.Name}, which isn't on any of the disks.");
                        Status($"{e.Name} isn't on any of the disks");
                        break;
                    case FileEventKind.Saved:
                        Status($"Saved {e.Name}");
                        break;
                    case FileEventKind.SaveFailed:
                        Tell($"{e.Name} couldn't be saved: {e.Detail}");
                        break;
                }
            };
        }

        machine.TapeChanged += tape =>
        {
            _tapeChangedUntil = Now + ChangeShownMilliseconds;
            if (!_changingByHand) Status($"Tape {tape + 1} in: {machine.Tapes[tape].Name}");
        };
        machine.Cassette.FileFound += name => Status($"Loading {name} from the tape");
        machine.TapesRanOut += () =>
        {
            Log?.Invoke($"[frame {machine.Frame}] The tape ran out while the software was still reading it.");
            Tell(machine.Tapes.Count == 1
                ? "The tape has run out, but the game still seems to be loading. It may need the tape's other side: " +
                  "put both sides in a zip or a playlist."
                : "The tape has run out, but the game still seems to be loading. It may need another tape, " +
                  "or a tape image may be incomplete.");
        };

        machine.TapeWriteLost += () =>
        {
            Log?.Invoke($"[frame {machine.Frame}] The software is writing to tape itself, so what it writes can't be kept.");
            Tell(machine.InstantTape
                ? "This game saves to tape in its own way, so CPCRaku can't keep the save."
                : "Saves to tape aren't kept with --traps=off.");
        };

        if (AutoStart?.Notice is { } notice) Tell(notice);
    }

    private bool _changingByHand;

    /// <summary>
    /// The player changing disks or tapes (Page Down for the next, Page Up
    /// for the one before), for games whose changes CPCRaku can't see. With
    /// several game disks, it changes the disk in drive A (the save disk is
    /// left out, as the game asks for that); otherwise, with several tapes or
    /// sides, the tape. It stops at the first and last, and says so.
    /// </summary>
    /// <param name="step">+1 for the next, -1 for the one before.</param>
    /// <returns>True if something changed.</returns>
    public bool ChangeMedia(int step)
    {
        var machine = Machine;
        string? text = null;
        bool changed = false;
        _changingByHand = true;
        try
        {
            if (machine.Files?.Store is { GameDisks: > 1 } store)
            {
                int current = store.SaveDiskIn ? store.GameDisks : store.CurrentDisk;
                int target = current + step;
                if (target < 0) text = "Disk 1 is the first disk";
                else if (target >= store.GameDisks) text = $"Disk {store.GameDisks} is the last disk";
                else
                {
                    store.ChangeDiskByHand(target);
                    text = $"Disk {target + 1} of {store.GameDisks} in drive A";
                    changed = true;
                }
            }
            else if (machine.Tapes.Count > 1)
            {
                int target = machine.CurrentTape + step;
                if (target < 0) text = "Tape 1 is the first tape";
                else if (target >= machine.Tapes.Count) text = $"Tape {machine.Tapes.Count} is the last tape";
                else
                {
                    machine.ChangeTape(target);
                    Log?.Invoke($"[frame {machine.Frame}] Tape {target + 1} ({machine.Tapes[target].Name}) is now in: the player put it in.");
                    text = $"Tape {target + 1} of {machine.Tapes.Count} in, rewound";
                    changed = true;
                }
            }
            else text = "There's only one disk or tape to use";
        }
        finally
        {
            _changingByHand = false;
        }
        Status(text, always: true);
        return changed;
    }

    /// <summary>Shows a notice for the player, in a box along the bottom, for <see cref="NoticeMilliseconds"/>.</summary>
    public void Tell(string text)
    {
        _notice = text;
        _noticeUntil = Now + NoticeMilliseconds;
    }

    /// <summary>
    /// Shows a status line for <see cref="StatusMilliseconds"/>: only when
    /// <see cref="Verbose"/>, unless <paramref name="always"/> (for what the
    /// player asked for, such as a screenshot).
    /// </summary>
    public void Status(string text, bool always = false)
    {
        if (!Verbose && !always) return;
        _status.Add((text, Now + StatusMilliseconds));
        if (_status.Count > StatusLinesShown) _status.RemoveAt(0);
    }

    /// <summary>
    /// Notes disk and tape use since the last call, and works out the lights.
    /// The first call for each machine only takes note of where things stand,
    /// so call it often (the window does, for every picture it shows).
    /// </summary>
    public void Update()
    {
        long now = Now;
        var machine = Machine;
        long disk = (machine.Fdc?.CommandsExecuted ?? 0) + (machine.Files?.CallsAnswered ?? 0);
        if (disk != _diskCount)
        {
            if (_diskCount >= 0) _diskUsedAt = now;
            _diskCount = disk;
        }
        long tape = machine.Cassette.RecordsServed;
        bool playing = machine.Tape.Moving && !machine.Tape.AtEnd;
        if (tape != _tapeCount || playing)
        {
            if (_tapeCount >= 0 || playing) _tapeUsedAt = now;
            _tapeCount = tape;
        }

        var lights = new List<ActivityLight>(2);
        if (machine.Fdc?.Drives[0].Disk is not null && (now - _diskUsedAt < LightShownMilliseconds || now < _diskChangedUntil))
            lights.Add(new ActivityLight(DiskLabel(machine), now - _diskUsedAt < LitMilliseconds, Overlay.DiskColour));
        if (machine.Tapes.Count > 0 && (now - _tapeUsedAt < LightShownMilliseconds || now < _tapeChangedUntil))
            lights.Add(new ActivityLight(machine.Tapes.Count > 1 ? $"Tape {machine.CurrentTape + 1}/{machine.Tapes.Count}" : "Tape",
                now - _tapeUsedAt < LitMilliseconds, Overlay.TapeColour));
        Lights = lights;
    }

    private static string DiskLabel(CpcMachine machine) => machine.Files?.Store switch
    {
        { SaveDiskIn: true } => "Save disk",
        { GameDisks: > 1 } store => $"Disk {store.CurrentDisk + 1}/{store.GameDisks}",
        _ => "Disk",
    };

    /// <summary>The picture to show: the machine's, with the lights, status lines, notice, and pause or offer to carry on over it.</summary>
    public FrameBuffer Picture(FrameBuffer picture, FrameBuffer scratch)
    {
        Update();
        var status = StatusLines;
        string? notice = Notice;
        string? offer = ResumeOfferText;
        if (Lights.Count == 0 && status.Count == 0 && notice is null && !Paused && offer is null) return picture;

        picture.Pixels.CopyTo(scratch.Pixels, 0);
        var font = Machine.Memory.LowerRom;
        if (status.Count > 0) Overlay.DrawStatus(scratch, font, status);
        if (Lights.Count > 0) Overlay.DrawLights(scratch, font, Lights);
        if (notice is not null) Video.Notice.Draw(scratch, font, notice);
        if (Paused) Video.Notice.DrawCentred(scratch, font, "Paused: F9 to carry on");
        else if (offer is not null) Video.Notice.DrawCentred(scratch, font, offer);
        return scratch;
    }
}
