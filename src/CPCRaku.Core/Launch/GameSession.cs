using CPCRaku.Core.Video;

namespace CPCRaku.Core.Launch;

/// <summary>
/// The running machine and its autostart, and what to tell the player. When
/// software on a 464 is sure to need a 6128 (see <see cref="ModelCheck"/>),
/// the session starts it again on a 6128; when it only might, it shows a
/// notice saying so.
/// </summary>
/// <param name="start">Builds a machine of the given model, with the media in, and its autostart.</param>
public sealed class GameSession(Func<CpcModel, (CpcMachine Machine, AutoStarter? AutoStart)> start)
{
    /// <summary>How long a notice stays on the screen: 10 seconds of the CPC's time, and in a window, of the player's.</summary>
    public const int NoticeFrames = 500, NoticeMilliseconds = 10_000;

    private string? _needs6128;
    private long _noticeUntilFrame, _noticeUntilTicks;

    /// <summary>Where to report what happens (the console, in the app).</summary>
    public Action<string>? Log { get; init; }

    public CpcMachine Machine { get; private set; } = null!;
    public AutoStarter? AutoStart { get; private set; }

    /// <summary>
    /// True in a window: notices also stay for <see cref="NoticeMilliseconds"/>
    /// of real time, as the CPC's time races while a tape loads.
    /// </summary>
    public bool RealTime { get; init; }

    /// <summary>The message for the player, while it's showing, or null.</summary>
    public string? Notice =>
        Machine.Frame < _noticeUntilFrame || (RealTime && Environment.TickCount64 < _noticeUntilTicks) ? _notice : null;
    private string? _notice;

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
        try
        {
            Use(start(CpcModel.Cpc6128));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            Log?.Invoke($"Can't start the 6128 for it: {ex.Message}");
            return false;
        }
        Log?.Invoke($"[frame {frame}] This software needs a 6128: {reason}. Started again on the 6128.");
        Show("This game needs a CPC 6128, so it has been started again on one.");
        return true;
    }

    private void Use((CpcMachine Machine, AutoStarter? AutoStart) started)
    {
        (Machine, AutoStart) = started;
        var machine = Machine;
        machine.ModelCheck.Found += reason =>
        {
            if (!machine.ModelCheck.OnlyAHint)
            {
                _needs6128 = reason;
                return;
            }
            Log?.Invoke($"[frame {machine.Frame}] This software may need a 6128: {reason}.");
            Show("This game may need a CPC 6128: it tried to use the 6128's extra memory. " +
                 "If it doesn't work, run it on the 6128, the default model.");
        };
    }

    private void Show(string text)
    {
        _notice = text;
        _noticeUntilFrame = Machine.Frame + NoticeFrames;
        _noticeUntilTicks = Environment.TickCount64 + NoticeMilliseconds;
    }

    /// <summary>The picture to show: the machine's, with the notice over it while there is one.</summary>
    public FrameBuffer Picture(FrameBuffer picture, FrameBuffer scratch)
    {
        if (Notice is not { } text) return picture;
        picture.Pixels.CopyTo(scratch.Pixels, 0);
        Video.Notice.Draw(scratch, Machine.Memory.LowerRom, text);
        return scratch;
    }
}
