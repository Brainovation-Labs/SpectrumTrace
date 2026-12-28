using System.Text;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

public sealed class KmlTests : IDisposable {
    private const string App = """
        <Placemark><name> Café &#x1;</name><description><![CDATA[Network ID: 02:00:00:00:00:0A
        Encryption: WPA2
        Capabilities: [WPA2-PSK-CCMP][ESS]
        Timestamp: 1770000000000
        Frequency: 2437
        Signal: -61
        Type: WIFI]]></description><Point><coordinates>-45.25,12.5,0</coordinates></Point></Placemark>
        """;

    private const string Net = """
        <Placemark><name>(no SSID)</name><description>Network ID: 02:00:00:00:00:0BEncryption: WPA2Time: 2026-02-02T02:40:00-07:00Signal: -70Accuracy: 7Type: WIFI</description><Point><coordinates>-45.25,12.5</coordinates></Point></Placemark>
        """;

    private readonly TestFolder _folder = new();

    [Fact]
    public void An_export_of_the_wigle_app_is_a_summary() {
        (string format, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Text(Kml(Folder("Wifi Networks", App))));

        Assert.Equal("kml", format);
        SourceRecord record = Assert.Single(records);
        Assert.Equal(("P1", "WIFI", "02:00:00:00:00:0A", "Wifi Networks"), (record.Key, record.RadioType, record.Identifier, record.Session));
        Assert.Equal((12.5, -45.25, -61), (record.Latitude, record.Longitude, record.Signal));
        Assert.Equal((2437, 6), (record.FrequencyMhz, record.Channel));
        Assert.Equal(new Instant(1_770_000_000_000), record.ObservedAt);
        Assert.Equal((ObservationKind.SourceSummary, PositionSubject.Receiver), (record.Kind, record.PositionOf));
        Assert.StartsWith(" Café ", record.Fields.Single(f => f.Name == "name").Value, StringComparison.Ordinal);
        Assert.Equal(1, notes["placemarks_wigle_app_export"]);
        Assert.Equal(("wigle_app_export", true, false), (record.Layout, record.IsChannelDerived, record.LacksOffset));
    }

    [Fact]
    public void An_export_of_the_wigle_app_gives_services_and_roaming_partners_as_written() {
        const string Services = "0000feed-0000-1000-8000-00805f9b34fb 0000fd5a-0000-1000-8000-00805f9b34fb";
        string bluetooth = App.Replace("Type: WIFI", $"ManufacturerId: 76\nService: {Services}\nType: BLE", StringComparison.Ordinal);
        string wifi = App.Replace("Type: WIFI", "RoamingCOIs: 5A03BA0000\nType: WIFI", StringComparison.Ordinal);
        string without = App.Replace("Type: WIFI", "ManufacturerId: 0\nService: \nType: BLE", StringComparison.Ordinal);

        (_, List<SourceRecord> records, _) = TestFolder.Read(_folder.Text(Kml(bluetooth + wifi + without)));

        Assert.Contains(new SourceField("service", Services), records[0].Fields);
        Assert.Contains(new SourceField("manufacturer_id", "76"), records[0].Fields);
        Assert.Contains(new SourceField("rcois", "5A03BA0000"), records[1].Fields);
        Assert.DoesNotContain(records[2].Fields, f => f.Name is "service" or "rcois" or "manufacturer_id");
    }

    /// <summary>The WiGLE app says that its files are UTF-8, but they aren't.</summary>
    [Fact]
    public void Characters_that_are_latin_instead_of_utf8_are_kept() {
        byte[] file = Encoding.Latin1.GetBytes(Kml(App));

        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Bytes(file));

        Assert.StartsWith(" Café ", records[0].Fields.Single(f => f.Name == "name").Value, StringComparison.Ordinal);
        Assert.Equal(1, notes["latin_characters"]);

