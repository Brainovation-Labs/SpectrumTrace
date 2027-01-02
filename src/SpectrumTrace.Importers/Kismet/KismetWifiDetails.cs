using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>What Kismet knows about a Wi-Fi device.</summary>
public sealed record KismetWifiDetails {
    /// <summary>The networks that the device announces by itself.</summary>
    public IReadOnlyList<KismetNetwork> AdvertisedNetworks { get; init; } = [];

    /// <summary>The networks that the device named when it was asked.</summary>
    public IReadOnlyList<KismetNetwork> RespondedNetworks { get; init; } = [];

    /// <summary>The network it announced last.</summary>
    public KismetNetwork? LastNetwork { get; init; }

    /// <summary>The networks that the device looked for.</summary>
    public IReadOnlyList<KismetProbe> ProbedNetworks { get; init; } = [];

    /// <summary>For an access point, the devices that used it.</summary>
    public IReadOnlyList<KismetAddress> Clients { get; init; } = [];

    /// <summary>For a client, the access points that it used.</summary>
    public IReadOnlyList<KismetAssociation> AccessPoints { get; init; } = [];

    /// <summary>The access point it was last seen with. For an access point, this is its own address.</summary>
    public KismetAddress? LastBssid { get; init; }

    public long? RetryCount { get; init; }
}

/// <summary>A network that an access point offers.</summary>
public sealed record KismetNetwork {
    /// <summary>Empty if the network hides its name and Kismet never learned it.</summary>
    public string Ssid { get; init; } = string.Empty;

    public bool IsHidden { get; init; }

    /// <summary>
    /// Kismet's description, such as <c>WPA2 WPA2-PSK AES-CCMP</c>. Older versions don't write it: that of September 2025
    /// does, that of July 2023 doesn't.
    /// </summary>
    public string? Encryption { get; init; }

    public string? Channel { get; init; }

    public int? ChannelWidthMhz { get; init; }

    /// <summary>The mode for wide channels, such as <c>HT40+</c> or <c>VHT80</c>.</summary>
    public string? HtMode { get; init; }

    public Instant? FirstSeen { get; init; }

    public Instant? LastSeen { get; init; }

    /// <summary>The country whose rules the access point follows.</summary>
    public string? Country { get; init; }

    /// <summary>A name or description that some makers add to the announcement.</summary>
    public string? BeaconInfo { get; init; }

    /// <summary>For an open network, the one beside it that encrypts without a password (OWE).</summary>
    public string? OweSsid { get; init; }

    public bool? SupportsManagementProtection { get; init; }

    public bool? RequiresManagementProtection { get; init; }

    /// <summary>How many devices the access point says it serves. Null if it doesn't say.</summary>
    public int? StationCount { get; init; }

    /// <summary>What the access point says about itself for Wi-Fi Protected Setup (WPS).</summary>
    public KismetWps? Wps { get; init; }
}

public sealed record KismetWps(string? Manufacturer, string? DeviceName, string? ModelName, string? ModelNumber, string? SerialNumber);

/// <summary>A network that a device looked for.</summary>
/// <param name="Ssid">Empty if it looked for any network.</param>
public sealed record KismetProbe(string Ssid, Instant? FirstSeen, Instant? LastSeen);

/// <summary>An access point that a device used.</summary>
public sealed record KismetAssociation(KismetAddress Bssid, Instant? FirstSeen, Instant? LastSeen);
