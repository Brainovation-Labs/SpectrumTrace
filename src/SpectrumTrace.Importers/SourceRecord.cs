using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

public readonly record struct SourceField(string Name, string Value);

/// <summary>Whose position a record gives.</summary>
public enum PositionSubject {
    /// <summary>Where the receiver was when it heard the device.</summary>
    Receiver,

    /// <summary>Where the device itself was, either because it said so or because somebody worked it out.</summary>
    Transmitter,

    /// <summary>One or the other: the file doesn't say, and the program that wrote it did both.</summary>
    Unknown,
}

/// <summary>Why a record has no usable time.</summary>
public enum TimeIssue {
    Missing,

    /// <summary>The file has a stand-in such as 1970-01-01, or another time before 1990.</summary>
    Placeholder,

    Unreadable,

    /// <summary>It is a local time, and nobody has said in which time zone. See <see cref="ImportOptions.TimeZone"/>.</summary>
    TimeZoneUnknown,

    /// <summary>The file only says how long before another of its entries it was, not when that was.</summary>
    Relative,
}

/// <summary>What a change of the clocks did to a local time.</summary>
public enum ClockShift {
    /// <summary>The time occurred twice that day. The earlier one was taken.</summary>
    Repeated,

    /// <summary>The time never occurred that day. It was moved forward by as much as the clocks were.</summary>
    Skipped,
}

/// <summary>
/// One record as a parser read it, before the catalog gives it meaning. Measurements every radio shares have their
/// own properties; anything else is a named field that the catalog's mappings turn into attributes.
/// </summary>
public sealed record SourceRecord {
    /// <summary>Identifies the record within its file, and is the same every time the file is read.</summary>
    public required string Key { get; init; }

    /// <summary>The source's own word for the radio type. After a slash it may be more specific: <c>BLUETOOTH/BTLE</c>.</summary>
    public string RadioType { get; init; } = string.Empty;

    public string? Identifier { get; init; }

    public Instant? ObservedAt { get; init; }

    /// <summary>Why <see cref="ObservedAt"/> is missing. Only the readers that also set <see cref="WrittenTime"/> say so.</summary>
    public TimeIssue? TimeIssue { get; init; }

    /// <summary>The time as the file has it.</summary>
    public string? WrittenTime { get; init; }

    /// <summary>
    /// Whether the time was written without its offset from UTC, so that somebody has to know where the clock was: the
    /// format, or else <see cref="ImportOptions.TimeZone"/>.
    /// </summary>
    public bool LacksOffset { get; init; }

    /// <summary>Set when a change of the clocks made a local time doubtful.</summary>
    public ClockShift? ClockShift { get; init; }

    public Instant? WindowEnd { get; init; }

    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    /// <summary>Whose position it is.</summary>
    public PositionSubject PositionOf { get; init; } = PositionSubject.Receiver;

    public double? AccuracyMeters { get; init; }

    public double? AltitudeMeters { get; init; }

    public int? Signal { get; init; }

    public double? SignalMean { get; init; }

    public int? FrequencyMhz { get; init; }

    public int? Channel { get; init; }

    /// <summary>Whether the file has only the frequency, and the channel was worked out from it.</summary>
    public bool IsChannelDerived { get; init; }

    public ObservationKind Kind { get; init; } = ObservationKind.RawEncounter;

    public int? PacketCount { get; init; }

    /// <summary>Groups records that one receiver captured in one go.</summary>
    public string Session { get; init; } = "file";

    /// <summary>Which of several ways of writing the format the record uses, where a format has them.</summary>
    public string? Layout { get; init; }

    public IReadOnlyList<SourceField> Fields { get; init; } = [];

    /// <summary>
    /// Set when the parser could not make sense of the record. Without an <see cref="Identifier"/>, it could not even
    /// tell the parts of the record from each other.
    /// </summary>
    public string? Problem { get; init; }

    /// <summary>The original text, when the source is a text file.</summary>
    public string? Raw { get; init; }
}
