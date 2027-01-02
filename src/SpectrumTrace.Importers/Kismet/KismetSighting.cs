using System.Text.Json;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>Something that Kismet heard at one moment: a <see cref="KismetPacket"/> or a <see cref="KismetDataRecord"/>.</summary>
public abstract class KismetSighting {
    private protected KismetSighting(KismetLog log, long rowId) => (Log, RowId) = (log, rowId);

    /// <summary>Its number within its table of the file.</summary>
    public long RowId { get; }

    /// <summary>Kismet's word for the radio, such as <c>IEEE802.11</c>.</summary>
    public required string Phy { get; init; }

    /// <summary>
    /// The device that was heard. Null if the file doesn't say, or if the packet is damaged. Not every device has a row in
    /// <see cref="KismetLog.Devices"/>.
    /// </summary>
    public KismetDeviceId? DeviceId { get; init; }

    public Instant? Time { get; init; }

    /// <summary>The <see cref="KismetDataSource.Uuid"/> of the receiver.</summary>
    public required string DataSource { get; init; }

    /// <summary>Where the receiver was.</summary>
    public KismetPosition? ReceiverPosition { get; init; }

    /// <summary>Where the device said it was. Kismet has this since its version of October 2026.</summary>
    public KismetPosition? ReportedPosition { get; init; }

    public Dbm? Signal { get; init; }

    internal KismetLog Log { get; }
}

/// <summary>A packet. What was in it isn't read unless <see cref="ReadBytes"/> is called.</summary>
public sealed class KismetPacket : KismetSighting {
    internal KismetPacket(KismetLog log, long rowId) : base(log, rowId) {
    }

    /// <summary>
    /// The address that Kismet calls the source. For Wi-Fi it can be a machine behind the access point that was never on
    /// the air, and for an acknowledgment it is the device that the frame was meant for, so use <see cref="KismetSighting.DeviceId"/> for the radio that sent the packet.
    /// </summary>
    public KismetAddress? Source { get; init; }

    public KismetAddress? Destination { get; init; }

    public int? FrequencyMhz { get; init; }

    /// <summary>How many bytes of it are in the file.</summary>
    public int? Length { get; init; }

    /// <summary>The kind of header that the packet begins with, as a number that all capture programs share.</summary>
    public int? LinkType { get; init; }

    public bool IsDamaged { get; init; }

    /// <summary>Copies of a packet that several receivers heard have the same number. Older versions don't write it.</summary>
    public long? PacketId { get; init; }

    /// <summary>Words that Kismet attached to the packet, with spaces between them.</summary>
    public string? Tags { get; init; }

    /// <summary>
    /// What Kismet or the receiver made of this packet, if the file has that, too. Only packets from
    /// <see cref="KismetDevice.Sightings"/> have it.
    /// </summary>
    public KismetDataRecord? DataRecord { get; init; }

    /// <summary>Reads the whole packet from the file, each time anew.</summary>
    /// <exception cref="InvalidOperationException"><see cref="KismetLogOptions.AllowPacketContents"/> is off.</exception>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public byte[] ReadBytes() => Log.ReadBytes(this);
}

/// <summary>
/// What a receiver told Kismet about a device instead of a packet, such as the result of a Bluetooth scan, or what Kismet
/// made of a packet.
/// </summary>
public sealed class KismetDataRecord : KismetSighting {
    internal KismetDataRecord(KismetLog log, long rowId) : base(log, rowId) {
    }

    /// <summary>Kismet's word for what <see cref="ReadJson"/> describes.</summary>
    public required string Type { get; init; }

    /// <summary>Reads the record's contents from the file, each time anew. Dispose of the document after use.</summary>
    /// <exception cref="ImportFormatException">They can't be read.</exception>
    /// <exception cref="ObjectDisposedException">The log is closed.</exception>
    public JsonDocument ReadJson() => Log.ReadJson(this);
}

public sealed record KismetPosition(GeoPoint Point, double? AltitudeMeters);
