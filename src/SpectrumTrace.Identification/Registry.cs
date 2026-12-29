namespace SpectrumTrace.Identification;

/// <summary>The public lists that say who is behind a number.</summary>
public enum RegistryKind {
    /// <summary>IEEE address blocks of 24 bits.</summary>
    IeeeMaL,

    /// <summary>IEEE address blocks of 28 bits.</summary>
    IeeeMaM,

    /// <summary>IEEE address blocks of 36 bits.</summary>
    IeeeMaS,

    /// <summary>Bluetooth company identifiers.</summary>
    BtCompany,

    /// <summary>Older IEEE address blocks of 36 bits, called IAB.</summary>
    IeeeIab,

    /// <summary>
    /// Short Bluetooth service numbers. Behind a number is either the name of a standard service or the company or
    /// organization it was assigned to.
    /// </summary>
    BtService,

    /// <summary>
    /// IEEE company IDs of 24 bits, called CID. They aren't address blocks, but software can begin an address with one.
    /// </summary>
    IeeeCid,

    /// <summary>What a Bluetooth LE device can say it looks like, such as a watch.</summary>
    BtAppearance,

    /// <summary>What a Bluetooth Classic device can say it is, such as headphones.</summary>
    BtClass,
}

/// <param name="Entries">
/// Names by address prefix in uppercase hex, by company identifier or appearance in decimal, or by service number as four
/// uppercase hex digits. Those of <see cref="RegistryKind.BtClass"/> are by mask and value, as in <c>001F00:000400</c>: a
/// name applies when the bits under the mask have the value.
/// </param>
public sealed record Registry(RegistryKind Kind, IReadOnlyDictionary<string, string> Entries);
