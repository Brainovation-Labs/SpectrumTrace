using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// What Kismet knows about a Bluetooth device. It lists devices from a scan and those from a Bluetooth LE sniffer as
/// different radios, and describes them in different places, but here both have the same properties. Much of this exists
/// only in the version of October 2026 and later.
/// </summary>
public sealed record KismetBluetoothDetails {
    /// <summary>True if a sniffer heard the device's packets, and false if a Bluetooth adapter found it in a scan.</summary>
    public bool IsSniffed { get; init; }

    /// <summary>
    /// The services that the device offers, in lower case. Numbers assigned by the Bluetooth SIG have their short form, such
    /// as <c>180d</c>, even if Kismet wrote the long one.
    /// </summary>
    public IReadOnlyList<string> ServiceUuids { get; init; } = [];

    /// <summary>The services that the device looks for in others, in the same form.</summary>
    public IReadOnlyList<string> SolicitedServiceUuids { get; init; } = [];

    /// <summary>The number that the Bluetooth SIG gave to the company whose data the device sends.</summary>
    public int? CompanyId { get; init; }

    /// <summary>What follows the company's number, as hexadecimal digits.</summary>
    public string? CompanyData { get; init; }

    /// <summary>What kind of device it says it is, as a number of the Bluetooth SIG.</summary>
    public int? Appearance { get; init; }

    public string? AppearanceName { get; init; }

    public Dbm? TransmitPower { get; init; }

    /// <summary>Kismet's word for the kind of random address, or null if the address isn't random or the version doesn't say.</summary>
    public string? RandomAddressType { get; init; }

    /// <summary>For Bluetooth Classic, the number that describes the kind of device.</summary>
    public int? ClassOfDevice { get; init; }

    public string? MajorClass { get; init; }

    public string? MinorClass { get; init; }

    /// <summary>The key of the first of several random addresses that Kismet takes for one device.</summary>
    public string? AliasGroup { get; init; }

    public KismetTracker? Tracker { get; init; }

    public KismetBeacon? Beacon { get; init; }

    public KismetBattery? Battery { get; init; }

    public KismetRanging? Ranging { get; init; }

    public KismetConnection? Connection { get; init; }
}

/// <summary>A tag for finding lost things, such as an AirTag.</summary>
public sealed record KismetTracker {
    /// <summary>Kismet's word for the kind, such as <c>apple_findmy</c> or <c>tile</c>.</summary>
    public string? Type { get; init; }

    public string? Subtype { get; init; }

    /// <summary>Kismet's word for what the tag is doing, such as <c>separated</c> or <c>near_owner</c>.</summary>
    public string? State { get; init; }

    /// <summary>The tag says that it is away from its owner.</summary>
    public bool? IsSeparated { get; init; }

    /// <summary>Kismet's word for the level, such as <c>medium</c>.</summary>
    public string? Battery { get; init; }

    public Instant? LastSeen { get; init; }

    /// <summary>How long the tag was seen without a break while it was away from its owner.</summary>
    public TimeSpan? FollowTime { get; init; }

    /// <summary>At how many places the tag was seen while it was away from its owner.</summary>
    public int? FollowLocations { get; init; }
}

/// <summary>A device that only announces a number or an address, for others to find out where they are.</summary>
public sealed record KismetBeacon {
    /// <summary>Kismet's word for the format, such as <c>ibeacon</c> or <c>eddystone_url</c>.</summary>
    public string? Type { get; init; }

    public string? Uuid { get; init; }

    public int? Major { get; init; }

    public int? Minor { get; init; }

    /// <summary>For Eddystone beacons.</summary>
    public string? Namespace { get; init; }

    /// <summary>For Eddystone beacons.</summary>
    public string? Instance { get; init; }

    /// <summary>A stranger chose it. Don't open it unasked.</summary>
    public string? Url { get; init; }

    public Instant? LastSeen { get; init; }
}

/// <summary>Levels are in percent.</summary>
public sealed record KismetBattery {
    /// <summary>Kismet's word for where the level comes from.</summary>
    public string? Source { get; init; }

    public int? Level { get; init; }

    public bool? IsCharging { get; init; }

    public int? Millivolts { get; init; }

    public int? LeftLevel { get; init; }

    public int? RightLevel { get; init; }

    /// <summary>For earbuds, that of their case.</summary>
    public int? CaseLevel { get; init; }

    public Instant? LastSeen { get; init; }
}

/// <summary>Kismet's estimate of how far away the device was.</summary>
/// <param name="Source">Kismet's word for where <paramref name="ReferencePower"/> comes from.</param>
/// <param name="ReferencePower">The signal strength to expect at a distance of one meter, in dBm.</param>
public sealed record KismetRanging(string? Source, int? ReferencePower, double? DistanceMeters, Instant? LastSeen);

/// <summary>The last connection to the device that a sniffer saw.</summary>
/// <param name="Central">The device that opened it, usually a phone or a computer.</param>
public sealed record KismetConnection(KismetAddress? Central, TimeSpan? Interval, Instant? LastSeen);
