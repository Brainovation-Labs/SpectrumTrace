using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Importers.Tests;

public sealed class KismetTests : IDisposable {
    private const string Schema =
        """
        CREATE TABLE packets (ts_sec INT, ts_usec INT, phyname TEXT, sourcemac TEXT, frequency REAL, lat REAL, lon REAL,
                              alt REAL, signal INT, datasource TEXT, dlt INT, packet BLOB, error INT);
        CREATE TABLE devices (first_time INT, last_time INT, devkey TEXT, phyname TEXT, devmac TEXT, strongest_signal INT,
                              avg_lat REAL, avg_lon REAL, type TEXT, device BLOB);
        CREATE TABLE datasources (uuid TEXT, typestring TEXT, name TEXT, interface TEXT);
        INSERT INTO datasources VALUES ('radio-1', 'linuxwifi', 'Roof', 'wlan0');
        """;

    private const string FromAccessPoint = "80000000FFFFFFFFFFFF0200000000{0}0200000000{0}0000";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Every_packet_is_a_record_when_nothing_is_combined() {
        string file = Capture(Packet(0, "01", 10, -50), Packet(1, "01", 0, -50, longitude: 0), Packet(2, "01", 10, 0), Packet(3, "01", 10, -50, error: 1));

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        Assert.Equal(["P1", "P2", "P3"], records.Select(r => r.Key));
        Assert.Equal((null, null), (records[1].Latitude, records[1].Longitude)); // Kismet had no position.
        Assert.Equal((ObservationKind.RawEncounter, "radio-1", 2437, 6), (records[0].Kind, records[0].Session, records[0].FrequencyMhz, records[0].Channel));
        Assert.Equal(-50, records[0].Signal);
        Assert.Null(records[2].Signal); // Kismet writes 0 when the radio reported nothing.
        Assert.Equal((1, 1), (notes["packets_without_position"], notes["damaged_packets"]));
    }

    [Fact]
    public void Combined_packets_keep_the_strongest_signal_and_average_the_rest() {
        // Two devices take turns, so consecutive means consecutive for one device, not in the file.
        string file = Capture(
            Packet(0, "01", 10.0, -40), Packet(0, "02", 50, -90), Packet(1, "01", 10.2, -50), Packet(1, "02", 50, -90),
            Packet(2, "01", 10.4, 0));

        (List<SourceRecord> records, _) = Read(file, 2);

        Assert.Equal(["G2:1", "G2:2", "G2:5"], records.Select(r => r.Key));
        Assert.Equal((2, 2, 1), (records[0].PacketCount, records[1].PacketCount, records[2].PacketCount));
        Assert.Equal(10.1, records[0].Latitude!.Value, 9);
        Assert.Equal(-40, records[0].Signal);
        Assert.Equal(-42.6, records[0].SignalMean!.Value, 1); // The mean of 1e-4 and 1e-5 mW, not of -40 and -50.
        Assert.Equal(1000, records[0].WindowEnd!.Value.UnixMilliseconds - records[0].ObservedAt!.Value.UnixMilliseconds);
        Assert.Null(records[2].Signal);
    }

    [Fact]
    public void Packets_far_apart_in_time_are_never_combined() {
        string file = Capture(Packet(0, "01", 10, -50), Packet(3600, "01", 11, -50), Packet(3601, "01", 11, -50));

        (List<SourceRecord> records, _) = Read(file, 5);

        Assert.Equal([10, 11], records.Select(r => r.Latitude));
        Assert.Equal([1, 2], records.Select(r => r.PacketCount));
    }

