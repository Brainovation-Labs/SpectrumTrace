using System.Globalization;
using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>One way of writing wireless devices as placemarks.</summary>
internal abstract class KmlLayout {
    private const string NoName = "(no SSID)";

    /// <summary>The first layout that recognizes a placemark reads it.</summary>
    private static readonly KmlLayout[] All = [new WigleSurveyLayout(), new WigleNetLayout(), new WigleAppLayout(), new GenericLayout()];

    public abstract string Name { get; }

    /// <summary>What a placemark stands for, or null when only the whole file can tell.</summary>
    public abstract ObservationKind? Kind { get; }

    public static (KmlLayout Layout, SourceRecord Record)? Read(KmlPlacemark placemark, TimeZoneInfo? zone) {
        foreach (KmlLayout layout in All) {
            if (layout.TryRead(placemark, zone) is { } record) {
                return (layout, record);
            }
        }

        return null;
    }

    /// <returns>Null when the placemark isn't written this way.</returns>
    protected abstract SourceRecord? TryRead(KmlPlacemark placemark, TimeZoneInfo? zone);

    /// <summary>What all layouts have in common. The caller supplies the key.</summary>
    protected static SourceRecord Describe(
        KmlPlacemark placemark, string type, string? address, int? frequency, string? name, params (string Name, string? Value)[] others) {
        type = type.ToUpperInvariant();
        address ??= string.Empty;
        WifiTuning tuning = WigleRadio.Tuning(type, frequency, null);

        // An empty name says that a Wi-Fi network is hidden. For other radios it says nothing.
        name = name == NoName ? string.Empty : name;
        List<SourceField> fields = [];
        if (name is { Length: > 0 } || (name is not null && WigleRadio.IsWifi(type))) {
            fields.Add(new SourceField("name", name));
        }

        foreach ((string field, string? value) in others) {
            fields.AddText(field, value ?? string.Empty);
        }

        if (!WigleRadio.IsWifi(type)) {
            fields.AddNumber("frequency", frequency ?? 0);
        }

        if (WigleRadio.IsCellular(type)) {
            fields.AddText("key", address);
        }

        return new SourceRecord {
            Key = string.Empty,
            RadioType = type,
            Identifier = WigleRadio.Identifier(type, address),
            Latitude = placemark.Latitude,
            Longitude = placemark.Longitude,
            AltitudeMeters = placemark.Altitude,
            FrequencyMhz = tuning.Megahertz,
            Channel = tuning.Channel,
            IsChannelDerived = tuning.IsDerived,
            Fields = fields,
        };
    }
}

/// <summary>
/// The export of the WiGLE app: one placemark per device. The signal is the best one ever heard, but the time and the
/// position are the last ones, so the signal wasn't necessarily measured there. This was found by comparing exports with
/// the app's own database.
/// </summary>
internal sealed class WigleAppLayout : KmlLayout {
    public override string Name => "wigle_app_export";

    public override ObservationKind? Kind => ObservationKind.SourceSummary;

    protected override SourceRecord? TryRead(KmlPlacemark placemark, TimeZoneInfo? zone) {
        if (!placemark.Description.StartsWith("Network ID:", StringComparison.Ordinal) || placemark.Field("timestamp") is not { } timestamp) {
            return null;
        }

        SourceTime time = long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long milliseconds)
            ? SourceTime.FromUnixMilliseconds(milliseconds)
            : new SourceTime(null, timestamp, TimeIssue.Unreadable);
        int? manufacturer = SourceText.Whole(placemark.Field("manufacturerid"));
        return Describe(
            placemark, placemark.Field("type") ?? string.Empty, placemark.Field("networkid"), SourceText.Whole(placemark.Field("frequency")),
            placemark.Name, ("capabilities", placemark.Field("capabilities")),
            ("manufacturer_id", manufacturer is null or 0 ? null : manufacturer.Value.ToString(CultureInfo.InvariantCulture)),
            ("service", placemark.Field("service")), ("rcois", placemark.Field("roamingcois"))).At(time) with {
            Signal = SourceText.Whole(placemark.Field("signal")) is { } signal and not 0 ? signal : null, // 0 stands for "none".
        };
    }
}

/// <summary>
/// A download from WiGLE.net. Nothing separates its fields ("...Encryption: WPA2Time: 2026-..."), and its positions are
/// those that the site worked out for the transmitters, from what everybody contributed.
/// </summary>
/// <remarks>
/// Its times are UTC, whatever they say. The site writes the date and time in UTC and then adds its own server's offset
/// ("-07:00"). Comparing a download with the phone that had contributed the data shows this: the digits are equal to
/// the phone's times in UTC, to the second.
/// </remarks>
internal sealed partial class WigleNetLayout : KmlLayout {
    public override string Name => "wigle_net_download";