        // This byte stands for no printable character in either encoding.
        Assert.Equal(1, TestFolder.Read(_folder.Bytes(Encoding.Latin1.GetBytes(Kml(App + "\u0081")))).Notes["unreadable_characters"]);
    }

    [Fact]
    public void A_download_from_wigle_net_has_utc_times_and_positions_of_transmitters() {
        SourceRecord record = Assert.Single(TestFolder.Read(_folder.Text(Kml(Net))).Records);

        Assert.Equal("02:00:00:00:00:0B", record.Identifier);
        Assert.Equal(new Instant(1_770_000_000_000), record.ObservedAt); // The offset it states is the server's.
        Assert.Equal("2026-02-02T02:40:00-07:00", record.WrittenTime);
        Assert.Equal(PositionSubject.Transmitter, record.PositionOf);
        Assert.Contains(new SourceField("name", string.Empty), record.Fields);
        Assert.Equal(("wigle_net_download", false), (record.Layout, record.LacksOffset));
    }

    [Fact]
    public void A_site_survey_has_one_placemark_per_sighting() {
        SourceRecord record = Assert.Single(TestFolder.Read(_folder.Text(Kml(Folder("02:00:00:00:00:0c",
            "<Placemark><name>2026-02-01T19:40:00-07:00-66</name><Point><coordinates>-45.25,12.5</coordinates></Point></Placemark>")))).Records);

        Assert.Equal(("02:00:00:00:00:0c", -66, ObservationKind.RawEncounter), (record.Identifier, record.Signal, record.Kind));
        Assert.Equal(new Instant(1_770_000_000_000), record.ObservedAt);
        Assert.Equal("wigle_site_survey", record.Layout);
    }

    [Theory]
    [InlineData(1, ObservationKind.SourceSummary)]
    [InlineData(2, ObservationKind.RawEncounter)]
    public void Another_programs_file_is_a_summary_if_it_lists_every_device_once(int times, ObservationKind expected) {
        const string Placemark = """
            <Placemark><name>x</name><ExtendedData><Data name="BSSID"><value>02-00-00-00-00-0D</value></Data><Data name="rssi"><value>-48.6</value></Data>
            <Data name="ssid"><value>Office</value></Data><Data name="Time"><value>2026-02-01 19:40:00</value></Data></ExtendedData></Placemark>
            """;
        string file = _folder.Text(Kml(string.Concat(Enumerable.Repeat(Placemark, times))));

        List<SourceRecord> records = TestFolder.Read(file, "America/Denver").Records;

        Assert.Equal(times, records.Count);
        Assert.All(records, r => Assert.Equal((expected, -49, "WIFI"), (r.Kind, r.Signal, r.RadioType)));
        Assert.Equal(new Instant(1_770_000_000_000), records[0].ObservedAt);
        Assert.Equal(TimeIssue.TimeZoneUnknown, TestFolder.Read(file).Records[0].TimeIssue);
    }

    [Fact]
    public void A_placemark_without_a_device_is_kept_as_a_problem() {
        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Text(Kml("<Placemark><name>Home</name></Placemark>" + App)));

        Assert.NotNull(records[0].Problem);
        Assert.Contains("Home", records[0].Raw, StringComparison.Ordinal);
        Assert.Null(records[1].Problem);
        Assert.Equal(1, notes["placemarks_without_device"]);
    }

    [Fact]
    public void The_layout_of_most_placemarks_is_reported() {
        using ICaptureReader reader = new KmlImporter().Open(_folder.Text(Kml(App + Net + Net)), new ImportOptions());

        Assert.Equal("wigle_net_download", reader.DescribeSession("any")["layout"]);
    }

    [Fact]
    public void The_kml_file_in_a_kmz_archive_is_read() {
        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Archive(("files/icon.png", "x"), ("doc.KML", Kml(App))));

        Assert.Equal("kmz", format);
        Assert.Equal("02:00:00:00:00:0A", Assert.Single(records).Identifier);
    }

    [Fact]
    public void An_archive_with_several_captures_is_no_kmz_file() {
        IFormatDetector detector = CaptureFormats.Detector;

        Assert.Null(detector.Detect(_folder.Archive(("a.kml", Kml(App)), ("b.kml", Kml(Net)))));
        Assert.Null(detector.Detect(_folder.Archive(("a.kml", Kml(App)), ("b.csv", TestFolder.WigleHeader))));
        Assert.Null(detector.Detect(_folder.Archive(("readme.txt", "x"))));
        Assert.Null(detector.Detect(_folder.Text("PK\u0003\u0004 but nothing more")));
    }

    public void Dispose() => _folder.Dispose();

    private static string Kml(string content) =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><kml xmlns=\"http://www.opengis.net/kml/2.2\"><Document>{content}</Document></kml>";

    private static string Folder(string name, string content) => $"<Folder><name>{name}</name>{content}</Folder>";
}
