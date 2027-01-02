using System.Text.Json;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>Something that Kismet warned about.</summary>
public sealed record KismetAlert {
    /// <summary>Its number within its table of the file.</summary>
    public long RowId { get; init; }

    /// <summary>Kismet's word for the kind of alert, such as <c>DEAUTHFLOOD</c>.</summary>
    public required string Header { get; init; }

    public Instant? Time { get; init; }

    /// <summary>Kismet's word for the radio.</summary>
    public required string Phy { get; init; }

    /// <summary>The device that sent what Kismet warned about. Null if there is none, and not every device has a row in the list.</summary>
    public KismetDeviceId? DeviceId { get; init; }

    /// <summary>Where the receiver was. Kismet doesn't write the altitude here.</summary>
    public KismetPosition? Position { get; init; }

    /// <summary>What Kismet wrote about it. Null if this part of the alert is damaged, like everything below.</summary>
    public string? Text { get; init; }

    /// <summary>Kismet's word for what the alert is about, such as <c>DENIAL</c>. Older versions don't write it.</summary>
    public string? Class { get; init; }

    /// <summary>Older versions don't write it.</summary>
    public KismetAlertSeverity? Severity { get; init; }

    public KismetAddress? Source { get; init; }

    public KismetAddress? Destination { get; init; }

    /// <summary>A third address that matters, such as that of the access point.</summary>
    public KismetAddress? Other { get; init; }

    public string? Channel { get; init; }

    public int? FrequencyMhz { get; init; }
}

/// <summary>The numbers are Kismet's.</summary>
public enum KismetAlertSeverity {
    Info = 0,
    Low = 5,
    Medium = 10,
    High = 15,
    Critical = 20,
}

/// <summary>A line of Kismet's own log.</summary>
/// <param name="Type"><c>INFO</c>, <c>ERROR</c>, <c>DEBUG</c> or <c>FATAL</c>. Empty for others, such as alerts.</param>
/// <param name="Position">Where the receiver was. Kismet doesn't write the altitude here.</param>
public sealed record KismetMessage(Instant? Time, string Type, string Text, KismetPosition? Position);

/// <summary>
/// What Kismet wrote down at regular times, or when someone asked for it. Types are <c>GPS</c> for where the receiver was,
/// <c>GPSSATS</c> for its satellites, <c>SYSTEM</c> for the state of the computer, <c>RADIATION</c> for Geiger counters,
/// and <c>POI</c> for a place that the user marked. Others can come from add-ons.
/// </summary>
public sealed class KismetSnapshot {
    private readonly KismetLog _log;

    internal KismetSnapshot(KismetLog log, long rowId) => (_log, RowId) = (log, rowId);

    /// <summary>Its number within its table of the file.</summary>
    public long RowId { get; }

    public Instant? Time { get; init; }

    public required string Type { get; init; }

    /// <summary>Where the receiver was. Kismet doesn't write the altitude here, but the contents of <c>GPS</c> have it.</summary>
    public KismetPosition? Position { get; init; }

    /// <summary>Reads the contents from the file, each time anew. Dispose of the document after use.</summary>
    /// <exception cref="ImportFormatException">There are none, as for a place without a note, or they can't be read.</exception>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public JsonDocument ReadJson() => _log.ReadJson(this);
}
