namespace SpectrumTrace.Importers.Kismet;

/// <summary>What Kismet knows about an IEEE 802.15.4 device, such as one of Zigbee or Thread. Most of it exists since October 2026.</summary>
public sealed record KismetIeee802154Details {
    public int? PanId { get; init; }

    public string? ExtendedPanId { get; init; }

    /// <summary>The address that the network gave to the device.</summary>
    public int? ShortAddress { get; init; }

    /// <summary>The address that the device was made with.</summary>
    public KismetAddress? IeeeAddress { get; init; }

    /// <summary>Such as <c>Zigbee</c> or <c>Thread</c>.</summary>
    public string? NetworkType { get; init; }

    public string? NetworkName { get; init; }

    public string? Role { get; init; }

    /// <summary>For Zigbee, 2 stands for Zigbee PRO.</summary>
    public int? StackProfile { get; init; }

    /// <summary>The number of a Zigbee device that has no battery.</summary>
    public long? GreenPowerId { get; init; }
}

/// <summary>What Kismet knows about a meter for electricity, gas or water.</summary>
public sealed record KismetMeterDetails {
    public long? Id { get; init; }

    public string? Type { get; init; }

    public int? TypeCode { get; init; }

    /// <summary>What it has counted so far. Kismet doesn't know the unit, and writes 0 for a count that it couldn't read.</summary>
    public double? Consumption { get; init; }

    public IReadOnlyList<string> Models { get; init; } = [];
}

/// <summary>What Kismet knows about an ANT device, such as a heart rate monitor or a bicycle computer.</summary>
public sealed record KismetAntDetails {
    /// <summary>Whether it follows the common rules of ANT+. Without them, only the numbers are known.</summary>
    public bool IsAntPlus { get; init; }

    public int? DeviceNumber { get; init; }

    public int? DeviceType { get; init; }

    public string? DeviceTypeName { get; init; }

    public int? TransmissionType { get; init; }

    public string? Manufacturer { get; init; }

    public int? Model { get; init; }

    public long? SerialNumber { get; init; }

    public string? SoftwareVersion { get; init; }

    public string? BatteryStatus { get; init; }

    /// <summary>In beats per minute.</summary>
    public int? HeartRate { get; init; }
}

/// <param name="HomeId">The number of the network. All its devices have the same.</param>
/// <param name="NodeId">The number of the device within the network.</param>
public sealed record KismetZWaveDetails(long? HomeId, int? NodeId);

/// <summary>What Kismet knows about a radio in a Meshtastic or MeshCore network. Each of the two sends only some of it.</summary>
public sealed record KismetMeshDetails {
    /// <summary>For Meshtastic.</summary>
    public string? NodeId { get; init; }

    /// <summary>For MeshCore, in Base64.</summary>
    public string? PublicKey { get; init; }

    public string? Name { get; init; }

    public string? ShortName { get; init; }

    /// <summary>What the radio does in the network, as a number of the network's own. The two networks use different ones.</summary>
    public int? Role { get; init; }

    /// <summary>The make of the radio, as a number of Meshtastic's.</summary>
    public int? HardwareModel { get; init; }

    /// <summary>In percent. Meshtastic sends more than 100 for a radio that is plugged in.</summary>
    public int? Battery { get; init; }

    public double? BatteryVoltage { get; init; }

    public TimeSpan? Uptime { get; init; }

    /// <summary>Where a MeshCore radio says it is.</summary>
    public KismetPosition? Position { get; init; }
}

/// <summary>What Kismet knows about a wireless mouse or keyboard.</summary>
public sealed record KismetInputDeviceDetails {
    /// <summary>In Kismet's words.</summary>
    public string? Kind { get; init; }

    /// <summary>The address of the receiver that it belongs to.</summary>
    public string? Receiver { get; init; }

    public long? MouseReports { get; init; }

    public long? EncryptedKeyReports { get; init; }

    /// <summary>Anyone nearby can read along if this isn't 0.</summary>
    public long? UnencryptedKeyReports { get; init; }
}
