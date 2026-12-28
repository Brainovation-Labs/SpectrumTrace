using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Importers.Tests;

public sealed class WigleTests : IDisposable {
    private const string Tail = "[WPA2-PSK-CCMP][ESS],2026-03-01 12:00:00,6,2437,-60,10.5,20.5,100.5,4.5,,,WIFI";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_csv_row_becomes_a_record(bool compressed) {
        string content = TestFolder.WigleHeader + "02:00:00:00:00:01,Cafe," + Tail + "\n";

        SourceRecord record = Assert.Single(ReadCsv(compressed ? _folder.Compressed(content) : _folder.Text(content)));

        Assert.Equal("R1", record.Key);
        Assert.Equal("WIFI", record.RadioType);
        Assert.Equal(Instant.From(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero)), record.ObservedAt);
        Assert.Equal((10.5, 20.5, 100.5, 4.5), (record.Latitude, record.Longitude, record.AltitudeMeters, record.AccuracyMeters));
        Assert.Equal((-60, 2437, 6), (record.Signal, record.FrequencyMhz, record.Channel));
        Assert.Contains(new SourceField("SSID", "Cafe"), record.Fields);
    }

    /// <summary>The format says that its times are UTC. A time that states its offset is converted.</summary>
    [Theory]
    [InlineData("2026-03-01 12:00:00", 0)]
    [InlineData("2026-03-01 12:00:00.250", 250)]
    [InlineData("2026-03-01 12:00:00Z", 0)]
    [InlineData("2026-03-01 05:00:00-07:00", 0)]
    [InlineData("2026-03-01T17:30:00.5+05:30", 500)]
    public void Times_become_utc(string written, int milliseconds) {
        SourceRecord record = Assert.Single(ReadCsv(_folder.Text(
            TestFolder.WigleHeader + $"02:00:00:00:00:01,Cafe,[ESS],{written},6,2437,-60,10,20,0,5,,,WIFI\n")));

        Assert.Equal(Instant.From(new DateTimeOffset(2026, 3, 1, 12, 0, 0, milliseconds, TimeSpan.Zero)), record.ObservedAt);
    }

    /// <summary>Set aside and counted in the report instead of guessed.</summary>
    [Theory]
    [InlineData("2026-03-01 12:00:00 MST")]
    [InlineData("03/01/2026 12:00")]
    [InlineData("1970-01-01 00:00:00")]
    public void A_time_that_can_not_be_placed_is_not_guessed(string written) => Assert.Null(Assert.Single(ReadCsv(_folder.Text(
        TestFolder.WigleHeader + $"02:00:00:00:00:01,Cafe,[ESS],{written},6,2437,-60,10,20,0,5,,,WIFI\n"))).ObservedAt);

    [Theory]
    [InlineData("\"a, \"\"b\"\"\"", "a, \"b\"")]
    [InlineData("\"two\nlines\"", "two\nlines")]
    [InlineData("\"old\rmac\"", "old\rmac")]
    [InlineData("nul\0name", "nulname")]
    [InlineData("in\"side", "in\"side")]
    public void Unusual_network_names_survive(string written, string expected) {
        List<SourceRecord> records = ReadCsv(_folder.Text(
            TestFolder.WigleHeader + $"02:00:00:00:00:01,{written},{Tail}\r\n02:00:00:00:00:02,Next,{Tail}\r\n"));

        Assert.Equal([expected, "Next"], records.Select(r => r.Fields.Single(f => f.Name == "SSID").Value));
    }

    /// <summary>
    /// Wardrive Go also exports devices that aren't networks, and puts the brand in the column for the name if it knows
    /// one. Other texts without security are the names of networks whose security it didn't catch.
    /// </summary>
    [Theory]
    [InlineData("WardriveGo-1.0", "Ring", "", "WIFI", "notable_maker")]
    [InlineData("WardriveGo-1.0", "Ring", "[ESS]", "WIFI", "SSID")]
    [InlineData("WardriveGo-1.0", "Ringing Rocks Inn", "", "WIFI", "SSID")]
    [InlineData("WardriveGo-1.0", "Nest", "Misc [LE]", "BLE", "SSID")]
    [InlineData("WardriveGo-1.0", "Ring", "", "BLE", "notable_maker")]
    [InlineData("2.111", "Ring", "", "WIFI", "SSID")]
    public void A_brand_in_place_of_a_name_is_not_a_network(string app, string name, string security, string type, string expected) {
        SourceRecord record = Assert.Single(ReadCsv(_folder.Text(
            TestFolder.WigleHeader.Replace("appRelease=2.111", $"appRelease={app}", StringComparison.Ordinal)
            + $"02:00:00:00:00:01,{name},{security},2026-03-01 12:00:00,6,2437,-60,10,20,0,5,,,{type}\n")));

        Assert.Equal([new SourceField(expected, name)], record.Fields.Where(f => f.Name is "SSID" or "notable_maker"));
    }

    [Fact]
    public void A_stray_quote_costs_one_row_and_not_the_rest_of_the_file() {
        string good = string.Concat(Enumerable.Range(0, 20).Select(i => $"02:00:00:00:00:{i:x2},Net{i},{Tail}\n"));

        List<SourceRecord> records = ReadCsv(_folder.Text(
            TestFolder.WigleHeader + $"02:00:00:00:00:ff,\"stray,{Tail}\n" + good + "too,few,fields\n"));

        Assert.Equal(22, records.Count);
        Assert.Equal(["R1", "R22"], records.Where(r => r.Problem is not null).Select(r => r.Key));
        Assert.All(records.Where(r => r.Problem is not null), r => Assert.NotNull(r.Raw));
    }

    [Fact]
    public void A_cell_gets_a_canonical_identifier_and_keeps_its_raw_channel_number() {
        SourceRecord record = Assert.Single(ReadCsv(_folder.Text(
            TestFolder.WigleHeader + "001010_12345_678901234,Test Mobile,LTE;00101,2026-03-01 12:00:00,,5230,-101,10,20,0,5,,,LTE\n")));

        Assert.Equal("001-010-12345-678901234", record.Identifier);
        Assert.Null(record.FrequencyMhz);
        Assert.Contains(new SourceField("Frequency", "5230"), record.Fields);
    }

    [Fact]
    public void A_file_says_what_wrote_it() {
        using ICaptureReader reader = new WigleCsvImporter().Open(_folder.Text(TestFolder.WigleHeader), new ImportOptions());

        Assert.Equal(("1.6", "2.111", "Test"), (reader.Details["format_version"], reader.Details["appRelease"], reader.Details["model"]));
    }

    [Theory]
    [InlineData("6,2437", 2437, 6, false, "")]
    [InlineData("6,", null, 6, false, "Frequency=")]
    [InlineData("0,2437", 2437, 6, true, "Channel=0")]
    [InlineData("0,2000", 2000, null, false, "Channel=0")]
    public void A_channel_that_only_follows_from_the_frequency_is_marked(
        string written, int? frequency, int? channel, bool isDerived, string expected) {
        SourceRecord record = Assert.Single(ReadCsv(_folder.Text(
            TestFolder.WigleHeader + $"02:00:00:00:00:01,Cafe,[ESS],2026-03-01 12:00:00,{written},-60,10,20,0,5,,,WIFI\n")));

        Assert.Equal((frequency, channel, isDerived), (record.FrequencyMhz, record.Channel, record.IsChannelDerived));
        Assert.Equal(expected, string.Join(';', record.Fields.Where(f => f.Name is "Frequency" or "Channel").Select(f => $"{f.Name}={f.Value}")));
    }

    [Fact]
    public void Missing_headings_and_damaged_archives_are_explained() {
        Assert.Throws<ImportFormatException>(() => ReadCsv(_folder.Text("WigleWifi-1.6\nMAC,SSID\n")));

        string whole = _folder.Compressed(TestFolder.WigleHeader + string.Concat(
            Enumerable.Range(0, 5000).Select(i => $"02:00:00:00:{i >> 8:x2}:{i & 255:x2},Net{i * 7919},{Tail}\n")));
        byte[] bytes = File.ReadAllBytes(whole);
        Array.Fill(bytes, (byte)0xFF, bytes.Length / 2, 100);
        Assert.Throws<ImportFormatException>(() => ReadCsv(_folder.Bytes(bytes)));
    }

    [Fact]
    public void A_database_gives_the_same_records_as_the_csv() {
        string file = _folder.Database(
            """
            CREATE TABLE network (bssid TEXT PRIMARY KEY, ssid TEXT, frequency INT, capabilities TEXT, type TEXT, rcois TEXT, mfgrid INT, service TEXT);
            CREATE TABLE location (_id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT);
            INSERT INTO network VALUES ('02:00:00:00:00:01', 'Cafe', 2437, '[ESS]', 'W', '', 0, ''),
                                       ('02:00:00:00:00:02', '', 7936, 'Misc', 'E', '', 76, '0000fe9f-0000-1000-8000-00805f9b34fb'),
                                       ('02:00:00:00:00:03', 'Never seen', 2437, '', 'W', '', 0, '');
            INSERT INTO location VALUES (7, '02:00:00:00:00:01', -60, 10.5, 20.5, 100, 4, 1772366400000),
                                        (9, '02:00:00:00:00:02', 127, 10.5, 20.5, 100, 4, 1772366401000),
                                        (11, '02:00:00:00:00:02', -70, 10.5, 20.5, 100, 4, 0);
            """);
        using ICaptureReader reader = new WigleDatabaseImporter().Open(file, new ImportOptions());

        List<SourceRecord> records = [.. reader.Read()];

        Assert.Equal(["L7", "L9", "L11", "N3"], records.Select(r => r.Key));
        Assert.Equal((new Instant(1772366400000), null), (records[0].ObservedAt, records[0].TimeIssue));
        Assert.Equal((null, TimeIssue.Placeholder), (records[2].ObservedAt, records[2].TimeIssue)); // The phone didn't know the time yet.
        Assert.Equal((2437, 6), (records[0].FrequencyMhz, records[0].Channel));
        Assert.DoesNotContain(records[0].Fields, f => f.Name == "mfgrid");
        Assert.Null(records[1].FrequencyMhz);
        Assert.Contains(new SourceField("frequency", "7936"), records[1].Fields);
        Assert.Contains(new SourceField("mfgrid", "76"), records[1].Fields);
        Assert.Equal(1, reader.Notes["networks_without_sightings"]);
    }

    [Fact]
    public void Databases_from_older_versions_of_the_app_are_readable() {
        string file = _folder.Database(
            """
            CREATE TABLE network (bssid TEXT PRIMARY KEY, ssid TEXT, frequency INT, capabilities TEXT, type TEXT);
            CREATE TABLE location (_id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT);
            INSERT INTO network VALUES ('02:00:00:00:00:01', 'Cafe', 2437, '[ESS]', 'W');
            INSERT INTO location VALUES (1, '02:00:00:00:00:01', -60, 10.5, 20.5, 100, 4, 1772366400000);
            """);
        using ICaptureReader reader = new WigleDatabaseImporter().Open(file, new ImportOptions());

        Assert.Single(reader.Read());
    }

    /// <summary>The app deletes old sightings, but not the networks, and stores 0 for what it doesn't know.</summary>
    [Fact]
    public void Networks_without_sightings_and_the_route_come_after_the_sightings() {
        string file = _folder.Database(
            """
            PRAGMA user_version = 9;
            CREATE TABLE network (bssid TEXT PRIMARY KEY, ssid TEXT, frequency INT, capabilities TEXT, type TEXT, mfgrid INT, lasttime INT,
                                  lastlat REAL, lastlon REAL, bestlevel INT, bestlat REAL, bestlon REAL);
            CREATE TABLE location (_id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT, mfgrid INT);
            CREATE TABLE route (_id INTEGER PRIMARY KEY, run_id INT, wifi_visible INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT);
            INSERT INTO network VALUES ('02:00:00:00:00:01', 'Tag', 0, 'Misc', 'E', 76, 1772366400000, 10, 20, -60, 10, 20),
                                       ('02:00:00:00:00:02', 'Old', 2437, '[ESS]', 'W', 0, 1772366400000, 10, 20, -70, 11, 21),
                                       ('02:00:00:00:00:03', 'Older', 2437, '[ESS]', 'W', 0, 1772366400000, 10, 20, 0, 0, 0);
            INSERT INTO location VALUES (1, '02:00:00:00:00:01', -60, 10, 20, 100, 4, 1772366400000, 6), (2, NULL, -60, 10, 20, 100, 4, 1772366400000, 0);
            INSERT INTO route VALUES (5, 3, 0, 10.5, 20.5, 100, 4, 1772366400000);
            """);
        using ICaptureReader reader = new WigleDatabaseImporter().Open(file, new ImportOptions());

        List<SourceRecord> records = [.. reader.Read()];

        Assert.Equal(["L1", "L2", "N2", "N3", "T5"], records.Select(r => r.Key));
        Assert.Contains(new SourceField("mfgrid", "6"), records[0].Fields); // Of that sighting, and not of the last one.
        Assert.Equal((ObservationKind.SourceSummary, -70, 11.0, 21.0), (records[2].Kind, records[2].Signal, records[2].Latitude, records[2].Longitude));
        Assert.Equal((null, 10.0, 20.0), (records[3].Signal, records[3].Latitude, records[3].Longitude));
        Assert.Equal((ObservationKind.TrackPoint, "run 3", 10.5, 20.5), (records[4].Kind, records[4].Session, records[4].Latitude, records[4].Longitude));
        Assert.Equal(2, reader.Notes["networks_without_sightings"]);
        Assert.Equal(("9", "2"), (reader.Details["schema_version"], reader.Details["sightings"]));
    }

    [Fact]
    public void A_database_name_with_null_characters_is_given_as_it_is_stored() {
        string file = _folder.Database(
            """
            CREATE TABLE network (bssid TEXT PRIMARY KEY, ssid TEXT, frequency INT, capabilities TEXT, type TEXT);
            CREATE TABLE location (_id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT);
            INSERT INTO network VALUES ('02:00:00:00:00:01', 'a' || char(0) || 'b', 2437, '[ESS]', 'W');
            INSERT INTO location VALUES (1, '02:00:00:00:00:01', -60, 10, 20, 0, 4, 1772366400000);
            """);
        using ICaptureReader reader = new WigleDatabaseImporter().Open(file, new ImportOptions());

        Assert.Contains(new SourceField("ssid", "a\0b"), Assert.Single(reader.Read()).Fields);
    }

    [Fact]
    public void A_value_of_the_wrong_type_costs_only_itself() {
        string file = _folder.Database(
            """
            CREATE TABLE network (bssid TEXT PRIMARY KEY, ssid TEXT, frequency INT, capabilities TEXT, type TEXT);
            CREATE TABLE location (_id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL, accuracy REAL, time INT);
            INSERT INTO network VALUES ('02:00:00:00:00:01', 'Cafe', 'none', '[ESS]', 'W');
            INSERT INTO location VALUES (1, '02:00:00:00:00:01', 99999999999, 'north', 20.5, x'00', 4, 'today'), (2, '02:00:00:00:00:01', -60, 10, 20, 0, 4, 1772366400000);
            """);
        using ICaptureReader reader = new WigleDatabaseImporter().Open(file, new ImportOptions());

        List<SourceRecord> records = [.. reader.Read()];

        Assert.Equal((int.MaxValue, null, 20.5, null, TimeIssue.Missing),
            (records[0].Signal, records[0].Latitude, records[0].Longitude, records[0].AltitudeMeters, records[0].TimeIssue));
        Assert.Equal((-60, 10.0), (records[1].Signal, records[1].Latitude));
    }

    [Fact]
    public void Formats_are_recognized_by_content() {
        FormatDetector detector = new();

        Assert.Equal("wigle_csv", detector.Detect(_folder.Compressed(TestFolder.WigleHeader)));
        Assert.Equal("wardrive_go_csv", detector.Detect(_folder.Text(
            TestFolder.WigleHeader.Replace("appRelease=2.111", "appRelease=WardriveGo-android-3.2", StringComparison.Ordinal))));
        Assert.Equal("wigle_sqlite", detector.Detect(_folder.Database("CREATE TABLE network (a); CREATE TABLE location (a);")));
        Assert.Equal("wardrive_go_sqlite", detector.Detect(_folder.Database("CREATE TABLE observations (a); CREATE TABLE wigle_location (a);")));
        Assert.Null(detector.Detect(_folder.Database("CREATE TABLE observations (a);")));
        Assert.Equal("kismet_db", detector.Detect(_folder.Database("CREATE TABLE packets (a); CREATE TABLE devices (a); CREATE TABLE datasources (a);")));
        Assert.Null(detector.Detect(_folder.Database("CREATE TABLE something_else (a);")));
        Assert.Null(detector.Detect(_folder.Text("")));
        Assert.Null(detector.Detect(_folder.Text("hello")));
        Assert.Null(detector.Detect(_folder.Bytes([0x1F, 0x8B, 1, 2, 3])));
        Assert.Null(detector.Detect(_folder.Text("SQLite format 3\0 but nothing more")));

        // The beginning alone must never rule out a file that would have been accepted.
        Assert.True(MayBeCapture(_folder.Text(TestFolder.WigleHeader)));
        Assert.True(MayBeCapture(_folder.Compressed(TestFolder.WigleHeader)));
        Assert.True(MayBeCapture(_folder.Compressed(
            TestFolder.WigleHeader + string.Concat(Enumerable.Range(0, 50_000).Select(i => $"{i * 7919L % 1_000_003}\n")))));
        Assert.True(MayBeCapture(_folder.Database("CREATE TABLE something_else (a);")));
        Assert.False(MayBeCapture(_folder.Text("")));
        Assert.False(MayBeCapture(_folder.Text("hello")));
        Assert.False(MayBeCapture(_folder.Bytes([0x1F, 0x8B, 1, 2, 3])));

        bool MayBeCapture(string path) {
            using FileStream content = File.OpenRead(path);
            return detector.MayBeCapture(content);
        }
    }

    private static List<SourceRecord> ReadCsv(string file) {
        using ICaptureReader reader = new WigleCsvImporter().Open(file, new ImportOptions());
        return [.. reader.Read()];
    }
}
