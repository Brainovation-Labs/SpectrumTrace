using System.Globalization;
using System.Text.Json;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>Turns Kismet's description of a device into typed details.</summary>
internal static class KismetDetailsReader {
    /// <summary>What follows the number of a service when it is written in full.</summary>
    private const string AssignedNumber = "-0000-1000-8000-00805f9b34fb";

    public static KismetDeviceDetails Read(JsonElement device) => new() {
        Name = device.TextOrNull("kismet.device.base.name"),
        UserName = device.TextOrNull("kismet.device.base.username"),
        CommonName = device.TextOrNull("kismet.device.base.commonname"),
        Manufacturer = device.Text("kismet.device.base.manuf") is { Length: > 0 } and not "Unknown" and { } maker ? maker : null,
        Channel = device.TextOrNull("kismet.device.base.channel"),
        FrequencyMhz = KismetJson.Megahertz(device.Number("kismet.device.base.frequency")),
        Encryption = device.TextOrNull("kismet.device.base.crypt"),
        Packets = new KismetPacketCounts {
            Total = device.Count("kismet.device.base.packets.total"),
            Sent = device.Count("kismet.device.base.packets.tx_total"),
            Received = device.Count("kismet.device.base.packets.rx_total"),
            Data = device.Count("kismet.device.base.packets.data"),
            Encrypted = device.Count("kismet.device.base.packets.crypt"),
            Control = device.Count("kismet.device.base.packets.llc"),
            Damaged = device.Count("kismet.device.base.packets.error"),
        },
        Signal = device.Group("kismet.device.base.signal") is { } signal ? ReadSignal(signal) : null,
        AlertCount = device.SmallCount("kismet.device.base.num_alerts"),
        Tags = ReadTags(device),
        Receivers = [.. device.Items("kismet.device.base.seenby").Select(ReadReceiver).Where(r => r.DataSource.Length > 0)],
        Wifi = device.Group("dot11.device") is { } wifi ? ReadWifi(wifi) : null,
        Bluetooth = device.Group("bluetooth.device") is { } scanned ? ReadBluetooth(scanned, "bluetooth.device.", isSniffed: false)
            : device.Group("btle.device") is { } sniffed ? ReadBluetooth(sniffed, "btle.device.", isSniffed: true)
            : null,
        Cellular = KismetRadioReader.ReadCellular(device),
        Sensor = KismetRadioReader.ReadSensor(device),
        Aircraft = KismetRadioReader.ReadAircraft(device),
        Ship = KismetRadioReader.ReadShip(device),
        Drone = KismetRadioReader.ReadDrone(device),
        Ieee802154 = KismetRadioReader.ReadIeee802154(device),
        Meter = KismetRadioReader.ReadMeter(device),
        Ant = KismetRadioReader.ReadAnt(device),
        ZWave = KismetRadioReader.ReadZWave(device),
        Mesh = KismetRadioReader.ReadMesh(device),
        InputDevice = KismetRadioReader.ReadInputDevice(device),
    };

    private static KismetSignal ReadSignal(JsonElement signal) => new(
        signal.Signal("kismet.common.signal.last_signal"), signal.Signal("kismet.common.signal.min_signal"),
        signal.Signal("kismet.common.signal.max_signal"), signal.Signal("kismet.common.signal.last_noise"));

    private static Dictionary<string, string> ReadTags(JsonElement device) {
        Dictionary<string, string> tags = [];
        foreach (JsonProperty tag in device.Properties("kismet.device.base.tags")) {
            tags[tag.Name] = tag.Value.Text();
        }

        return tags;
    }

    private static KismetReceiver ReadReceiver(JsonElement receiver) => new(
        receiver.Text("kismet.common.seenby.uuid"), receiver.Time("kismet.common.seenby.first_time"),
        receiver.Time("kismet.common.seenby.last_time"), receiver.Count("kismet.common.seenby.num_packets"));

