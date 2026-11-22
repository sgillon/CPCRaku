namespace CPCRaku.Core.Input;

/// <summary>
/// Types text on the CPC keyboard, a key at a time, for scripted runs (and
/// later, autostart commands). Each key is held for <see cref="HoldFrames"/>
/// frames and then released for <see cref="GapFrames"/>, so the firmware's
/// keyboard scan (every 1/50 s) sees every press and every release, even of
/// the same key twice.
/// </summary>
public sealed class TypingQueue
{
    public const int HoldFrames = 2, GapFrames = 2;

    private readonly Queue<(CpcKey Key, bool Shift)> _pending = new();
    private int _framesLeft;
    private bool _holding;

    /// <summary>True until the last key has been typed and released.</summary>
    public bool IsTyping => _pending.Count > 0 || _holding || _framesLeft > 1;

    /// <summary>
    /// Queues text to type. A newline (or <c>\r</c>) is RETURN. Characters the
    /// CPC keyboard can't type are skipped, and returned so they can be reported.
    /// </summary>
    public string Enqueue(string text)
    {
        var skipped = new System.Text.StringBuilder();
        foreach (char c in text.Replace("\r\n", "\n"))
        {
            if (KeyboardLayout.TryGetKey(c, out var key, out bool shift)) _pending.Enqueue((key, shift));
            else skipped.Append(c);
        }
        return skipped.ToString();
    }

    /// <summary>Called at the start of each frame: sets the keyboard's typed key for the frame.</summary>
    public void NextFrame(Keyboard keyboard)
    {
        if (_framesLeft > 0 && --_framesLeft > 0) return;

        if (_holding)
        {
            keyboard.SetTyped(null, false);
            _holding = false;
            _framesLeft = GapFrames;
        }
        else if (_pending.TryDequeue(out var next))
        {
            keyboard.SetTyped(next.Key, next.Shift);
            _holding = true;
            _framesLeft = HoldFrames;
        }
    }
}