    public override ObservationKind? Kind => ObservationKind.SourceSummary;

    protected override SourceRecord? TryRead(KmlPlacemark placemark, TimeZoneInfo? zone) {
        Match fields = Description().Match(placemark.Description);
        if (!fields.Success) {
            return null;
        }

        string written = fields.Groups["time"].Value;
        return Describe(
            placemark, fields.Groups["type"].Value, fields.Groups["id"].Value, null, placemark.Name,
            ("encryption", fields.Groups["encryption"].Value), ("attributes", fields.Groups["attributes"].Value),
            ("estimate_accuracy", fields.Groups["accuracy"].Value))
            .At(SourceTime.FromIso(written, TimeZoneInfo.Utc) with { Written = written + fields.Groups["offset"].Value, Wall = null }) with {
            Signal = SourceText.Whole(fields.Groups["signal"].Value),
            PositionOf = PositionSubject.Transmitter,
        };
    }

    [GeneratedRegex(
        @"^Network ID: (?<id>\S+?)(?:Encryption: (?<encryption>.*?))?Time: (?<time>\S*?)(?<offset>Z|[+-]\d{2}:?\d{2})?Signal: (?<signal>\S*?)(?:Accuracy: (?<accuracy>\S*?))?Type: (?<type>[A-Z]+?)(?:Attributes: (?<attributes>.*))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Description();
}

/// <summary>
/// A site survey from WiGLE: every sighting of one network, in a folder that is named after the network's address.
/// </summary>
internal sealed partial class WigleSurveyLayout : KmlLayout {
    public override string Name => "wigle_site_survey";

    public override ObservationKind? Kind => ObservationKind.RawEncounter;

    protected override SourceRecord? TryRead(KmlPlacemark placemark, TimeZoneInfo? zone) {
        Match name = TimeAndSignal().Match(placemark.Name.Trim());
        return name.Success && MacAddress.TryParse(placemark.Folder, out MacAddress _)
            ? Describe(placemark, "WIFI", placemark.Folder, null, null).At(SourceTime.FromIso(name.Groups["time"].Value, zone)) with {
                Signal = SourceText.Whole(placemark.Field("signal") ?? name.Groups["signal"].Value),
            }
            : null;
    }

    [GeneratedRegex(@"^(?<time>\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:Z|[+-]\d{2}:?\d{2}))(?<signal>-?\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex TimeAndSignal();
}

/// <summary>
/// The KML of any other program that gives a device's address in a field with a usual name. The radio stays empty unless
/// the file says or implies which one it is.
/// </summary>
internal sealed class GenericLayout : KmlLayout {
    /// <summary>Smaller numbers are seconds. That holds until the year 5138.</summary>
    private const long SmallestMilliseconds = 100_000_000_000;

    public override string Name => "generic";

    public override ObservationKind? Kind => null;

    protected override SourceRecord? TryRead(KmlPlacemark placemark, TimeZoneInfo? zone) {
        string? bssid = placemark.Field("bssid", "netid");
        string? address = bssid ?? placemark.Field("networkid", "mac", "macaddress", "address");
        if (!MacAddress.TryParse(address, out MacAddress _)) {
            return null;
        }

        string? type = placemark.Field("type", "networktype", "radio");
        if (type is null ? bssid is not null || placemark.Field("ssid") is not null : type.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase)) {
            type = "WIFI";
        }

        SourceTime time = long.TryParse(placemark.Field("timestamp", "epoch"), NumberStyles.None, CultureInfo.InvariantCulture, out long number)
            ? SourceTime.FromUnixMilliseconds(number < SmallestMilliseconds ? number * 1000 : number)
            : SourceTime.FromIso(placemark.TimeStamp ?? placemark.Field("time", "timestamp", "lastseen", "firstseen", "date"), zone);
        SourceRecord record = Describe(
            placemark, type ?? string.Empty, address, SourceText.Whole(placemark.Field("frequency", "freq")),
            placemark.Field("ssid", "networkname") ?? placemark.Name,
            ("capabilities", placemark.Field("capabilities", "authmode", "encryption", "security")),
            ("manufacturer_id", placemark.Field("manufacturerid", "mfgrid", "companyid")));
        int? channel = SourceText.Whole(placemark.Field("channel"));
        return record.At(time) with {
            Signal = SourceText.Whole(placemark.Field("rssi", "signal", "level", "dbm")),
            AccuracyMeters = SourceText.Real(placemark.Field("accuracy", "accuracymeters")),
            Channel = channel ?? record.Channel,
            IsChannelDerived = channel is null && record.IsChannelDerived,
        };
    }
}
