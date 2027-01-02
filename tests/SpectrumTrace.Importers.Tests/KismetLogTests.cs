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

    private const string Packets =
        """
        CREATE TABLE packets (ts_sec INT, ts_usec INT, phyname TEXT, sourcemac TEXT, destmac TEXT, transmac TEXT, frequency REAL, devkey TEXT,
                              lat REAL, lon REAL, alt REAL, reported_lat REAL, reported_lon REAL, reported_alt REAL, packet_len INT, signal INT,
                              datasource TEXT, dlt INT, packet BLOB, error INT, tags TEXT, packetid INT);
        """;

    private const string Data =
        "CREATE TABLE data (ts_sec INT, ts_usec INT, phyname TEXT, devmac TEXT, lat REAL, lon REAL, alt REAL, datasource TEXT, type TEXT, json BLOB);";

    private const string Alerts =
        "CREATE TABLE alerts (ts_sec INT, ts_usec INT, phyname TEXT, devmac TEXT, lat REAL, lon REAL, header TEXT, json BLOB);";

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
                "dot11.advertisedssid.dot11e_qbss":1,"dot11.advertisedssid.dot11e_qbss_stations":0,"dot11.advertisedssid.wps_manuf":"Acme","dot11.advertisedssid.wps_model_name":"Router 7"}{{{close}}},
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

    /// <summary>Kismet then writes 0, as for an access point that serves nobody.</summary>
    [Fact]
    public void An_access_point_that_does_not_say_how_many_devices_it_serves_has_no_count() => Assert.Null(Details("""
        {"dot11.device":{"dot11.device.last_beaconed_ssid_record":{"dot11.advertisedssid.dot11e_qbss":0,"dot11.advertisedssid.dot11e_qbss_stations":0}}}
        """).Wifi?.LastNetwork?.StationCount);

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

    [Fact]
    public void A_packet_has_the_values_of_its_row() {
        using KismetLog log = Open(OldDevices, Packets, Packet(1, "ADSB", Address, reported: "50.5, 1.5, 9000"), Packet(2, "ADSB", "00:00:00:00:00:00", error: 1, signal: 0, position: "0, 0, 0"));

        KismetPacket[] packets = [.. log.Packets];

        KismetPacket packet = packets[0];
        Assert.Equal((1, "ADSB", new Instant(1772366401005), "radio-1"), (packet.RowId, packet.Phy, packet.Time, packet.DataSource));
        Assert.Equal($"ADSB/{Address.ToLowerInvariant()}", packet.DeviceId?.ToString());
        Assert.Equal((Address.ToLowerInvariant(), "02:00:00:00:00:ff"), (packet.Source?.ToString(), packet.Destination?.ToString()));
        Assert.Equal(new KismetPosition(GeoPoint.TryCreate(10, 20)!, 100), packet.ReceiverPosition);
        Assert.Equal(new KismetPosition(GeoPoint.TryCreate(50.5, 1.5)!, 9000), packet.ReportedPosition);
        Assert.Equal((-50, 1090, 3, 276, 42, "A B"), (packet.Signal?.Value, packet.FrequencyMhz, packet.Length, packet.LinkType, packet.PacketId, packet.Tags));
        Assert.Equal((false, true), (packet.IsDamaged, packets[1].IsDamaged));
        Assert.Null(packets[1].DeviceId);
        Assert.Null(packets[1].Signal);
        Assert.Null(packets[1].ReceiverPosition);
        Assert.Null(packets[1].Source);
    }

    /// <summary>The oldest supported version has fewer columns, and the smallest log has no packets.</summary>
    [Fact]
    public void Columns_and_tables_that_a_version_lacks_are_missing_values() {
        using KismetLog few = Open(OldDevices, "CREATE TABLE packets (ts_sec INT, phyname TEXT, sourcemac TEXT); INSERT INTO packets VALUES (1772366400, 'BTLE', '02:00:00:00:00:01');");
        using KismetLog none = Open(OldDevices, Device("BTLE", "BTLE Device", "{}"));

        KismetPacket packet = Assert.Single(few.Packets);
        Assert.Equal((null, null, null, string.Empty), (packet.PacketId, packet.Length, packet.Tags, packet.DataSource));
        Assert.NotNull(packet.DeviceId);
        Assert.Empty(none.Packets);
        Assert.Empty(none.PacketsInTimeOrder);
        Assert.Empty(none.DataRecords);
        Assert.Empty(Assert.Single(none.Devices).Sightings);
    }

    [Fact]
    public void Packets_can_be_read_in_the_order_of_time() {
        using KismetLog log = Open(OldDevices, Packets, Packet(2, "BTLE", Address), Packet(1, "BTLE", Address), Packet(2, "BTLE", Address), Packet(0, "BTLE", Address));

        Assert.Equal([1, 2, 3, 4], log.Packets.Select(p => p.RowId));
        Assert.Equal([4, 2, 1, 3], log.PacketsInTimeOrder.Select(p => p.RowId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Many_packets_come_in_the_order_of_time_however_far_apart_they_lie(int step) {
        // Two receivers take turns, and the second one's clock is behind.
        IEnumerable<string> packets = Enumerable.Range(0, 1200).Select(i => Packet(i % 2 == 0 ? i : i - 15, "ADSB", Address));
        using KismetLog log = Open([OldDevices, Packets, .. packets, $"UPDATE packets SET rowid = -rowid; UPDATE packets SET rowid = -rowid * {step};"]);

        List<(Instant? Time, long RowId)> read = [.. log.PacketsInTimeOrder.Select(p => (p.Time, p.RowId))];

        Assert.Equal(1200, read.Count);
        Assert.Equal(log.Packets.Select(p => (p.Time, p.RowId)).OrderBy(p => p.Time?.UnixMilliseconds).ThenBy(p => p.RowId), read);
    }

    /// <summary>Kismet names the machine behind an access point as the source of a Wi-Fi frame, and the modem as that of a cell tower's.</summary>
    [Fact]
    public void A_packet_belongs_to_the_device_that_was_heard() {
        const string PassedOn = "08020000020000000001020000000002AABBCCDDEEFF0000";
        using KismetLog log = Open(OldDevices, Packets, Data,
            Packet(0, "IEEE802.11", "AA:BB:CC:DD:EE:FF", content: PassedOn, linkType: 105), Packet(1, "IEEE802.11", "AA:BB:CC:DD:EE:FF", content: "D400", linkType: 105),
            Packet(2, "Cellular", "02:CE:11:00:00:00"), Packet(3, "802.15.4", "02:00:00:00:00:00:00:0B"), Packet(4, "BTLE", "00:00:00:00:00:00"),
            Record(5, "Cellular", "02:CE:11:00:00:00"), Record(6, "Bluetooth", Address));

        Assert.Equal(
            ["IEEE802.11/02:00:00:00:00:02", null, "Cellular/02:00:00:00:00:ff", "802.15.4/02:00:00:00:00:00:00:0b", null],
            log.Packets.Select(p => p.DeviceId?.ToString()));
        Assert.Equal([null, $"Bluetooth/{Address.ToLowerInvariant()}"], log.DataRecords.Select(r => r.DeviceId?.ToString()));
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(0)] // In a temporary file.
    public void The_index_finds_the_same_sightings_as_going_through_the_file(long memory) {
        Random random = new(7);
        string Any() => $"02:00:00:00:00:{random.Next(8):X2}";
        string file = _folder.Database(
            OldDevices + Packets + Data
            + string.Concat(Enumerable.Range(0, 6).Select(i => Device("BTLE", "BTLE Device", "{}", address: $"02:00:00:00:00:{i:X2}")))
            + string.Concat(Enumerable.Range(0, 300).Select(i => Packet(i, "BTLE", Any())))
            + string.Concat(Enumerable.Range(300, 100).Select(i => Record(i, "BTLE", Any()))));
        using KismetLog log = KismetLog.Open(file, new KismetLogOptions { SightingIndexMemory = memory });
        KismetSighting[] all = [.. log.Packets, .. log.DataRecords];

        KismetDevice[] devices = [.. log.Devices];
        foreach (KismetDevice device in devices) {
            Assert.Equal(all.Where(s => s.DeviceId == device.Id).Select(Describe), device.Sightings.Select(Describe));
        }

        Assert.Equal(all.Count(s => devices.All(d => d.Id != s.DeviceId)), log.Notes["unlinked_sightings"]);

        static string Describe(KismetSighting sighting) => $"{sighting.GetType().Name} {sighting.RowId} {sighting.Time}";
    }

    [Fact]
    public void One_reception_that_Kismet_kept_twice_is_one_sighting() {
        using KismetLog log = Open(OldDevices, Packets, Data, Device("ADSB", "Airplane", "{}"),
            Packet(1, "ADSB", Address), Record(1, "ADSB", Address), Packet(2, "ADSB", Address), Record(3, "ADSB", Address), Record(1, "ADSB", Address, source: "radio-2"));

        KismetSighting[] sightings = [.. Assert.Single(log.Devices).Sightings];

        Assert.Equal(["P1 D1", "P2 D", "D2", "D3"], sightings.Select(s => s is KismetPacket p ? $"P{p.RowId} D{p.DataRecord?.RowId}" : $"D{s.RowId}"));
        using JsonDocument json = ((KismetPacket)sightings[0]).DataRecord!.ReadJson();
        Assert.Equal(1, json.RootElement.GetProperty("second").GetInt32());
        Assert.Equal("test", ((KismetDataRecord)sightings[2]).Type);
    }

    [Fact]
    public void Building_the_index_reports_its_progress_and_can_be_canceled() {
        using KismetLog log = Open(OldDevices, Packets, Device("BTLE", "BTLE Device", "{}"), Packet(1, "BTLE", Address));
        using CancellationTokenSource canceled = new();
        canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() => log.BuildSightingIndex(cancellationToken: canceled.Token));
        Assert.False(log.Notes.ContainsKey("unlinked_sightings"));

        Progress progress = new();
        log.BuildSightingIndex(progress, TestContext.Current.CancellationToken);

        Assert.Equal(1, progress.Last);
        Assert.Single(Assert.Single(log.Devices).Sightings);
    }

    [Fact]
    public void The_contents_of_packets_have_to_be_asked_for() {
        string file = _folder.Database(OldDevices + Packets + Packet(1, "BTLE", Address));
        using KismetLog closed = KismetLog.Open(file);
        using KismetLog open = KismetLog.Open(file, new KismetLogOptions { AllowPacketContents = true });

        Assert.Throws<InvalidOperationException>(Assert.Single(closed.Packets).ReadBytes);
        Assert.Equal([1, 2, 3], Assert.Single(open.Packets).ReadBytes());
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(0)]
    public void Sightings_need_an_open_log(long memory) {
        KismetLog log = KismetLog.Open(
            _folder.Database(OldDevices + Packets + Device("BTLE", "BTLE Device", "{}") + Packet(1, "BTLE", Address) + Packet(2, "BTLE", Address)),
            new KismetLogOptions { AllowPacketContents = true, SightingIndexMemory = memory });
        KismetDevice device = Assert.Single(log.Devices);
        using IEnumerator<KismetSighting> sightings = device.Sightings.GetEnumerator();
        Assert.True(sightings.MoveNext());

        log.Dispose();

        Assert.Equal(new Instant(1772366401005), sightings.Current.Time);
        Assert.Throws<ObjectDisposedException>(((KismetPacket)sightings.Current).ReadBytes);
        Assert.Throws<ObjectDisposedException>(() => sightings.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => device.Sightings.Count());
        Assert.Throws<ObjectDisposedException>(() => log.BuildSightingIndex(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>The records of the existing reader have them, too.</summary>
    [Fact]
    public void An_alert_has_what_Kismet_warned_about() {
        using KismetLog log = Open(OldDevices, Alerts, Alert("""
            {"kismet.alert.text":"Too many","kismet.alert.class":"DENIAL","kismet.alert.severity":10,"kismet.alert.source_mac":"02:00:00:00:00:0B",
             "kismet.alert.dest_mac":"FF:FF:FF:FF:FF:FF","kismet.alert.other_mac":"00:00:00:00:00:00","kismet.alert.channel":"6","kismet.alert.frequency":2437000}
            """));

        KismetAlert alert = Assert.Single(log.Alerts);

        Assert.Equal(("DEAUTHFLOOD", "Too many", "DENIAL", KismetAlertSeverity.Medium), (alert.Header, alert.Text, alert.Class, alert.Severity));
        Assert.Equal((new Instant(1772366400005), $"IEEE802.11/{Address.ToLowerInvariant()}"), (alert.Time, alert.DeviceId?.ToString()));
        Assert.Equal(("02:00:00:00:00:0b", "ff:ff:ff:ff:ff:ff", null), (alert.Source?.ToString(), alert.Destination?.ToString(), alert.Other));
        Assert.Equal(("6", 2437, GeoPoint.TryCreate(10, 20)), (alert.Channel, alert.FrequencyMhz, alert.Position?.Point));
    }

    [Fact]
    public void A_damaged_alert_keeps_what_its_row_says_and_is_counted_once() {
        using KismetLog log = Open(OldDevices, Alerts, Alert("damaged"), Alert("{\"kismet.alert.severity\":7}"));

        Assert.Equal(["DEAUTHFLOOD", "DEAUTHFLOOD"], log.Alerts.Select(a => a.Header));
        Assert.Equal([null, ""], log.Alerts.Select(a => a.Text));
        Assert.All(log.Alerts, a => Assert.Null(a.Severity));
        Assert.Equal(1, log.Notes["unreadable_alerts"]);
    }

    [Fact]
    public void Messages_and_snapshots_come_in_the_order_of_the_file() {
        using KismetLog log = Open(OldDevices,
            "CREATE TABLE messages (ts_sec INT, lat REAL, lon REAL, msgtype TEXT, message TEXT);",
            "INSERT INTO messages VALUES (1772366401, 10, 20, 'INFO', 'Started'), (1772366400, 0, 0, '', 'Found');",
            "CREATE TABLE snapshots (ts_sec INT, ts_usec INT, lat REAL, lon REAL, snaptype TEXT, json BLOB);",
            "INSERT INTO snapshots VALUES (1772366400, 5000, 10, 20, 'GPS', CAST('{\"a\":1}' AS BLOB)), (1772366401, 0, 0, 0, 'POI', '');");

        Assert.Equal(
            [
                new KismetMessage(new Instant(1772366401000), "INFO", "Started", new KismetPosition(GeoPoint.TryCreate(10, 20)!, null)),
                new KismetMessage(new Instant(1772366400000), string.Empty, "Found", null),
            ],
            log.Messages);
        List<KismetSnapshot> snapshots = [.. log.Snapshots];
        Assert.Equal([("GPS", new Instant(1772366400005), true), ("POI", new Instant(1772366401000), false)],
            snapshots.Select(s => (s.Type, s.Time!.Value, s.Position is not null)));
        using (JsonDocument json = snapshots[0].ReadJson()) {
            Assert.Equal(1, json.RootElement.GetProperty("a").GetInt32());
        }

        Assert.Throws<ImportFormatException>(snapshots[1].ReadJson);
        log.Dispose();
        Assert.Throws<ObjectDisposedException>(snapshots[0].ReadJson);
        Assert.Throws<ObjectDisposedException>(() => log.Messages.ToList());
    }

    [Fact]
    public void A_log_without_alerts_messages_and_snapshots_has_none() {
        using KismetLog log = Open(OldDevices);

        Assert.Empty(log.Alerts);
        Assert.Empty(log.Messages);
        Assert.Empty(log.Snapshots);
    }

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

    private static string Packet(
        int second, string phy, string source, int error = 0, int signal = -50, string position = "10, 20, 100", string reported = "0, 0, 0",
        string content = "010203", int linkType = 276) =>
        $"INSERT INTO packets VALUES ({1772366400 + second}, 5000, '{phy}', '{source}', '02:00:00:00:00:FF', '', 1090000, '0', {position}, {reported}, 3, {signal}, 'radio-1', {linkType}, x'{content}', {error}, 'A B', 42);\n";

    private static string Alert(string json) =>
        $"INSERT INTO alerts VALUES (1772366400, 5000, 'IEEE802.11', '{Address}', 10, 20, 'DEAUTHFLOOD', CAST('{json}' AS BLOB));";

    private static string Record(int second, string phy, string address, string source = "radio-1") =>
        $$"""INSERT INTO data VALUES ({{1772366400 + second}}, 5000, '{{phy}}', '{{address}}', 10, 20, 100, '{{source}}', 'test', '{"second":{{second}}}');""";

    private sealed class Progress : IProgress<double> {
        public double Last { get; private set; }

        public void Report(double value) => Last = value;
    }
}
