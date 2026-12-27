using SpectrumTrace.Domain.Observations;
using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>Bluetooth. Used directly when the source doesn't say whether it means Classic or LE.</summary>
public class BluetoothRadio : RadioType {
    internal BluetoothRadio() : this("bluetooth", "Bluetooth", "#C2378F") {
        VisibleByDefault = true;
        Description = "Used directly when the source doesn't say Classic or LE.";
        SourceNames = ["BLUETOOTH"];
        Name = Add("name", "Device name", AttributeDataType.String, history: true, searchable: true);
        TransmitPower = Add("tx_power_dbm", "Transmit power", Integer, AttributeScope.Observation, unit: "dBm");
        CompanyId = Add("manufacturer_company_id", "Manufacturer ID", Integer, multi: true, format: "company_name");
        ReportedMaker = Add("reported_maker", "Reported maker", AttributeDataType.String, description: "Whose device the capturing app took this for.");
        ReportedCategory = Add("reported_category", "Reported as", AttributeDataType.String, description: "What the capturing app took this device for.");
    }

    /// <summary>For the types below, which share the attributes of <paramref name="general"/>.</summary>
    private protected BluetoothRadio(string code, string displayName, string mapColor, BluetoothRadio general)
        : this(code, displayName, mapColor) =>
        (Name, TransmitPower, CompanyId, ReportedMaker, ReportedCategory) =
        (general.Name, general.TransmitPower, general.CompanyId, general.ReportedMaker, general.ReportedCategory);

#pragma warning disable CS8618 // Both constructors that call this one set the properties.
    private BluetoothRadio(string code, string displayName, string mapColor) : base(code, displayName, mapColor) {
    }
#pragma warning restore CS8618

    public AttributeDefinition Name { get; }

    public AttributeDefinition TransmitPower { get; }

    /// <summary>The number that the Bluetooth SIG gave to a company.</summary>
    public AttributeDefinition CompanyId { get; }

    public AttributeDefinition ReportedMaker { get; }

    public AttributeDefinition ReportedCategory { get; }

    /// <summary>No supported source says whether an LE address is public or random, so its kind stays unknown.</summary>
    private protected virtual string AddressKind => "bt_address_unknown";

    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) =>
        DeviceIdentity.TryFromMac(identifier, _ => AddressKind, out identity);
}

/// <summary>Bluetooth Classic, also called BR/EDR.</summary>
public sealed class BluetoothClassicRadio : BluetoothRadio {
    internal BluetoothClassicRadio(BluetoothRadio general) : base("bluetooth.classic", "Bluetooth Classic", "#8E2A6B", general) {
        SourceNames = ["BT", "B", "BLUETOOTH/BR/EDR"];
        ClassOfDevice = Add("class_of_device", "Class of device", Integer, format: "cod_decoded");
    }

    public AttributeDefinition ClassOfDevice { get; }

    private protected override string AddressKind => "bt_bd_addr";
}

/// <summary>Bluetooth Low Energy.</summary>
public sealed class BluetoothLeRadio : BluetoothRadio {
    internal BluetoothLeRadio(BluetoothRadio general) : base("bluetooth.ble", "Bluetooth LE", "#D6409F", general) {
        VisibleByDefault = true;
        SourceNames = ["BLE", "E", "BTLE", "BLUETOOTH/BTLE"];
        AddressType = Add("address_type", "Address type", AttributeDataType.Enum, values:
        [
            ("public", "Public"), ("random_static", "Random static"), ("rpa", "Resolvable private"),
            ("nrpa", "Non-resolvable private"), ("unknown", "Unknown"),
        ]);
        ServiceUuid = Add("service_uuid", "Service UUID", Uuid, multi: true, format: "uuid16_or_full");
        Appearance = Add("appearance", "Appearance", Integer, format: "hex4");
        AppleContinuityType = Add("apple_continuity_type", "Apple Continuity type", Integer, AttributeScope.Observation);
        GoogleFindMy = Add("fmdn", "Google Find My frame seen", AttributeDataType.Boolean, AttributeScope.Observation);
    }

    public AttributeDefinition AddressType { get; }

    public AttributeDefinition ServiceUuid { get; }

    public AttributeDefinition Appearance { get; }

    public AttributeDefinition AppleContinuityType { get; }

    public AttributeDefinition GoogleFindMy { get; }

    /// <summary>Channels 37 to 39, on which devices announce themselves, lie between and beside the others.</summary>
    public override int? ChannelAt(int megahertz) => megahertz switch {
        2402 => 37,
        2426 => 38,
        2480 => 39,
        >= 2404 and <= 2424 when megahertz % 2 == 0 => (megahertz - 2404) / 2,
        >= 2428 and <= 2478 when megahertz % 2 == 0 => (megahertz - 2406) / 2,
        _ => null,
    };
}
