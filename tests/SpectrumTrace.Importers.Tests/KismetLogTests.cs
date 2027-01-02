using System.Text.Json;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers.Kismet;

namespace SpectrumTrace.Importers.Tests;

public sealed class KismetLogTests : IDisposable {
    /// <summary>The tables as Kismet's version of October 2026 makes them.</summary>
    private const string NewDevices =
        """
        CREATE TABLE devices (first_time INT, last_time INT, devkey TEXT, phyname TEXT, devmac TEXT, strongest_signal INT,
                              min_lat REAL, min_lon REAL, max_lat REAL, max_lon REAL, avg_lat REAL, avg_lon REAL,
                              reported_min_lat REAL, reported_min_lon REAL, reported_max_lat REAL, reported_max_lon REAL,
                              reported_avg_lat REAL, reported_avg_lon REAL, bytes_data INT, type TEXT, device BLOB,
                              UNIQUE(phyname, devmac) ON CONFLICT REPLACE);
        """;

    private const string OldDevices =
        """
        CREATE TABLE devices (first_time INT, last_time INT, devkey TEXT, phyname TEXT, devmac TEXT, strongest_signal INT,
                              min_lat REAL, min_lon REAL, max_lat REAL, max_lon REAL, avg_lat REAL, avg_lon REAL,
                              bytes_data INT, type TEXT, device BLOB, UNIQUE(phyname, devmac) ON CONFLICT REPLACE);
        """;

    private const string Address = "02:00:00:00:00:0A";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_log_says_which_version_wrote_it_and_what_it_listened_with() {
        using KismetLog log = Open(NewDevices,
            "CREATE TABLE KISMET (kismet_version TEXT, db_version INT, db_module TEXT); INSERT INTO KISMET VALUES ('2026.10.1', 11, 'kismetlog');",
            "CREATE TABLE datasources (uuid TEXT, typestring TEXT, definition TEXT, name TEXT, interface TEXT, json BLOB);",
            "INSERT INTO datasources VALUES ('radio-1', 'linuxwifi', 'wlan0:name=Roof', 'Roof', 'wlan0', '{}');");

        Assert.Equal(new KismetLogInfo("2026.10.1", 11, HasPendingChanges: false), log.Info);
        Assert.Equal([new KismetDataSource("radio-1", "linuxwifi", "Roof", "wlan0")], log.DataSources);
        Assert.Empty(log.Devices);
    }

    [Theory]
    [InlineData("-journal")]
    [InlineData("-wal")]
    public void A_log_says_when_some_of_its_changes_lie_in_another_file(string suffix) {
        string file = _folder.Database(NewDevices);
        File.WriteAllBytes(file + suffix, [1]);

        using KismetLog log = KismetLog.Open(file);

        Assert.True(log.Info.HasPendingChanges);
    }

    [Fact]
    public void A_device_has_the_values_of_its_row() {
        using KismetLog log = Open(NewDevices, Device("ADSB", "Airplane", "{}", "10, 20, 11, 21, 10.5, 20.5, 50, 1, 51, 2, 50.5, 1.5", signal: -48));

        KismetDevice device = Assert.Single(log.Devices);

        Assert.Equal($"ADSB/{Address.ToLowerInvariant()}", device.Id.ToString());
        Assert.Equal(("Airplane", BuiltInCatalog.Aircraft), (device.Type, device.Radio));
        Assert.Equal((new Instant(1772366400000), new Instant(1772366460000)), (device.FirstSeen, device.LastSeen));
        Assert.Equal((-48, 1234), (device.StrongestSignal?.Value, device.DataBytes));
        Assert.Equal(new KismetArea(new GeoBounds(20, 10, 21, 11), GeoPoint.TryCreate(10.5, 20.5), PositionSubject.Receiver), device.Heard);
        Assert.Equal(new KismetArea(new GeoBounds(1, 50, 2, 51), GeoPoint.TryCreate(50.5, 1.5), PositionSubject.Transmitter), device.Reported);
    }

    [Fact]
    public void What_Kismet_writes_as_zero_because_it_does_not_know_it_is_missing() {
        using KismetLog log = Open(NewDevices, Device("IEEE802.11", "Wi-Fi AP", "{}", "0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0", signal: 0, firstTime: 0));

        KismetDevice device = Assert.Single(log.Devices);

        Assert.Null(device.StrongestSignal);
        Assert.Null(device.FirstSeen);
        Assert.Null(device.Heard);
        Assert.Null(device.Reported);
    }

