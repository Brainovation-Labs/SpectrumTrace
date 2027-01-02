using System.Text.Json;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// A device in Kismet's list. It holds only the few values of its row, which stay readable after the log is closed.
/// <see cref="ReadDetails"/> gets the rest from the file.
/// </summary>
public sealed class KismetDevice {
    private readonly KismetLog _log;

    internal KismetDevice(KismetLog log, long rowId) => (_log, RowId) = (log, rowId);

    public required KismetDeviceId Id { get; init; }

    /// <summary>Kismet's word for the kind of device, such as <c>Wi-Fi AP</c> or <c>BTLE</c>.</summary>
    public required string Type { get; init; }

    /// <summary>
    /// The library's own radio type, as far as <see cref="Type"/> tells. For cell towers it doesn't say which network they
    /// belong to, so they are all <see cref="BuiltInCatalog.Cellular"/>.
    /// </summary>
    public required RadioType Radio { get; init; }

    public Instant? FirstSeen { get; init; }

    public Instant? LastSeen { get; init; }

    public Dbm? StrongestSignal { get; init; }

    /// <summary>How much data Kismet saw the device exchange.</summary>
    public long? DataBytes { get; init; }

    /// <summary>
    /// Where the device was heard. <see cref="KismetArea.PositionOf"/> is <see cref="PositionSubject.Unknown"/> if the
    /// version of Kismet may have mixed in positions that an aircraft or a drone reported.
    /// </summary>
    public KismetArea? Heard { get; init; }

    /// <summary>Where the device said it was. Kismet has this since its version of October 2026.</summary>
    public KismetArea? Reported { get; init; }

    internal long RowId { get; }

    /// <summary>Reads the details from the file, each time anew. What it returns stays readable after the log is closed.</summary>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public KismetDeviceDetails ReadDetails() => _log.ReadDetails(this);

    /// <summary>Kismet's own description of the device, for whatever <see cref="ReadDetails"/> leaves out. Dispose of it after use.</summary>
    /// <exception cref="ImportFormatException">It can't be read.</exception>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public JsonDocument ReadJson() => _log.ReadJson(this);

    /// <summary>
    /// Everything that was heard of the device, read from the file one at a time. The first use for any device of a log goes
    /// through the whole file, see <see cref="KismetLog.BuildSightingIndex"/>. Later ones are fast. Packets come before data
    /// records, each in the order in which Kismet wrote them. What Kismet kept as both is one sighting, a packet with a
    /// <see cref="KismetPacket.DataRecord"/>.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public IEnumerable<KismetSighting> Sightings => _log.ReadSightings(Id);

    public override string ToString() => $"{Id} ({Type})";
}

/// <summary>Where a device was, over the whole capture.</summary>
/// <param name="Bounds">The box around all positions.</param>
/// <param name="Average">The mean of all positions.</param>
/// <param name="PositionOf">Whose positions these are.</param>
public sealed record KismetArea(GeoBounds? Bounds, GeoPoint? Average, PositionSubject PositionOf);
