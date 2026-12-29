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
}

/// <param name="Entries">Names by address prefix in uppercase hex, by company identifier in decimal, or by service number as four uppercase hex digits.</param>
public sealed record Registry(RegistryKind Kind, IReadOnlyDictionary<string, string> Entries);