    /// <summary>Kismet names the machine behind an access point as the source, but that was never on the air.</summary>
    [Fact]
    public void A_frame_belongs_to_the_radio_that_sent_it() {
        const string PassedOn = "08020000020000000001020000000002AABBCCDDEEFF0000";
        const string ToAccessPoint = "08010000020000000002020000000001FFFFFFFFFFFF0000";
        const string Acknowledgement = "D4000000020000000001";
        string file = Capture(
            Frame(0, PassedOn), Frame(1, ToAccessPoint), Frame(2, Acknowledgement), Frame(3, "8000"), Frame(4, PassedOn, linkType: 1),
            Frame(5, "00000800000000000000", linkType: 127), Frame(6, "0000080000000000" + PassedOn, linkType: 127));

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        Assert.Equal(["P1 02:00:00:00:00:02", "P2 02:00:00:00:00:01", "P7 02:00:00:00:00:02"], records.Select(r => $"{r.Key} {r.Identifier}"));
        Assert.Equal([new SourceField("associated_bssid", "02:00:00:00:00:02")], records[1].Fields);
        Assert.Equal((1, 2, 1), (notes["frames_without_sender"], notes["damaged_packets"], notes["unsupported_packets"]));
    }

    /// <summary>Newer devices use a bit of their address to announce their bandwidth in a request to send.</summary>
    [Fact]
    public void The_bandwidth_flag_is_not_part_of_the_senders_address() {
        (List<SourceRecord> records, _) = Read(Capture(Frame(0, "B4000000020000000001030000000002")), 1);

        Assert.Equal("02:00:00:00:00:02", Assert.Single(records).Identifier);
    }

    [Fact]
    public void A_frame_that_breaks_off_is_damaged_and_never_misread() {
        const string Beacon = "80000000FFFFFFFFFFFF020000000001";
        string file = Capture([.. Enumerable.Range(1, Beacon.Length / 2).Select(length => Frame(length, Beacon[..(length * 2)]))]);

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        Assert.Equal("02:00:00:00:00:01", Assert.Single(records).Identifier);
        Assert.Equal((Beacon.Length / 2) - 1, notes["damaged_packets"]);
    }

    [Fact]
    public void Packets_with_and_without_a_position_are_never_combined() {
        string file = Capture(Packet(0, "01", 10, -50), Packet(1, "01", 0, -50, longitude: 0), Packet(2, "01", 0, -50, longitude: 0));

        Assert.Equal([(10.0, 1), (null, 2)], Read(file, 5).Records.Select(r => (r.Latitude, r.PacketCount)));
    }

