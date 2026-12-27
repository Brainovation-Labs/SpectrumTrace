using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Importers.Tests;

public sealed class KismetTests : IDisposable {
    private const string Schema =
        """
        CREATE TABLE packets (ts_sec INT, ts_usec INT, phyname TEXT, sourcemac TEXT, frequency REAL, lat REAL, lon REAL,
                              alt REAL, signal INT, datasource TEXT, error INT);
        CREATE TABLE devices (first_time INT, last_time INT, devkey TEXT, phyname TEXT, devmac TEXT, strongest_signal INT,
                              avg_lat REAL, avg_lon REAL, type TEXT, device BLOB);
        CREATE TABLE datasources (uuid TEXT, typestring TEXT, name TEXT, interface TEXT);
        INSERT INTO datasources VALUES ('radio-1', 'linuxwifi', 'Roof', 'wlan0');
        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Every_packet_with_a_position_is_a_record_when_nothing_is_combined() {
        string file = Capture(Packet(0, "01", 10, -50), Packet(1, "01", 0, -50, longitude: 0), Packet(2, "01", 10, 0), Packet(3, "01", 10, -50, error: 1));

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        Assert.Equal(["P1", "P3"], records.Select(r => r.Key));
        Assert.Equal((ObservationKind.RawEncounter, "radio-1", 2437, 6), (records[0].Kind, records[0].Session, records[0].FrequencyMhz, records[0].Channel));
        Assert.Equal(-50, records[0].Signal);
        Assert.Null(records[1].Signal); // Kismet writes 0 when the radio reported nothing.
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
                               "dot11.device.probed_ssid_map":{"1":{"dot11.probedssid.ssid":"Home"}}}}'),
            (1772366400, 1772366460, 'k2', 'Bluetooth', '02:00:00:00:00:02', 0, 10.5, 20.5, 'BTLE',
             '{"kismet.device.base.name":"02:00:00:00:00:02","bluetooth.device":{"bluetooth.device.txpower":0,"bluetooth.device.service_uuid_vec":["fe9f"]}}'),
            (1772366400, 1772366460, 'k3', 'RTL433', '02:00:00:00:00:03', 0, 0, 0, 'Sensor', 'not json');
            """);

        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(file, 1);

        SourceRecord wifi = records[1];
        Assert.Equal(("D1", ObservationKind.SourceSummary, "IEEE802.11/Wi-Fi AP", 9), (wifi.Key, wifi.Kind, wifi.RadioType, wifi.PacketCount));
        Assert.Null(wifi.Latitude); // Its packets have positions, which are better than an average.
        Assert.Contains(new SourceField("ssid", "Cafe"), wifi.Fields);
        Assert.Contains(new SourceField("probed_ssid", "Home"), wifi.Fields);
        Assert.Equal(new Instant(1772366400000), wifi.ObservedAt);

        SourceRecord bluetooth = records[2];
        Assert.Equal(("Bluetooth/BTLE", 10.5), (bluetooth.RadioType, bluetooth.Latitude));
        Assert.Equal([new("type", "BTLE"), new("service_uuid", "fe9f")], bluetooth.Fields);

        Assert.Contains(new SourceField("phy", "RTL433"), records[3].Fields);
        Assert.Equal(1, notes["unreadable_device_details"]);
    }

    [Fact]
    public void A_session_is_described_by_its_receiver() {
        using ICaptureReader reader = new KismetImporter().Open(Capture(), new ImportOptions());

        Assert.Equal("wlan0", reader.DescribeSession("radio-1")["interface"]);
        Assert.Empty(reader.DescribeSession("devices"));
    }

    private static string Packet(int second, string device, double latitude, int signal, double longitude = 20, int error = 0) =>
        FormattableString.Invariant(
            $"INSERT INTO packets VALUES ({1772366400 + second}, 0, 'IEEE802.11', '02:00:00:00:00:{device}', 2437000, {latitude}, {longitude}, 100, {signal}, 'radio-1', {error});\n");

    private static (List<SourceRecord> Records, IReadOnlyDictionary<string, long> Notes) Read(string file, int reduction) {
        using ICaptureReader reader = new KismetImporter().Open(file, new ImportOptions(reduction));
        return ([.. reader.Read()], reader.Notes);
    }

    private string Capture(params string[] packets) => _folder.Database(Schema + string.Concat(packets));
}