    private static KismetWifiDetails ReadWifi(JsonElement wifi) => new() {
        AdvertisedNetworks = [.. wifi.Items("dot11.device.advertised_ssid_map").Select(ReadNetwork)],
        RespondedNetworks = [.. wifi.Items("dot11.device.responded_ssid_map").Select(ReadNetwork)],
        LastNetwork = wifi.Group("dot11.device.last_beaconed_ssid_record") is { } last ? ReadNetwork(last) : null,
        ProbedNetworks = [.. wifi.Items("dot11.device.probed_ssid_map").Select(p => new KismetProbe(
            p.Text("dot11.probedssid.ssid"), p.Time("dot11.probedssid.first_time"), p.Time("dot11.probedssid.last_time")))],
        Clients = [.. wifi.Properties("dot11.device.associated_client_map").Select(c => KismetJson.Address(c.Name)).OfType<KismetAddress>()],
        AccessPoints = [.. wifi.Items("dot11.device.client_map").Select(ReadAssociation).OfType<KismetAssociation>()],
        LastBssid = KismetJson.Address(wifi.Text("dot11.device.last_bssid")),
        RetryCount = wifi.Count("dot11.device.num_retries"),
    };

    private static KismetAssociation? ReadAssociation(JsonElement association) =>
        KismetJson.Address(association.Text("dot11.client.bssid")) is { } bssid
            ? new(bssid, association.Time("dot11.client.first_time"), association.Time("dot11.client.last_time"))
            : null;

    private static KismetNetwork ReadNetwork(JsonElement network) => new() {
        Ssid = network.Text("dot11.advertisedssid.ssid"),
        IsHidden = network.Flag("dot11.advertisedssid.cloaked") ?? false,
        Encryption = network.TextOrNull("dot11.advertisedssid.crypt_string"),
        Channel = network.TextOrNull("dot11.advertisedssid.channel"),
        ChannelWidthMhz = network.Positive("dot11.advertisedssid.channel_width"),
        HtMode = network.TextOrNull("dot11.advertisedssid.ht_mode"),
        FirstSeen = network.Time("dot11.advertisedssid.first_time"),
        LastSeen = network.Time("dot11.advertisedssid.last_time"),
        Country = network.Text("dot11.advertisedssid.dot11d_country").Trim() is { Length: > 0 } country ? country : null,
        BeaconInfo = network.TextOrNull("dot11.advertisedssid.beacon_info"),
        OweSsid = network.TextOrNull("dot11.advertisedssid.owe_ssid"),
        SupportsManagementProtection = network.Flag("dot11.advertisedssid.wpa_mfp_supported"),
        RequiresManagementProtection = network.Flag("dot11.advertisedssid.wpa_mfp_required"),
        StationCount = network.Flag("dot11.advertisedssid.dot11e_qbss") == true ? network.SmallCount("dot11.advertisedssid.dot11e_qbss_stations") : null,
        Wps = ReadWps(network),
    };

    private static KismetWps? ReadWps(JsonElement network) {
        KismetWps wps = new(
            network.TextOrNull("dot11.advertisedssid.wps_manuf"), network.TextOrNull("dot11.advertisedssid.wps_device_name"),
            network.TextOrNull("dot11.advertisedssid.wps_model_name"), network.TextOrNull("dot11.advertisedssid.wps_model_number"),
            network.TextOrNull("dot11.advertisedssid.wps_serial_number"));
        return wps == new KismetWps(null, null, null, null, null) ? null : wps;
    }

    /// <param name="name">What the names of the values begin with. Those of the parts always begin with <c>btle.device.</c>.</param>
    private static KismetBluetoothDetails ReadBluetooth(JsonElement bluetooth, string name, bool isSniffed) => new() {
        IsSniffed = isSniffed,
        ServiceUuids = ReadUuids(bluetooth, $"{name}service_uuid_vec", $"{name}service_uuid_strs"),
        SolicitedServiceUuids = ReadUuids(bluetooth, $"{name}solicitation_uuid_vec"),
        CompanyId = ReadCompany(bluetooth.Text($"{name}manuf_company_id")),
        CompanyData = bluetooth.TextOrNull($"{name}manuf_data"),
        Appearance = bluetooth.SmallCount($"{name}appearance"),
        AppearanceName = bluetooth.TextOrNull($"{name}appearance_name"),
        TransmitPower = bluetooth.Signal($"{name}txpower"),
        RandomAddressType = bluetooth.TextOrNull($"{name}random_address_type"),
        ClassOfDevice = bluetooth.Positive($"{name}class"),
        MajorClass = bluetooth.TextOrNull($"{name}major_class"),
        MinorClass = bluetooth.TextOrNull($"{name}minor_class"),
        AliasGroup = bluetooth.TextOrNull($"{name}alias_group"),
        Tracker = bluetooth.Group($"{name}tracker") is { } tracker ? ReadTracker(tracker) : null,
        Beacon = bluetooth.Group($"{name}beacon") is { } beacon ? ReadBeacon(beacon) : null,
        Battery = bluetooth.Group($"{name}battery") is { } battery ? ReadBattery(battery) : null,
        Ranging = bluetooth.Group($"{name}ranging") is { } ranging ? ReadRanging(ranging) : null,
        Connection = bluetooth.Group($"{name}connection") is { } connection ? ReadConnection(connection) : null,
    };

