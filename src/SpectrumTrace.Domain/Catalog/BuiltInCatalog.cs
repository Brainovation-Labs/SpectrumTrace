using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// The radio types and attributes that SpectrumTrace knows without being told. A program that stores its catalog can
/// start from them, and any other can use <see cref="Catalog"/>. List order sets the display order.
/// </summary>
public static class BuiltInCatalog {
    public sealed record TypeSeed(
        string Code, string Name, string Color, bool Assignable = true, bool Visible = true, string? Description = null);

    public sealed record AttributeSeed(
        string Type, string Code, string Name, AttributeDataType DataType,
        AttributeScope Scope = AttributeScope.Device,
        bool Multi = false, bool History = false, bool Searchable = false,
        string? Unit = null, string? Format = null, string? Description = null,
        params (string Value, string Label)[] EnumValues);

    private const AttributeScope Sighting = AttributeScope.Observation;
    private const string ReportedMaker = "Whose device the capturing app took this for.";
    private const string ReportedCategory = "What the capturing app took this device for.";

    /// <summary>Parents come before their children.</summary>
    public static IReadOnlyList<TypeSeed> Types { get; } =
    [
        new("wifi", "Wi-Fi", "#2F80ED"),
        new("bluetooth", "Bluetooth", "#C2378F", Description: "Used directly when the source doesn't say Classic or LE."),
        new("bluetooth.classic", "Bluetooth Classic", "#8E2A6B", Visible: false),
        new("bluetooth.ble", "Bluetooth LE", "#D6409F"),
        new("cellular", "Cellular", "#E07A1F", Assignable: false, Visible: false),
        new("cellular.gsm", "GSM", "#C2611A", Visible: false),
        new("cellular.wcdma", "WCDMA", "#D9822B", Visible: false),
        new("cellular.cdma", "CDMA", "#B7791F", Visible: false),
        new("cellular.lte", "LTE", "#E8963A", Visible: false),
        new("cellular.nr", "5G NR", "#F2B04B", Visible: false),
        new("other", "Other / unrecognized", "#7A869A", Visible: false,
            Description: "Holds radios with no type of their own yet, so their data is kept."),
    ];

    public static IReadOnlyList<AttributeSeed> Attributes { get; } =
    [
        new("wifi", "ssid", "SSID", AttributeDataType.String, History: true, Searchable: true),
        new("wifi", "hidden", "Hidden network", AttributeDataType.Boolean),
        new("wifi", "capabilities", "Capabilities", AttributeDataType.String, Multi: true),
        new("wifi", "auth_mode", "Security", AttributeDataType.Enum, History: true, EnumValues:
        [
            ("open", "Open"), ("wep", "WEP"), ("wpa", "WPA"), ("wpa2", "WPA2"), ("wpa3", "WPA3"),
            ("owe", "Enhanced Open (OWE)"), ("enterprise", "Enterprise"), ("unknown", "Unknown"),
        ]),
        new("wifi", "rcoi", "Roaming consortium OI", AttributeDataType.String, Multi: true),
        new("wifi", "probe_ssid", "Probed SSID", AttributeDataType.String, Sighting),
        new("wifi", "channel_width_mhz", "Channel width", Integer, Sighting, Unit: "MHz"),

        new("bluetooth", "name", "Device name", AttributeDataType.String, History: true, Searchable: true),
        new("bluetooth", "tx_power_dbm", "Transmit power", Integer, Sighting, Unit: "dBm"),
        new("bluetooth", "manufacturer_company_id", "Manufacturer ID", Integer, Multi: true, Format: "company_name"),
        new("bluetooth.classic", "class_of_device", "Class of device", Integer, Format: "cod_decoded"),
        new("bluetooth.ble", "address_type", "Address type", AttributeDataType.Enum, EnumValues:
        [
            ("public", "Public"), ("random_static", "Random static"), ("rpa", "Resolvable private"),
            ("nrpa", "Non-resolvable private"), ("unknown", "Unknown"),
        ]),
        new("bluetooth.ble", "service_uuid", "Service UUID", Uuid, Multi: true, Format: "uuid16_or_full"),
        new("bluetooth.ble", "appearance", "Appearance", Integer, Format: "hex4"),
        new("bluetooth.ble", "apple_continuity_type", "Apple Continuity type", Integer, Sighting),
        new("bluetooth.ble", "fmdn", "Google Find My frame seen", AttributeDataType.Boolean, Sighting),

        new("cellular", "mcc", "Mobile country code", Integer),
        new("cellular", "mnc", "Mobile network code", Integer),
        new("cellular", "operator", "Operator", AttributeDataType.String, History: true, Searchable: true),
        new("cellular.gsm", "lac", "Location area code", Integer),
        new("cellular.gsm", "cid", "Cell ID", Integer),
        new("cellular.gsm", "arfcn", "ARFCN", Integer, Sighting),
        new("cellular.lte", "tac", "Tracking area code", Integer),
        new("cellular.lte", "eci", "E-UTRAN cell ID", Integer),
        new("cellular.lte", "pci", "Physical cell ID", Integer),
        new("cellular.lte", "earfcn", "EARFCN", Integer, Sighting),
        new("cellular.nr", "tac", "Tracking area code", Integer),
        new("cellular.nr", "nci", "NR cell ID", Integer),
        new("cellular.nr", "pci", "Physical cell ID", Integer),
        new("cellular.nr", "nrarfcn", "NR-ARFCN", Integer, Sighting),

        new("other", "phy_name", "Source radio name", AttributeDataType.String, Searchable: true),

        // Last, because programs may have stored the order of the others.
        new("wifi", "reported_maker", "Reported maker", AttributeDataType.String, Description: ReportedMaker),
        new("wifi", "reported_category", "Reported as", AttributeDataType.String, Description: ReportedCategory),
        new("bluetooth", "reported_maker", "Reported maker", AttributeDataType.String, Description: ReportedMaker),
        new("bluetooth", "reported_category", "Reported as", AttributeDataType.String, Description: ReportedCategory),
    ];

    /// <summary>The same as a catalog, with made-up ids. A program that stores the catalog has its own.</summary>
    public static RadioCatalog Catalog { get; } = new(0, Types.Select(Build), Attributes.Select(Build));

    private static RadioType Build(TypeSeed seed, int position) => new(
        position + 1, RadioTypeCode.Parse(seed.Code), seed.Name, seed.Description, seed.Assignable, seed.Visible, seed.Color,
        position, IsSystem: true, IsDeprecated: false);

    private static AttributeDefinition Build(AttributeSeed seed, int position) => new(
        position + 1, RadioTypeCode.Parse(seed.Type), seed.Code, seed.Name, seed.Description, seed.DataType, seed.Unit, seed.Scope,
        seed.Multi ? AttributeCardinality.Multi : AttributeCardinality.Single,
        seed.History ? AttributeHistoryMode.History : AttributeHistoryMode.Latest,
        seed.Searchable, IsFilterable: false, position, IsSystem: true, IsDeprecated: false,
        [.. seed.EnumValues.Select(v => new AttributeEnumValue(v.Value, v.Label))]);
}
