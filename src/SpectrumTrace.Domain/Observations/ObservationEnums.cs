namespace SpectrumTrace.Domain.Observations;

/// <summary>What one observation stands for. Stored as its number.</summary>
public enum ObservationKind {
    /// <summary>One sighting, as the source recorded it.</summary>
    RawEncounter = 1,

    /// <summary>Several consecutive packets combined.</summary>
    Windowed = 2,

    /// <summary>The source's own summary of a device, without the individual sightings.</summary>
    SourceSummary = 3,
}

public enum ImportState {
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
    RollingBack,
    RolledBack,
}

/// <summary>Why a source record was set aside instead of becoming an observation.</summary>
public enum ExceptionReason {
    MissingTime,
    ImplausibleTime,
    InvalidIdentity,
    InvalidLocation,
    UnknownRadioType,
    ParseError,
}