    [Theory]
    [InlineData("ADSB", PositionSubject.Unknown)]
    [InlineData("IEEE802.11", PositionSubject.Receiver)]
    public void Older_versions_have_no_reported_positions_and_may_mix_them_in(string phy, PositionSubject expected) {
        using KismetLog log = Open(OldDevices, Device(phy, "Any", "{}", "10, 20, 11, 21, 10.5, 20.5"));

        KismetDevice device = Assert.Single(log.Devices);

        Assert.Equal(expected, device.Heard?.PositionOf);
        Assert.Null(device.Reported);
    }

    [Fact]
    public void A_device_is_found_by_its_radio_and_address() {
        using KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", "{}"), Device("BTLE", "BTLE Device", "{}"),
            Device("802.15.4", "802.15.4", "{}", address: "02:00:00:00:00:00:00:0B"));

        foreach (KismetDevice device in log.Devices.ToList()) {
            Assert.Equal(device.Type, log.Find(device.Id)?.Type);
        }

        Assert.True(KismetAddress.TryParse(Address, out KismetAddress address));
        Assert.Null(log.Find(new KismetDeviceId("Bluetooth", address)));
        Assert.Null(log.Find(default));
    }

    [Theory]
    [InlineData("02:00:00:00:00:0A", 6, 0x02000000000A)]
    [InlineData("02:00:00:00:00:00:00:0b", 8, 0x020000000000000B)]
    public void Addresses_have_six_or_eight_bytes(string text, int length, long value) {
        Assert.True(KismetAddress.TryParse(text, out KismetAddress address));
        Assert.Equal((length, (ulong)value, text.ToLowerInvariant()), (address.Length, address.Value, address.ToString()));
        Assert.Equal(length == 6, address.Mac is not null);
        if (address.Mac is { } mac) {
            Assert.Equal(address, KismetAddress.From(mac));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("02:00:00:00:00")]
    [InlineData("02-00-00-00-00-0A")]
    [InlineData("02:00:00:00:00: A")]
    [InlineData("02:00:00:00:00:XY")]
    public void Anything_else_is_not_an_address(string? text) => Assert.False(KismetAddress.TryParse(text, out _));

    [Fact]
    public void Rows_without_a_radio_or_an_address_are_counted_once() {
        using KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", "{}", address: "nonsense"), Device("", "Wi-Fi AP", "{}"),
            Device("IEEE802.11", "Wi-Fi AP", "{}"));

        Assert.Single(log.Devices);
        Assert.Single(log.Devices);

        Assert.Equal(2, log.Notes["unreadable_devices"]);
    }

    [Fact]
    public void Details_common_to_all_radios_are_typed() {
        KismetDeviceDetails details = Details(
            """
            {"kismet.device.base.name":"Cafe\u0000","kismet.device.base.username":"","kismet.device.base.commonname":"Cafe","kismet.device.base.manuf":"Acme",
             "kismet.device.base.channel":"6","kismet.device.base.frequency":2437000,"kismet.device.base.crypt":"WPA2",
             "kismet.device.base.packets.total":9,"kismet.device.base.packets.tx_total":5,"kismet.device.base.packets.rx_total":4,
             "kismet.device.base.packets.data":3,"kismet.device.base.packets.crypt":2,"kismet.device.base.packets.llc":6,"kismet.device.base.packets.error":0,
             "kismet.device.base.num_alerts":1,"kismet.device.base.tags":{"notes":"On the roof"},
             "kismet.device.base.signal":{"kismet.common.signal.last_signal":-60,"kismet.common.signal.min_signal":-70,"kismet.common.signal.max_signal":-50,"kismet.common.signal.last_noise":0},
             "kismet.device.base.seenby":[{"kismet.common.seenby.uuid":"radio-1","kismet.common.seenby.first_time":1772366400,"kismet.common.seenby.last_time":1772366460,"kismet.common.seenby.num_packets":9}]}
            """);

        Assert.Null(details.Problem);
        Assert.Equal(("Cafe", null, "Cafe", "Acme"), (details.Name, details.UserName, details.CommonName, details.Manufacturer));
        Assert.Equal(("6", 2437, "WPA2", 1), (details.Channel, details.FrequencyMhz, details.Encryption, details.AlertCount));
        Assert.Equal(new KismetPacketCounts { Total = 9, Sent = 5, Received = 4, Data = 3, Encrypted = 2, Control = 6, Damaged = 0 }, details.Packets);
        Assert.Equal((-60, -70, -50, null), (details.Signal?.Last?.Value, details.Signal?.Weakest?.Value, details.Signal?.Strongest?.Value, details.Signal?.LastNoise?.Value));
        Assert.Equal("On the roof", details.Tags["notes"]);
        Assert.Equal([new KismetReceiver("radio-1", new Instant(1772366400000), new Instant(1772366460000), 9)], details.Receivers);
        Assert.Null(details.Wifi);
        Assert.Null(details.Bluetooth);
    }

    /// <summary>Older versions write the collections as objects, and newer ones as arrays.</summary>
    [Theory]
    [InlineData("[", "]")]
    [InlineData("{\"1\":", "}")]
    public void Wifi_details_are_typed_in_either_layout(string open, string close) {
        KismetDeviceDetails details = Details(
            $$$"""
            {"dot11.device":{
              "dot11.device.advertised_ssid_map":{{{open}}}{"dot11.advertisedssid.ssid":"Cafe","dot11.advertisedssid.crypt_string":"WPA2 WPA2-PSK AES-CCMP",
                "dot11.advertisedssid.cloaked":1,"dot11.advertisedssid.channel":"36","dot11.advertisedssid.channel_width":80,"dot11.advertisedssid.ht_mode":"VHT80",
                "dot11.advertisedssid.first_time":1772366400,"dot11.advertisedssid.last_time":1772366460,"dot11.advertisedssid.dot11d_country":"US ",
                "dot11.advertisedssid.beacon_info":"AP-7","dot11.advertisedssid.wpa_mfp_supported":1,"dot11.advertisedssid.wpa_mfp_required":0,
                "dot11.advertisedssid.dot11e_qbss_stations":0,"dot11.advertisedssid.wps_manuf":"Acme","dot11.advertisedssid.wps_model_name":"Router 7"}{{{close}}},
              "dot11.device.probed_ssid_map":{{{open}}}{"dot11.probedssid.ssid":"Home","dot11.probedssid.first_time":1772366400}{{{close}}},
              "dot11.device.client_map":{{{open}}}{"dot11.client.bssid":"02:00:00:00:00:01","dot11.client.last_time":1772366460}{{{close}}},
              "dot11.device.associated_client_map":{"02:00:00:00:00:02":"key"},
              "dot11.device.last_bssid":"00:00:00:00:00:00","dot11.device.num_retries":3}}
            """);

        KismetWifiDetails wifi = Assert.IsType<KismetWifiDetails>(details.Wifi);
        Assert.Equal(
            new KismetNetwork {
                Ssid = "Cafe", IsHidden = true, Encryption = "WPA2 WPA2-PSK AES-CCMP", Channel = "36", ChannelWidthMhz = 80, HtMode = "VHT80",
                FirstSeen = new Instant(1772366400000), LastSeen = new Instant(1772366460000), Country = "US", BeaconInfo = "AP-7",
                SupportsManagementProtection = true, RequiresManagementProtection = false, StationCount = 0,
                Wps = new KismetWps("Acme", null, "Router 7", null, null),
            },
            Assert.Single(wifi.AdvertisedNetworks));
        Assert.Equal([new KismetProbe("Home", new Instant(1772366400000), null)], wifi.ProbedNetworks);
        Assert.Equal(["02:00:00:00:00:01"], wifi.AccessPoints.Select(a => a.Bssid.ToString()));
        Assert.Equal(["02:00:00:00:00:02"], wifi.Clients.Select(c => c.ToString()));
        Assert.Null(wifi.LastBssid);
        Assert.Equal(3, wifi.RetryCount);
        Assert.Empty(wifi.RespondedNetworks);
    }

    [Fact]
    public void Scanned_and_sniffed_Bluetooth_devices_have_the_same_properties() {
        const string Parts =
            """
            "{0}.tracker":{"btle.device.tracker.type":"apple_findmy","btle.device.tracker.subtype":"airtag","btle.device.tracker.state_name":"separated",
              "btle.device.tracker.separated":1,"btle.device.tracker.battery":"medium","btle.device.tracker.follow_time":90,"btle.device.tracker.follow_locations":2},
            "{0}.beacon":{"btle.device.beacon.type":"ibeacon","btle.device.beacon.uuid":"u","btle.device.beacon.major":1,"btle.device.beacon.minor":0},
            "{0}.battery":{"btle.device.battery.source":"fast_pair","btle.device.battery.percent":-1,"btle.device.battery.charging":0,"btle.device.battery.left_percent":80},
            "{0}.ranging":{"btle.device.ranging.source":"ibeacon","btle.device.ranging.ref_power":-59,"btle.device.ranging.distance":2.5},
            "{0}.manuf_company_id":"004c","{0}.manuf_data":"1219","{0}.appearance":833,"{0}.appearance_name":"Heart rate belt","{0}.random_address_type":"static",
            """;

        KismetBluetoothDetails? scanned = Details(
            "{\"bluetooth.device\":{" + Parts.Replace("{0}", "bluetooth.device", StringComparison.Ordinal) +
            """
            "bluetooth.device.service_uuid_vec":["0000180D-0000-1000-8000-00805F9B34FB"],"bluetooth.device.service_uuid_strs":["180d","fd5a"],
            "bluetooth.device.txpower":0,"bluetooth.device.class":0}}
            """).Bluetooth;
        KismetBluetoothDetails? sniffed = Details(
            "{\"btle.device\":{" + Parts.Replace("{0}", "btle.device", StringComparison.Ordinal) +
            """
            "btle.device.service_uuid_vec":["180d","fd5a"],
            "btle.device.connection":{"btle.device.connection.central":"02:00:00:00:00:03","btle.device.connection.interval_us":30000}}}
            """).Bluetooth;

        foreach (KismetBluetoothDetails? details in new[] { scanned, sniffed }) {
            Assert.NotNull(details);
            Assert.Equal(["180d", "fd5a"], details.ServiceUuids);
            Assert.Equal((0x4c, "1219", 833, "Heart rate belt", "static"),
                (details.CompanyId, details.CompanyData, details.Appearance, details.AppearanceName, details.RandomAddressType));
            Assert.Equal(
                new KismetTracker {
                    Type = "apple_findmy", Subtype = "airtag", State = "separated", IsSeparated = true, Battery = "medium",
                    FollowTime = TimeSpan.FromSeconds(90), FollowLocations = 2,
                },
                details.Tracker);
            Assert.Equal(new KismetBeacon { Type = "ibeacon", Uuid = "u", Major = 1, Minor = 0 }, details.Beacon);
            Assert.Equal(new KismetBattery { Source = "fast_pair", IsCharging = false, LeftLevel = 80 }, details.Battery);
            Assert.Equal(new KismetRanging("ibeacon", -59, 2.5, null), details.Ranging);
            Assert.Null(details.TransmitPower);
            Assert.Null(details.ClassOfDevice);
        }

        Assert.Equal((false, true), (scanned!.IsSniffed, sniffed!.IsSniffed));
        Assert.Equal(("02:00:00:00:00:03", TimeSpan.FromMilliseconds(30)), (sniffed.Connection?.Central?.ToString(), sniffed.Connection?.Interval));
    }

    [Fact]
    public void A_value_of_the_wrong_type_is_missing_and_costs_nothing_else() {
        KismetDeviceDetails details = Details(
            """
            {"kismet.device.base.name":7,"kismet.device.base.manuf":"Unknown","kismet.device.base.frequency":"x","kismet.device.base.packets.total":-1,
             "kismet.device.base.signal":[],"kismet.device.base.seenby":7,"kismet.device.base.tags":[],"kismet.device.base.num_alerts":1e300,"kismet.device.base.channel":"6",
             "dot11.device":{"dot11.device.advertised_ssid_map":["x"],"dot11.device.client_map":[{}]},"btle.device":[]}
            """);

        Assert.Equal(new KismetPacketCounts(), details.Packets);
        Assert.Equal((null, null, null, null, "6"), (details.Problem, details.Name, details.Manufacturer, details.FrequencyMhz, details.Channel));
        Assert.Null(details.AlertCount);
        Assert.Equal(new KismetNetwork(), Assert.Single(details.Wifi!.AdvertisedNetworks));
        Assert.Empty(details.Wifi.AccessPoints);
        Assert.Null(details.Bluetooth);
    }

    [Fact]
    public void Damaged_details_have_a_problem_and_are_counted_once() {
        using KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", "not json"));
        KismetDevice device = Assert.Single(log.Devices);

        Assert.NotNull(device.ReadDetails().Problem);
        Assert.NotNull(device.ReadDetails().Problem);

        Assert.Equal(1, log.Notes["unreadable_device_details"]);
        Assert.Throws<ImportFormatException>(device.ReadJson);
    }

    [Theory]
    [InlineData("'[]'", false)]
    [InlineData("x'7B7D'", false)]
    [InlineData("x'7B2261223A22FF227D'", false)] // A byte that isn't UTF-8 costs a letter and no more.
    [InlineData("'{\"kismet.device.base.name\":\"\\ud800\"}'", true)]
    [InlineData("7", true)]
    [InlineData("NULL", true)]
    public void Details_can_be_stored_in_unusual_ways(string stored, bool isDamaged) {
        using KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", "{}"), $"UPDATE devices SET device = {stored};");

        Assert.Equal(isDamaged, Assert.Single(log.Devices).ReadDetails().Problem is not null);
    }

    [Fact]
    public void Everything_else_can_be_read_from_Kismets_own_description() {
        using KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", """{"dot11.device":{"dot11.device.wps_m3_count":4}}"""));

        using JsonDocument json = Assert.Single(log.Devices).ReadJson();

        Assert.Equal(4, json.RootElement.GetProperty("dot11.device").GetProperty("dot11.device.wps_m3_count").GetInt32());
    }

    [Fact]
    public void After_closing_a_log_only_what_was_read_remains() {
        KismetLog log = Open(OldDevices, Device("IEEE802.11", "Wi-Fi AP", """{"kismet.device.base.name":"Cafe"}"""), Device("BTLE", "BTLE Device", "{}"));
        using IEnumerator<KismetDevice> devices = log.Devices.GetEnumerator();
        Assert.True(devices.MoveNext());
        KismetDevice device = devices.Current;
        KismetDeviceDetails details = device.ReadDetails();

        log.Dispose();
        log.Dispose();

        Assert.Equal(("Wi-Fi AP", "Cafe"), (device.Type, details.Name));
        Assert.Throws<ObjectDisposedException>(device.ReadDetails);
        Assert.Throws<ObjectDisposedException>(device.ReadJson);
        Assert.Throws<ObjectDisposedException>(() => log.Find(device.Id));
        Assert.Throws<ObjectDisposedException>(() => devices.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => log.Devices.Count());
    }

    [Fact]
    public void Only_Kismets_databases_can_be_opened() {
        Assert.Throws<ImportFormatException>(() => KismetLog.Open(_folder.Text("This is no database, only some text that is long enough.")));
        Assert.Throws<ImportFormatException>(() => KismetLog.Open(_folder.Database("CREATE TABLE other (a INT);")));
        Assert.Throws<ArgumentException>(() => KismetLog.Open("capture.kismet"));
        Assert.Throws<FileNotFoundException>(() => KismetLog.Open(Path.GetFullPath("missing.kismet")));
    }

    /// <summary>The records of the existing reader have them, too.</summary>
    [Fact]
    public void Sniffed_Bluetooth_LE_devices_have_their_details_in_the_records() {
        string file = _folder.Database(
            OldDevices + "CREATE TABLE packets (ts_sec INT, ts_usec INT, phyname TEXT, sourcemac TEXT, frequency REAL, lat REAL, lon REAL, alt REAL, signal INT, datasource TEXT, dlt INT, packet BLOB, error INT);" +
            Device("BTLE", "BTLE Device", """{"btle.device":{"btle.device.service_uuid_vec":["fd5a"],"btle.device.manuf_company_id":"0075","btle.device.appearance":833,"btle.device.random_address_type":"static"}}"""));
        using ICaptureReader reader = new KismetImporter().Open(file, new ImportOptions());

        SourceRecord record = Assert.Single(reader.Read());

        Assert.Equal(BuiltInCatalog.BluetoothLe, BuiltInCatalog.Catalog.FromSource(record.RadioType));
        Assert.Equal(
            [new("type", "BTLE Device"), new("service_uuid", "fd5a"), new("manuf_company_id", "0075"), new("appearance", "833"), new("random_address_type", "static"), new("phy", "BTLE")],
            record.Fields);
    }

    private KismetDeviceDetails Details(string json) {
        using KismetLog log = Open(OldDevices, Device("Any", "Any", json));
        return Assert.Single(log.Devices).ReadDetails();
    }

    private KismetLog Open(params string[] sql) => KismetLog.Open(_folder.Database(string.Concat(sql)));

    /// <param name="positions">All columns with positions, in the order of the table.</param>
    private static string Device(
        string phy, string type, string json, string positions = "0, 0, 0, 0, 0, 0", string address = Address, int signal = -50, int firstTime = 1772366400) =>
        $"INSERT INTO devices VALUES ({firstTime}, 1772366460, 'k', '{phy}', '{address}', {signal}, {positions}, 1234, '{type}', CAST('{json}' AS BLOB));\n";
}
