using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// What Kismet found out about a device. A value that Kismet doesn't know, or that its version didn't write yet, is null,
/// and a list is then empty.
/// </summary>
public sealed record KismetDeviceDetails {
    /// <summary>Set when the file's description of the device is damaged. Everything else is then missing.</summary>
    public string? Problem { get; init; }

    /// <summary>The name that Kismet shows. Without a better one, it is the address.</summary>
    public string? Name { get; init; }

    /// <summary>The name that the user of Kismet gave to the device.</summary>
    public string? UserName { get; init; }

    public string? CommonName { get; init; }

    public string? Manufacturer { get; init; }

    /// <summary>As Kismet writes it, such as <c>6</c>, <c>36VHT80</c> or <c>FHSS</c>.</summary>
    public string? Channel { get; init; }

    public int? FrequencyMhz { get; init; }

    public string? Encryption { get; init; }

    public KismetPacketCounts Packets { get; init; } = new();

    public KismetSignal? Signal { get; init; }

    /// <summary>How many alerts Kismet raised about the device.</summary>
    public int? AlertCount { get; init; }

    /// <summary>Notes that the user or a program attached to the device.</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();

    /// <summary>Which receivers heard the device.</summary>
    public IReadOnlyList<KismetReceiver> Receivers { get; init; } = [];

    /// <summary>Null unless the device uses Wi-Fi.</summary>
    public KismetWifiDetails? Wifi { get; init; }

    /// <summary>Null unless the device uses Bluetooth. A scan and a sniffer both end up here.</summary>
    public KismetBluetoothDetails? Bluetooth { get; init; }

    /// <summary>Null unless it is a cell tower. Each of the following also is null for all other radios.</summary>
    public KismetCellularDetails? Cellular { get; init; }

    public KismetSensorDetails? Sensor { get; init; }

    public KismetAircraftDetails? Aircraft { get; init; }

    public KismetShipDetails? Ship { get; init; }

    /// <summary>A drone that announces itself by Wi-Fi or Bluetooth has the details of that radio, too.</summary>
    public KismetDroneDetails? Drone { get; init; }

    public KismetIeee802154Details? Ieee802154 { get; init; }

    public KismetMeterDetails? Meter { get; init; }

    public KismetAntDetails? Ant { get; init; }

    public KismetZWaveDetails? ZWave { get; init; }

    public KismetMeshDetails? Mesh { get; init; }

    /// <summary>For a wireless mouse or keyboard.</summary>
    public KismetInputDeviceDetails? InputDevice { get; init; }
}

/// <summary>How many packets Kismet counted for a device.</summary>
public sealed record KismetPacketCounts {
    public long? Total { get; init; }

    public long? Sent { get; init; }

    public long? Received { get; init; }

    /// <summary>Those that carried data.</summary>
    public long? Data { get; init; }

    /// <summary>Those that carried encrypted data.</summary>
    public long? Encrypted { get; init; }

    /// <summary>Those that only keep the connection going, such as beacons.</summary>
    public long? Control { get; init; }

    public long? Damaged { get; init; }
}

public sealed record KismetSignal(Dbm? Last, Dbm? Weakest, Dbm? Strongest, Dbm? LastNoise);

/// <summary>A receiver that heard a device.</summary>
/// <param name="DataSource">The <see cref="KismetDataSource.Uuid"/>.</param>
public sealed record KismetReceiver(string DataSource, Instant? FirstSeen, Instant? LastSeen, long? PacketCount);
