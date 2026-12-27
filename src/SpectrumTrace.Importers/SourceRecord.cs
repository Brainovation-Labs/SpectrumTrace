using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

public readonly record struct SourceField(string Name, string Value);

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

    public Instant? WindowEnd { get; init; }

    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    public double? AccuracyMeters { get; init; }

    public double? AltitudeMeters { get; init; }

    public int? Signal { get; init; }

    public double? SignalMean { get; init; }

    public int? FrequencyMhz { get; init; }

    public int? Channel { get; init; }

    public ObservationKind Kind { get; init; } = ObservationKind.RawEncounter;

    public int? PacketCount { get; init; }

    /// <summary>Groups records that one receiver captured in one go.</summary>
    public string Session { get; init; } = "file";

    public IReadOnlyList<SourceField> Fields { get; init; } = [];

    /// <summary>Set when the parser could not make sense of the record.</summary>
    public string? Problem { get; init; }

    /// <summary>The original text, when the source is a text file.</summary>
    public string? Raw { get; init; }
}
