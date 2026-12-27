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
}

/// <param name="Entries">Names by address prefix in uppercase hex, or by company identifier in decimal.</param>
public sealed record Registry(RegistryKind Kind, IReadOnlyDictionary<string, string> Entries);