    /// <summary>Kismet keeps what a scan found in two lists, one with every number written in full.</summary>
    private static string[] ReadUuids(JsonElement bluetooth, params string[] keys) =>
        [.. keys.SelectMany(key => bluetooth.Items(key)).Select(u => Shorten(u.Text())).Where(u => u.Length > 0).Distinct()];

    private static string Shorten(string uuid) {
        string text = uuid.ToLowerInvariant();
        return text.Length == 36 && text.EndsWith(AssignedNumber, StringComparison.Ordinal)
            ? text.StartsWith("0000", StringComparison.Ordinal) ? text[4..8] : text[..8]
            : text;
    }

    /// <summary>Kismet writes the number as four hexadecimal digits.</summary>
    private static int? ReadCompany(string text) =>
        ushort.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort company) ? company : null;

    private static KismetTracker ReadTracker(JsonElement tracker) => new() {
        Type = tracker.TextOrNull("btle.device.tracker.type"),
        Subtype = tracker.TextOrNull("btle.device.tracker.subtype"),
        State = tracker.TextOrNull("btle.device.tracker.state_name"),
        IsSeparated = tracker.Flag("btle.device.tracker.separated"),
        Battery = tracker.TextOrNull("btle.device.tracker.battery"),
        LastSeen = tracker.Time("btle.device.tracker.last_time"),
        FollowTime = tracker.SmallCount("btle.device.tracker.follow_time") is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        FollowLocations = tracker.SmallCount("btle.device.tracker.follow_locations"),
    };

    private static KismetBeacon ReadBeacon(JsonElement beacon) => new() {
        Type = beacon.TextOrNull("btle.device.beacon.type"),
        Uuid = beacon.TextOrNull("btle.device.beacon.uuid"),
        Major = beacon.SmallCount("btle.device.beacon.major"),
        Minor = beacon.SmallCount("btle.device.beacon.minor"),
        Namespace = beacon.TextOrNull("btle.device.beacon.namespace"),
        Instance = beacon.TextOrNull("btle.device.beacon.instance"),
        Url = beacon.TextOrNull("btle.device.beacon.url"),
        LastSeen = beacon.Time("btle.device.beacon.last_time"),
    };

    private static KismetBattery ReadBattery(JsonElement battery) => new() {
        Source = battery.TextOrNull("btle.device.battery.source"),
        Level = battery.Percent("btle.device.battery.percent"),
        IsCharging = battery.Flag("btle.device.battery.charging"),
        Millivolts = battery.Positive("btle.device.battery.millivolts"),
        LeftLevel = battery.Percent("btle.device.battery.left_percent"),
        RightLevel = battery.Percent("btle.device.battery.right_percent"),
        CaseLevel = battery.Percent("btle.device.battery.case_percent"),
        LastSeen = battery.Time("btle.device.battery.last_time"),
    };

    private static KismetRanging ReadRanging(JsonElement ranging) => new(
        ranging.TextOrNull("btle.device.ranging.source"),
        ranging.Number("btle.device.ranging.ref_power") is >= short.MinValue and <= short.MaxValue and { } power ? (int)power : null,
        ranging.Number("btle.device.ranging.distance"), ranging.Time("btle.device.ranging.last_time"));

    private static KismetConnection ReadConnection(JsonElement connection) => new(
        KismetJson.Address(connection.Text("btle.device.connection.central")),
        connection.Positive("btle.device.connection.interval_us") is { } interval ? TimeSpan.FromMicroseconds(interval) : null,
        connection.Time("btle.device.connection.last_time"));
}
