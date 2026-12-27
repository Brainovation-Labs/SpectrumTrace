using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>Wi-Fi: access points and the devices that use them.</summary>
public sealed class WifiRadio : RadioType {
    internal WifiRadio() : base("wifi", "Wi-Fi", "#2F80ED") {
        VisibleByDefault = true;
        SourceNames = ["WIFI", "W", "IEEE802.11"];
        Ssid = Add("ssid", "SSID", AttributeDataType.String, history: true, searchable: true);
        Hidden = Add("hidden", "Hidden network", AttributeDataType.Boolean);
        Capabilities = Add("capabilities", "Capabilities", AttributeDataType.String, multi: true);
        Security = Add("auth_mode", "Security", AttributeDataType.Enum, history: true, values:
        [
            ("open", "Open"), ("wep", "WEP"), ("wpa", "WPA"), ("wpa2", "WPA2"), ("wpa3", "WPA3"),
            ("owe", "Enhanced Open (OWE)"), ("enterprise", "Enterprise"), ("unknown", "Unknown"),
        ]);
        RoamingConsortium = Add("rcoi", "Roaming consortium OI", AttributeDataType.String, multi: true);
        ProbedSsid = Add("probe_ssid", "Probed SSID", AttributeDataType.String, AttributeScope.Observation);
        ChannelWidth = Add("channel_width_mhz", "Channel width", Integer, AttributeScope.Observation, unit: "MHz");
        ReportedMaker = Add("reported_maker", "Reported maker", AttributeDataType.String, description: "Whose device the capturing app took this for.");
        ReportedCategory = Add("reported_category", "Reported as", AttributeDataType.String, description: "What the capturing app took this device for.");
    }

    public AttributeDefinition Ssid { get; }

    public AttributeDefinition Hidden { get; }

    public AttributeDefinition Capabilities { get; }

    public AttributeDefinition Security { get; }

    public AttributeDefinition RoamingConsortium { get; }

    /// <summary>A network that a client asked for.</summary>
    public AttributeDefinition ProbedSsid { get; }

    public AttributeDefinition ChannelWidth { get; }

    public AttributeDefinition ReportedMaker { get; }

    public AttributeDefinition ReportedCategory { get; }

    public override int? ChannelAt(int megahertz) => WifiChannel.FromFrequency(megahertz);

    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) =>
        DeviceIdentity.TryFromMac(identifier, mac => mac.IsLocallyAdministered ? "wifi_bssid_laa" : "wifi_bssid", out identity);
}