    [Fact]
    public void The_file_says_which_version_wrote_it_and_when_it_started() {
        string file = Capture(
            "CREATE TABLE KISMET (kismet_version TEXT, db_version INT); INSERT INTO KISMET VALUES ('2025.09.0', 10);",
            "CREATE TABLE messages (ts_sec INT); INSERT INTO messages VALUES (1772366400), (1772366300);", Packet(0, "01", 10, -50));
        using ICaptureReader reader = new KismetImporter().Open(file, new ImportOptions());

        Assert.Equal(
            new Dictionary<string, string> { ["sightings"] = "1", ["kismet_version"] = "2025.09.0", ["format_version"] = "10", ["first_message"] = "1772366300" },
            reader.Details);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void Reading_twice_gives_the_same_records_and_loses_no_packet(int reduction) {
        Random random = new(7);
        string file = Capture([.. Enumerable.Range(0, 500).Select(i =>
            Packet(i * random.Next(3), $"{random.Next(12):x2}", 10 + random.NextDouble(), -random.Next(30, 90)))]);

        (List<SourceRecord> first, _) = Read(file, reduction);
        (List<SourceRecord> second, _) = Read(file, reduction);

        Assert.Equal(first.Select(Describe), second.Select(Describe));
        Assert.Equal(first.Count, first.Select(r => r.Key).Distinct().Count());
        Assert.Equal(500, first.Sum(r => r.PacketCount ?? 1));
        Assert.All(first, r => Assert.InRange(r.PacketCount ?? 1, 1, reduction));

        static string Describe(SourceRecord r) => $"{r.Key} {r.Identifier} {r.ObservedAt} {r.Latitude} {r.Signal} {r.SignalMean} {r.PacketCount}";
    }

    [Fact]
    public void Each_device_gets_a_summary_with_what_only_the_device_list_knows() {
        string file = _folder.Database(Schema + Packet(0, "01", 10, -50) +
            """
            INSERT INTO devices VALUES
            (1772366400, 1772366460, 'k1', 'IEEE802.11', '02:00:00:00:00:01', -48, 10.5, 20.5, 'Wi-Fi AP',
             '{"kismet.device.base.name":"Cafe","kismet.device.base.frequency":2437000,"kismet.device.base.packets.total":9,
               "dot11.device":{"dot11.device.advertised_ssid_map":[{"dot11.advertisedssid.ssid":"Cafe","dot11.advertisedssid.crypt_string":"WPA2 WPA2-PSK AES-CCMP","dot11.advertisedssid.cloaked":0}],
                               "dot11.device.last_beaconed_ssid_record":{"dot11.advertisedssid.ssid":"Cafe 2","dot11.advertisedssid.crypt_string":"Open"},
                               "dot11.device.probed_ssid_map":{"1":{"dot11.probedssid.ssid":"Home"}}}}'),
            (1772366400, 1772366460, 'k2', 'Bluetooth', '02:00:00:00:00:02', 0, 10.5, 20.5, 'BTLE',
             '{"kismet.device.base.name":"02:00:00:00:00:02","kismet.device.base.commonname":"Tag","bluetooth.device":{"bluetooth.device.txpower":0,"bluetooth.device.service_uuid_vec":["fe9f"]}}'),
            (1772366400, 1772366460, 'k3', 'RTL433', '02:00:00:00:00:03', 0, 0, 0, 'Sensor', 'not json');
            """);

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        SourceRecord wifi = records[1];
        Assert.Equal(("D1", ObservationKind.SourceSummary, "IEEE802.11/Wi-Fi AP", 9), (wifi.Key, wifi.Kind, wifi.RadioType, wifi.PacketCount));
        Assert.Null(wifi.Latitude); // Its packets have positions, which are better than an average.
        Assert.Contains(new SourceField("ssid", "Cafe"), wifi.Fields);
        Assert.Contains(new SourceField("probed_ssid", "Home"), wifi.Fields);
        Assert.Contains(new SourceField("last_ssid", "Cafe 2"), wifi.Fields);
        Assert.Contains(new SourceField("last_crypt", "Open"), wifi.Fields);
        Assert.Equal(new Instant(1772366400000), wifi.ObservedAt);

        SourceRecord bluetooth = records[2];
        Assert.Equal(("Bluetooth/BTLE", 10.5), (bluetooth.RadioType, bluetooth.Latitude));
        Assert.Equal([new("type", "BTLE"), new("common_name", "Tag"), new("service_uuid", "fe9f")], bluetooth.Fields);

        Assert.Contains(new SourceField("phy", "RTL433"), records[3].Fields);
        Assert.Equal(1, notes["unreadable_device_details"]);

        // Whoever needs the names before the packets can have them.
        using ICaptureReader reader = new KismetImporter().Open(file, new ImportOptions());
        Assert.Equal(records.Skip(1).Select(r => r.Key), reader.ReadDevices().Select(r => r.Key));
    }

    [Fact]
    public void Other_radios_are_identified_by_what_they_send_and_not_by_the_address_that_Kismet_makes_up() {
        string file = _folder.Database(Schema + "CREATE TABLE data (ts_sec INT); INSERT INTO data VALUES (1), (2);" +
            Device("ADSB", "Airplane", """{"adsb.device":{"adsb.device.icao":"A1B2C3","adsb.device.callsign":"TEST123"}}""") +
            Device("RFSENSOR", "Sensor", """{"sensor.device":{"sensor.device.common":{"sensor.device.model":"Acme-7","sensor.device.id":"7"},"sensor.device.thermometer":{"sensor.device.temperature":21.5},"sensor.device.tpms":{"sensor.device.tpms.pressure_kpa":0}}}""") +
            Device("802.15.4", "Zigbee router", """{"802154.device":{"802154.device.pan_id":4660,"802154.device.short_addr":65535,"802154.device.network_type":"Zigbee"}}""") +
            Device("UAV", "DJI UAV", """{"kismet.device.base.phyname":"UAV","uav.device":{"uav.serialnumber":"TEST0SERIAL","uav.model":"M"}}""") +
            Device("IEEE802.11", "Drone / UAV", """{"kismet.device.base.phyname":"IEEE802.11","uav.device":{"uav.serialnumber":"TEST0SERIAL","uav.remoteid":{"uav.remoteid.operator_id":"OP1"}}}""") +
            Device("Cellular", "Cell", """{"cellular.device":{"cellular.cell.mcc":"001","cellular.cell.mnc":"01","cellular.cell.tac":12,"cellular.cell.cellid":345,"cellular.cell.rat":"LTE"}}""") +
            Device("Cellular", "Cell (Partial)", """{"cellular.device":{"cellular.cell.pci":7,"cellular.cell.rat":"NR"}}""") +
            Device("Z-Wave", "Z-Wave Node", "[]"));

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        const string MadeUp = "02:00:00:00:00:09";
        Assert.Equal(["a1b2c3", MadeUp, MadeUp, "TEST0SERIAL", MadeUp, "001-01-12-345", null, MadeUp], records.Select(r => r.Identifier));
        Assert.Equal(
            ["aircraft", "sensor", "ieee802154.zigbee", "drone", "wifi", "cellular.lte", "cellular.nr", "other"],
            records.Select(r => BuiltInCatalog.Catalog.FromSource(r.RadioType).Code.Value));
        Assert.Contains(new SourceField("callsign", "TEST123"), records[0].Fields);
        Assert.Equal(["type", "model", "id", "temperature", "phy"], records[1].Fields.Select(f => f.Name));
        Assert.Equal(["type", "pan_id", "network_type", "phy"], records[2].Fields.Select(f => f.Name));
        Assert.Contains(new SourceField("uav_operator_id", "OP1"), records[4].Fields);
        Assert.Equal(2, notes["messages_not_read"]);
    }

    [Theory]
    [InlineData(false, PositionSubject.Unknown)]
    [InlineData(true, PositionSubject.Receiver)]
    public void Older_versions_mix_the_positions_of_aircraft_with_those_of_the_receiver(bool isNew, PositionSubject expected) {
        string column = isNew ? "ALTER TABLE devices ADD COLUMN reported_avg_lat REAL;" : string.Empty;
        string file = _folder.Database(Schema + Device("ADSB", "Airplane", "{}") + Device("IEEE802.11", "Wi-Fi AP", "{}") + column);

        Assert.Equal([expected, PositionSubject.Receiver], Read(file, 1).Records.Select(r => r.PositionOf));
    }

    [Fact]
    public void A_session_is_described_by_its_receiver() {
        using ICaptureReader reader = new KismetImporter().Open(Capture(), new ImportOptions());

        Assert.Equal("wlan0", reader.DescribeSession("radio-1")["interface"]);
        Assert.Empty(reader.DescribeSession("devices"));
    }

    private static string Device(string phy, string type, string details) =>
        $"INSERT INTO devices VALUES (1772366400, 1772366460, 'k', '{phy}', '02:00:00:00:00:09', 0, 10.5, 20.5, '{type}', '{details}');\n";

    private static string Packet(int second, string device, double latitude, int signal, double longitude = 20, int error = 0) =>
        FormattableString.Invariant(
            $"INSERT INTO packets VALUES ({1772366400 + second}, 0, 'IEEE802.11', '02:00:00:00:00:{device}', 2437000, {latitude}, {longitude}, 100, {signal}, 'radio-1', 105, x'{FromAccessPoint.Replace("{0}", device, StringComparison.Ordinal)}', {error});\n");

    private static string Frame(int second, string frame, int linkType = 105) =>
        $"INSERT INTO packets VALUES ({1772366400 + second}, 0, 'IEEE802.11', 'AA:BB:CC:DD:EE:FF', 2437000, 10, 20, 100, -50, 'radio-1', {linkType}, x'{frame}', 0);\n";

    private static (List<SourceRecord> Records, IReadOnlyDictionary<string, long> Notes) Read(string file, int reduction) {
        using ICaptureReader reader = new KismetImporter().Open(file, new ImportOptions(reduction));
        return ([.. reader.Read()], reader.Notes);
    }

    private string Capture(params string[] packets) => _folder.Database(Schema + string.Concat(packets));
}
