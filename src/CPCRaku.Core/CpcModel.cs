namespace CPCRaku.Core;

/// <summary>The machines CPCRaku emulates.</summary>
public enum CpcModel
{
    /// <summary>CPC 6128: 128K, OS 3.0, BASIC 1.1, AMSDOS and a disk drive built in.</summary>
    Cpc6128,

    /// <summary>CPC 464: 64K, OS 1.0, BASIC 1.0 and a tape deck.</summary>
    Cpc464,

    /// <summary>
    /// CPC 464 with the DDI-1 disk interface: the 464 plus AMSDOS (the 6128's
    /// ROM) and a disk drive. As on the 6128, the disk is the default store and
    /// <c>|TAPE</c> changes to the tape.
    /// </summary>
    Cpc464Ddi1,
}

/// <summary>What each <see cref="CpcModel"/> has.</summary>
public static class CpcModels
{
    /// <summary>True for a machine with a disk drive and AMSDOS.</summary>
    public static bool HasDiskDrive(this CpcModel model) => model != CpcModel.Cpc464;

    /// <summary>The 16K RAM banks: 8 on the 6128, 4 on the 464.</summary>
    public static int RamBanks(this CpcModel model) => model == CpcModel.Cpc6128 ? 8 : 4;

    /// <summary>The name shown to the player.</summary>
    public static string DisplayName(this CpcModel model) => model switch
    {
        CpcModel.Cpc464 => "464",
        CpcModel.Cpc464Ddi1 => "464 + DDI-1",
        _ => "6128",
    };
}
