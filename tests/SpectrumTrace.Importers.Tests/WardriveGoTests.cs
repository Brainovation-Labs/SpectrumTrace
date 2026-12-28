using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Importers.Tests;

/// <summary>The database in a Wardrive Go backup, reduced to the columns that are read.</summary>
public sealed class WardriveGoTests : IDisposable {
    private const string Schema =
        """
        CREATE TABLE observations (key TEXT PRIMARY KEY NOT NULL, type TEXT, name TEXT, maker TEXT, category TEXT, best_rssi INT,
            times_seen INT, first_seen INT, last_seen INT, company_id INT, channel INT, frequency INT, capabilities TEXT,
            lat REAL, lng REAL, altitude REAL, accuracy REAL, wifi_standard INT);
        CREATE TABLE wigle_location (id INTEGER PRIMARY KEY, bssid TEXT, level INT, lat REAL, lon REAL, altitude REAL,
            accuracy REAL, time INT, run_id INT);

        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Sightings_come_from_the_log_and_every_device_adds_a_summary() {
        (List<SourceRecord> records, _) = Read(
            """
            INSERT INTO observations VALUES
                ('02:00:00:00:00:01', 'WIFI', 'Cafe', 'Acme', 'WiFi AP', -50, 9, 1772366400000, 1772366500000, NULL, 6, 2437, '[ESS]', 10.5, 20.5, 100, 4, 6),
                ('02:00:00:00:00:02', 'WIFI', 'Pruned', NULL, 'WiFi AP', -70, 3, 1772360000000, 1772361000000, NULL, 36, 5180, '[ESS]', 11.5, 21.5, 90, 5, 0);
            INSERT INTO wigle_location VALUES
                (7, '02:00:00:00:00:01', -60, 10.5, 20.5, 100, 4, 1772366400123, 3),
                (9, '02:00:00:00:00:01', -50, 10.6, 20.6, 101, 5, 1772366401000, 3);
            """);

        Assert.Equal(["L7", "L9", "D1", "D2"], records.Select(r => r.Key));
        SourceRecord sighting = records[0];
        Assert.Equal(("WIFI", "02:00:00:00:00:01", "run 3", ObservationKind.RawEncounter),
            (sighting.RadioType, sighting.Identifier, sighting.Session, sighting.Kind));
        Assert.Equal((new Instant(1772366400123), -60, 2437, 6), (sighting.ObservedAt, sighting.Signal, sighting.FrequencyMhz, sighting.Channel));
        Assert.Equal((10.5, 20.5, 100.0, 4.0), (sighting.Latitude, sighting.Longitude, sighting.AltitudeMeters, sighting.AccuracyMeters));
        Assert.Equal([new("name", "Cafe"), new("capabilities", "[ESS]")], sighting.Fields);

        // The first device is on the map already, through its sightings. Of the second, this is all that is left.
        Assert.All(records[2..], r => Assert.Equal((ObservationKind.SourceSummary, "devices"), (r.Kind, r.Session)));
        Assert.Equal((null, null, null, null),
            (records[2].Latitude, records[2].Longitude, records[2].AltitudeMeters, records[2].AccuracyMeters));
        Assert.Equal((11.5, 21.5, 90.0, 5.0),
            (records[3].Latitude, records[3].Longitude, records[3].AltitudeMeters, records[3].AccuracyMeters));
        Assert.Equal((new Instant(1772360000000), new Instant(1772361000000), -70, 3),
            (records[3].ObservedAt, records[3].WindowEnd, records[3].Signal, records[3].PacketCount));
        Assert.Contains(new SourceField("maker", "Acme"), records[2].Fields);
        Assert.Contains(new SourceField("category", "WiFi AP"), records[2].Fields);
        Assert.Contains(new SourceField("wifi_standard", "6"), records[2].Fields);
    }

    [Fact]
    public void A_cell_takes_its_type_from_the_capabilities_and_its_operator_from_the_name() {
        (List<SourceRecord> records, _) = Read(
            """
            INSERT INTO observations VALUES
                ('001010_12345_678901234', 'CELL', 'Test · Mobile · LTE', NULL, 'Cell tower', -101, 1, 1772366400000, 1772366400000, NULL, NULL, 5230, 'LTE', 10, 20, 0, 5, 0),
                ('001010_12345_678901235', 'CELL', 'Test Mobile · NR', NULL, 'Cell tower', -101, 1, 1772366400000, 1772366400000, NULL, NULL, 653952, 'NR', 10, 20, 0, 5, 0);
            """);

        Assert.Equal(["LTE", "NR"], records.Select(r => r.RadioType));
        Assert.Equal("001-010-12345-678901234", records[0].Identifier);
        Assert.Equal((null, null), (records[0].FrequencyMhz, records[0].Channel));
        Assert.Contains(new SourceField("name", "Test · Mobile"), records[0].Fields);
        Assert.Contains(new SourceField("written_name", "Test · Mobile · LTE"), records[0].Fields);
        Assert.Contains(new SourceField("name", "Test Mobile"), records[1].Fields);
        Assert.Contains(new SourceField("frequency", "5230"), records[0].Fields);
        Assert.Contains(new SourceField("key", "001010_12345_678901234"), records[0].Fields);
    }

    /// <summary>The app's list of towers has cells that its other tables lack, and neighbors of which only a part is known.</summary>
    [Fact]
    public void Towers_that_only_the_list_of_towers_has_are_added() {
        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(
            """
            CREATE TABLE cell_tower (tech TEXT, mcc TEXT, mnc TEXT, tac INT, cid INT, operator TEXT, best_dbm INT, times_seen INT, first_seen INT, last_seen INT);
            INSERT INTO cell_tower VALUES
                ('LTE', '001', '010', 12345, 678901234, 'Test Mobile', -101, 2, 1772366400000, 1772366401000),
                ('LTE', '001', '010', 12345, 1, 'Test Mobile', -90, 2, 1772366400000, 1772366401000),
                ('LTE', '001', '010', 12345, 2, 'Test Mobile', -95, 4, 1772366400000, 1772366401000),
                ('LTE', '', '', NULL, 0, '', -95, 4, 1772366400000, 1772366401000);
            INSERT INTO observations VALUES
                ('001010_12345_678901234', 'CELL', 'Test Mobile · LTE', NULL, 'Cell tower', -101, 1, 1772366400000, 1772366400000, NULL, NULL, 5230, 'LTE', 10, 20, 0, 5, 0);
            INSERT INTO wigle_location VALUES (1, '001010_12345_1', -60, 10, 20, 0, 5, 1772366400000, 1);
            """);

        SourceRecord tower = Assert.Single(records, r => r.Session == "towers");
        Assert.Equal(("C3", "LTE", "001-010-12345-2", -95, 4), (tower.Key, tower.RadioType, tower.Identifier, tower.Signal, tower.PacketCount));
        Assert.Equal([new("name", "Test Mobile"), new("capabilities", "LTE"), new("key", "001010_12345_2")], tower.Fields);
        Assert.Null(tower.Latitude);
        Assert.Equal(1, notes["towers_without_identity"]);
    }

    /// <summary>An empty name later becomes "hidden network", which would be wrong for a phone that merely looked for one.</summary>
    [Theory]
    [InlineData("NULL", "NULL", null)]
    [InlineData("''", "''", null)]
    [InlineData("NULL", "'[ESS]'", "")]
    [InlineData("''", "'[ESS]'", "")]
    [InlineData("'Cafe'", "NULL", "Cafe")]
    public void Only_a_network_can_have_an_empty_name(string name, string capabilities, string? expected) {
        (List<SourceRecord> records, _) = Read(
            $"""
            INSERT INTO observations VALUES ('02:00:00:00:00:01', 'WIFI', {name}, NULL, 'WiFi Client', -50, 1,
                1772366400000, 1772366400000, NULL, 6, 2437, {capabilities}, 10, 20, 0, 5, 0);
            """);

        string[] names = [.. Assert.Single(records).Fields.Where(f => f.Name == "name").Select(f => f.Value)];
        Assert.Equal(expected is null ? [] : [expected], names);
    }

    /// <summary>The app writes Wi-Fi addresses in lowercase and Bluetooth addresses in uppercase, and some occur as both.</summary>
    [Fact]
    public void An_address_used_by_two_radios_stays_two_devices() {
        (List<SourceRecord> records, _) = Read(
            """
            INSERT INTO observations VALUES
                ('02:00:00:00:00:aa', 'WIFI', 'Cafe', NULL, 'WiFi AP', -50, 1, 1772366400000, 1772366400000, NULL, 6, 2437, '[ESS]', 10, 20, 0, 5, 0),
                ('02:00:00:00:00:AA', 'BLE', 'Tag', NULL, 'Accessory', 127, 1, 1772366400000, 1772366400000, 76, NULL, NULL, NULL, 11, 21, 0, 5, 0);
            INSERT INTO wigle_location VALUES (1, '02:00:00:00:00:aa', -60, 10, 20, 0, 5, 1772366400000, 1);
            """);

        Assert.Equal(["L1 WIFI", "D1 WIFI", "D2 BLE"], records.Select(r => $"{r.Key} {r.RadioType}"));
        Assert.Equal([10.0, null, 11.0], records.Select(r => r.Latitude));
        Assert.Contains(new SourceField("company_id", "76"), records[2].Fields);
    }

    [Fact]
    public void What_is_left_out_or_unexpected_is_counted() {
        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(
            """
            CREATE TABLE privacy_zones (label TEXT, lat REAL, lng REAL, radius_m REAL, enabled INT);
            CREATE TABLE blocked_devices (bssid TEXT);
            CREATE TABLE "odd"" name" (a INT);
            CREATE TABLE empty (a INT);
            INSERT INTO "odd"" name" VALUES (1), (2);
            INSERT INTO privacy_zones VALUES ('Home', 60, 20, 100, 1), ('Old home', 10, 20, 100, 0);
            INSERT INTO blocked_devices VALUES ('02:00:00:00:00:AA');
            INSERT INTO observations VALUES
                ('02:00:00:00:00:aa', 'WIFI', 'Cafe', NULL, 'WiFi AP', -50, 1, 1772366400000, 1772366400000, NULL, 6, 2437, '[ESS]', 10, 20, 0, 5, 0),
                ('Some name', 'WIFI', NULL, NULL, 'WiFi AP', 0, 0, 1772366400000, 1772366400000, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 0);
            INSERT INTO wigle_location VALUES
                (1, '02:00:00:00:00:aa', -60, 60.0008, 20, 0, 5, 1772366400000, 1),
                (2, '02:00:00:00:00:aa', -60, 60, 20.0016, 0, 5, 1772366400000, 1),
                (3, '02:00:00:00:00:aa', -60, 60, 20.0020, 0, 5, 1772366400000, 1),
                (4, '02:00:00:00:00:aa', -60, 10, 20, 0, 5, 1772366400000, 1);
            """);

        Assert.Equal(["L1", "L2", "L3", "L4", "D1", "D2"], records.Select(r => r.Key));
        Assert.Equal(1, notes["networks_without_sightings"]);
        Assert.Equal(2, notes["sightings_in_privacy_zones"]); // At 60° north a degree of longitude is half as wide.
        Assert.Equal(1, notes["privacy_zones_switched_off"]);
        Assert.Equal(4, notes["sightings_of_blocked_devices"]);
        Assert.Equal([("not_read:blocked_devices", 1), ("not_read:odd\" name", 2)], notes.Where(n => n.Key.StartsWith("not_read:", StringComparison.Ordinal)).Select(n => (n.Key, n.Value)));
    }

    [Fact]
    public void Its_privacy_zones_come_along_unless_they_are_switched_off() {
        Assert.Equal([new SourcePrivacyZone("Home", 60, 20, 100), new SourcePrivacyZone("", 61, 21, 50.5)], Zones(
            """
            CREATE TABLE privacy_zones (label TEXT, lat REAL, lng REAL, radius_m REAL, enabled INT);
            INSERT INTO privacy_zones VALUES ('Home', 60, 20, 100, 1), ('Old home', 10, 20, 100, 0), ('', 61, 21, 50.5, 1);
            """));
        Assert.Empty(Zones(string.Empty));

        IReadOnlyList<SourcePrivacyZone> Zones(string sql) {
            using ICaptureReader reader = new WardriveGoDatabaseImporter().Open(_folder.Database(Schema + sql), new ImportOptions());
            return reader.PrivacyZones;
        }
    }

    [Fact]
    public void A_sighting_without_a_position_is_read_and_is_in_no_privacy_zone() {
        (List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = Read(
            """
            CREATE TABLE privacy_zones (label TEXT, lat REAL, lng REAL, radius_m REAL, enabled INT);
            INSERT INTO privacy_zones VALUES ('A', 60, 20, 100, 1), ('B', NULL, 20, 100, 1), ('C', 60, NULL, 100, 1), ('D', 60, 20, NULL, 1);
            INSERT INTO wigle_location VALUES
                (1, '02:00:00:00:00:aa', -60, NULL, NULL, NULL, NULL, 1772366400000, 1),
                (2, '02:00:00:00:00:aa', -60, 60, NULL, NULL, NULL, 1772366400000, 1),
                (3, '02:00:00:00:00:aa', -60, 60, 20, 0, 5, 1772366400000, 1);
            """);

        Assert.Equal([(null, null), (60.0, null), (60.0, 20.0)], records.Select(r => (r.Latitude, r.Longitude)));
        Assert.Equal(1, notes["sightings_in_privacy_zones"]);
        Assert.Equal(3, notes["privacy_zones_unreadable"]);
    }

    [Theory]
    [InlineData("60, 20, 100, 1", 1, 0, 0)]
    [InlineData("60, 20, 100, NULL", 1, 0, 0)]
    [InlineData("60, 20, 100, 0", 0, 1, 0)]
    [InlineData("NULL, 20, 100, 0", 0, 1, 0)]
    [InlineData("91, 20, 100, 1", 0, 0, 1)]
    [InlineData("60, 181, 100, 1", 0, 0, 1)]
    [InlineData("60, 20, 0, 1", 0, 0, 1)]
    [InlineData("'x', 20, 100, 1", 0, 0, 1)]
    [InlineData("NULL, 20, 100, NULL", 0, 0, 1)]
    public void Every_privacy_zone_is_usable_or_switched_off_or_counted_as_unreadable(string zone, int usable, int off, int unreadable) {
        string file = _folder.Database(Schema +
            $"CREATE TABLE privacy_zones (label TEXT, lat REAL, lng REAL, radius_m REAL, enabled INT); INSERT INTO privacy_zones VALUES ('A', {zone});");
        using ICaptureReader reader = new WardriveGoDatabaseImporter().Open(file, new ImportOptions());

        Assert.Empty(reader.Read());
        Assert.Equal((usable, off, unreadable),
            (reader.PrivacyZones.Count, reader.Notes["privacy_zones_switched_off"], reader.Notes["privacy_zones_unreadable"]));
    }

    [Fact]
    public void Aircraft_follow_the_devices_with_their_own_positions() {
        (List<SourceRecord> records, _) = Read(
            """
            CREATE TABLE flights (icao TEXT PRIMARY KEY, flight TEXT, cat TEXT, reason TEXT, squawk TEXT, lat REAL, lng REAL, alt INTEGER,
                first_seen INTEGER, last_seen INTEGER, sightings INTEGER);
            INSERT INTO flights VALUES
                ('abc123', 'TEST1  ', 'MILITARY', 'made up', '1200', 12.5, -45.25, 10000, 1772366400000, 1772366460000, 4),
                ('abc124', NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1772366400000, 1772366400000, 1);
            """);

        Assert.Equal(["F1", "F2"], records.Select(r => r.Key));
        SourceRecord aircraft = records[0];
        Assert.Equal(("AIRCRAFT", "abc123", PositionSubject.Transmitter, ObservationKind.SourceSummary),
            (aircraft.RadioType, aircraft.Identifier, aircraft.PositionOf, aircraft.Kind));
        Assert.Equal((new Instant(1772366400000), new Instant(1772366460000), 4), (aircraft.ObservedAt, aircraft.WindowEnd, aircraft.PacketCount));
        Assert.Equal((12.5, -45.25), (aircraft.Latitude, aircraft.Longitude));
        Assert.Equal(3048, aircraft.AltitudeMeters!.Value, 6);
        Assert.Equal([new("flight", "TEST1"), new("squawk", "1200"), new("notable_category", "MILITARY"), new("notable_reason", "made up")], aircraft.Fields);
        Assert.Equal((null, null, null), (records[1].Latitude, records[1].AltitudeMeters, records[1].Signal));
        Assert.Empty(records[1].Fields);
    }

    [Fact]
    public void Reading_twice_gives_the_same_records_in_the_same_order() {
        string file = _folder.Database(Schema +
            """
            WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < 499)
            INSERT INTO observations SELECT printf('02:00:00:00:%02x:%02x', i * 7 % 500 / 256, i * 7 % 500 % 256), 'WIFI', 'Net ' || i, NULL,
                'WiFi AP', -50, 1, 1772366400000, 1772366400000, NULL, 6, 2437, '[ESS]', 10, 20, 0, 5, 0 FROM n;
            INSERT INTO wigle_location SELECT 1000 - rowid, key, -60, 10, 20, 0, 5, 1772366400000, 1 FROM observations WHERE rowid % 2 = 0;
            """);

        string[] first = Keys();

        Assert.Equal(750, first.Distinct().Count());
        Assert.Equal(first, Keys());

        string[] Keys() {
            using ICaptureReader reader = new WardriveGoDatabaseImporter().Open(file, new ImportOptions());
            return [.. reader.Read().Select(r => $"{r.Key} {r.Identifier} {r.Latitude}")];
        }
    }

    /// <summary>
    /// The app stores its own label as the name of a recognized device that has none. That isn't a name, and a network
    /// without one is hidden. What the app says about the rest stays beside the record, as in backups without the mark.
    /// </summary>
    [Theory]
    [InlineData("WIFI", "'Ring'", "NULL", 1, "written_name=Ring;notable_maker=Ring;notable_category=Ring home camera")]
    [InlineData("WIFI", "'Ring'", "'[ESS]'", 1, "name=;capabilities=[ESS];written_name=Ring;notable_maker=Ring;notable_category=Ring home camera")]
    [InlineData("WIFI", "'Front door'", "'[ESS]'", 1, "name=Front door;capabilities=[ESS];notable_maker=Ring;notable_category=Ring home camera")]
    [InlineData("BLE", "'Ring'", "NULL", 1, "written_name=Ring;notable_maker=Ring;notable_category=Ring home camera")]
    [InlineData("WIFI", "'Ring'", "'[ESS]'", 0, "name=Ring;capabilities=[ESS];maker=Ring;category=Ring home camera")]
    [InlineData("WIFI", "'Ring'", "'[ESS]'", null, "name=Ring;capabilities=[ESS];maker=Ring;category=Ring home camera")]
    public void The_label_of_a_recognized_device_is_not_its_name(string type, string name, string capabilities, int? notable, string expected) {
        (List<SourceRecord> records, _) = Read(
            $"""
            INSERT INTO observations VALUES ('02:00:00:00:00:01', '{type}', {name}, 'Ring', 'Ring home camera', -50, 1,
                1772366400000, 1772366400000, NULL, NULL, NULL, {capabilities}, 10, 20, 0, 5, 0);
            INSERT INTO wigle_location VALUES (1, '02:00:00:00:00:01', -60, 10, 20, 0, 5, 1772366400000, 1);
            {(notable is null ? "" : $"ALTER TABLE observations ADD COLUMN notable INT; UPDATE observations SET notable = {notable};")}
            """);

        Assert.Equal(["L1", "D1"], records.Select(r => r.Key));
        Assert.Equal(expected, string.Join(';', records[1].Fields.Select(f => $"{f.Name}={f.Value}")));

        // The log says the same, apart from what is only known about devices as a whole.
        Assert.Equal(records[1].Fields.Where(f => f.Name is not ("maker" or "category")), records[0].Fields);
    }

    private (List<SourceRecord> Records, IReadOnlyDictionary<string, long> Notes) Read(string sql) {
        using ICaptureReader reader = new WardriveGoDatabaseImporter().Open(_folder.Database(Schema + sql), new ImportOptions());
        List<SourceRecord> records = [.. reader.Read()];
        return (records, reader.Notes);
    }
}
