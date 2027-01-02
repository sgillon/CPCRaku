using CPCRaku.Core.Memory;
using Z80Core;

namespace CPCRaku.Core;

/// <summary>
/// Notices software on a 464 (with or without the DDI-1) that seems to want
/// a 6128, so the player can be told why it fails.
/// </summary>
/// <remarks>
/// <para>Two signs:</para>
/// <list type="bullet">
/// <item>A call from RAM to a firmware entry only the 664 and 6128 have
/// (&amp;BD3D to &amp;BD5B). On a 464 those addresses are the maths
/// routines, so the call goes to the wrong code: Pirates crashes this way.
/// Calls from BASIC's ROM are BASIC 1.0 using the maths, and don't count.
/// This sign is reliable.</item>
/// <item>Choosing one of the 6128's RAM configurations, which a 64K machine
/// ignores. This is only a hint: Gauntlet does it and then says "128K only",
/// but other software may just be checking for the extra memory.</item>
/// </list>
/// <para>Each is reported once; a firmware call replaces a hint.</para>
/// </remarks>
public sealed class ModelCheck(CpcMemory memory, bool active)
{
    /// <summary>The 664/6128 firmware entries that are maths routines on a 464.</summary>
    public const ushort FirstNewEntry = 0xBD3D, LastNewEntry = 0xBD5B;

    private static readonly string[] NewEntryNames =
    [
        "KM FLUSH", "TXT ASK STATE", "GRA DEFAULT", "GRA SET BACK", "GRA SET FIRST", "GRA SET LINE MASK",
        "GRA FROM USER", "GRA FILL", "SCR SET POSITION", "MC PRINT TRANSLATION", "KL BANK SWITCH",
    ];

    /// <summary>Why the software seems to need a 6128, or null if nothing has suggested it.</summary>
    public string? Reason { get; private set; }

    /// <summary>True when <see cref="Reason"/> is only a hint (the extra memory), not a firmware call.</summary>
    public bool OnlyAHint { get; private set; }

    /// <summary>Called with <see cref="Reason"/> when a sign appears (at most twice: a hint, then a firmware call).</summary>
    public event Action<string>? Found;

    /// <summary>Checks the instruction about to run. Cheap: one range check, almost always false.</summary>
    internal void BeforeInstruction(Z80Cpu cpu)
    {
        ushort pc = cpu.PC;
        if (pc is < FirstNewEntry or > LastNewEntry || !active || Reason is not null && !OnlyAHint) return;
        if ((pc - FirstNewEntry) % 3 != 0) return;
        int caller = memory.Read(cpu.SP) | memory.Read((ushort)(cpu.SP + 1)) << 8;
        bool fromRom = (caller >= 0xC000 && memory.UpperRomEnabled) || (caller < 0x4000 && memory.LowerRomEnabled);
        if (fromRom) return;
        Report($"it called {NewEntryNames[(pc - FirstNewEntry) / 3]} (&{pc:X4}), a firmware routine only the 664 and 6128 have", hint: false);
    }

    /// <summary>The software chose a RAM configuration the 64K machine doesn't have.</summary>
    internal void ExtraMemorySelected()
    {
        if (active && Reason is null) Report("it switched in the 6128's extra 64K of memory", hint: true);
    }

    internal void Reset()
    {
        Reason = null;
        OnlyAHint = false;
    }

    internal void SaveState(State.StateWriter w)
    {
        w.WriteOptional(Reason);
        w.Write(OnlyAHint);
    }

    internal void LoadState(State.StateReader r)
    {
        Reason = r.ReadOptional();
        OnlyAHint = r.ReadBoolean();
    }

    private void Report(string reason, bool hint)
    {
        Reason = reason;
        OnlyAHint = hint;
        Found?.Invoke(reason);
    }
}
