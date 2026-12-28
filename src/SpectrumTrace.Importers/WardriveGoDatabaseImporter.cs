using System.Globalization;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the database inside a Wardrive Go backup. The app writes every sighting to a log, which is also what its CSV
/// exports are made from, and later deletes the oldest ones. After the log comes one summary per device, because for
/// most devices that is all that is left, then the cell towers that only the app's list of towers has, and then the
/// aircraft.
/// </summary>
internal sealed class WardriveGoDatabaseImporter : ICaptureImporter {
    public string ParserKey => "wardrive_go_sqlite";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CaptureDatabase(path));

    private sealed class Reader(CaptureDatabase database) : ICaptureReader {
        private const string DeviceListSession = "devices";
        private const string TowerListSession = "towers";
        private const string AircraftListSession = "aircraft";
        private const string RunPrefix = "run ";
        private const double MetersPerFoot = 0.3048;

        /// <summary>What a zone needs to be of any use. One that isn't clearly switched off counts as switched on.</summary>
        private const string IsReadable = "(typeof(lat) IN ('real', 'integer') AND abs(lat) <= 90 AND typeof(lng) IN ('real', 'integer')"
            + " AND abs(lng) <= 180 AND typeof(radius_m) IN ('real', 'integer') AND radius_m > 0)";

        private const string IsSwitchedOn = "enabled IS NOT 0";

        /// <summary>
        /// The part of every query that <see cref="Describe"/> reads. Not every version of the app marks the devices it
        /// recognizes, for example.
        /// </summary>
        private readonly string _deviceColumns = "o.type, o.name, o.capabilities, "
            + string.Join(", ", new[] { "company_id", "frequency", "channel", "maker", "category", "notable" }.Select(c => database.ColumnOrNull("observations", "o", c)));

        /// <summary>Of a neighboring cell, a phone usually learns only what tells it apart from the others nearby.</summary>
        private const string HasIdentity = "(t.mcc <> '' AND t.mnc <> '' AND t.tac IS NOT NULL AND t.cid > 0)";

        private static readonly string[] TowerIdentity = ["tech", "mcc", "mnc", "tac", "cid"];

        private readonly Dictionary<string, long> _notes = [];

        /// <summary>
        /// Devices with a sighting in the log. Upper and lower case count: the app writes Wi-Fi and Bluetooth addresses
        /// differently, and the same address can belong to one of each.
        /// </summary>
        private readonly HashSet<string> _logged = new(StringComparer.Ordinal);

        private List<SourcePrivacyZone>? _privacyZones;

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> Details => new Dictionary<string, string> {
            ["schema_version"] = database.SchemaVersion,
            ["sightings"] = database.Scalar("SELECT count(*) FROM wigle_location").ToString(CultureInfo.InvariantCulture),
        };

        /// <summary>The ones that are switched on, because the others don't affect the app's own exports either.</summary>
        public IReadOnlyList<SourcePrivacyZone> PrivacyZones => _privacyZones ??= ReadPrivacyZones();

        public IEnumerable<SourceRecord> Read() => ReadLog().Concat(ReadDeviceList()).Concat(ReadTowers()).Concat(ReadAircraft()).Concat(CountTheRest());

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => session.StartsWith(RunPrefix, StringComparison.Ordinal)
            ? new Dictionary<string, string> { ["run"] = session[RunPrefix.Length..] }
            : [];

        public void Dispose() => database.Dispose();

        private IEnumerable<SourceRecord> ReadLog() {
            string sql =
                $"""
                SELECT {_deviceColumns}, l.id, l.bssid, l.time, l.lat, l.lon, l.altitude, l.accuracy, l.level,
                       {database.ColumnOrNull("wigle_location", "l", "run_id")}
                FROM wigle_location l LEFT JOIN observations o ON o.key = l.bssid
                ORDER BY l.id
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string address = row.Text(10);
                _logged.Add(address);
                SourceTime time = row.Time(11);
                yield return Describe(row, address) with {
                    Key = $"L{row.GetInt64(9)}",
                    Session = $"{RunPrefix}{row.Integer(17) ?? 0}",
                    ObservedAt = time.At,
                    WrittenTime = time.Written,
                    TimeIssue = time.Issue,
                    Latitude = row.Real(12),
                    Longitude = row.Real(13),
                    AltitudeMeters = row.Real(14),
                    AccuracyMeters = row.Real(15),
                    Signal = row.Whole(16),
                };
            }
        }

        private IEnumerable<SourceRecord> ReadDeviceList() {
            string Optional(string column) => database.ColumnOrNull("observations", "o", column);

            string sql =
                $"""
                SELECT {_deviceColumns}, o.rowid, o.key, o.first_seen, {Optional("last_seen")}, o.lat, o.lng, o.altitude,
                       o.accuracy, o.best_rssi, {Optional("times_seen")}, {Optional("wifi_standard")}
                FROM observations o ORDER BY o.rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string address = row.Text(10);
                SourceRecord device = Describe(row, address);
                List<SourceField> fields = [.. device.Fields];
                if (!IsRecognized(row)) {
                    fields.AddText("maker", row.Text(6));
                    fields.AddText("category", row.Text(7));
                }

                fields.AddNumber("wifi_standard", row.Integer(19));

                // The position is that of one of the sightings. If the log has any, it has this one as well.
                bool usePosition = !_logged.Contains(address);
                yield return (device with {
                    Key = $"D{row.GetInt64(9)}",
                    Kind = ObservationKind.SourceSummary,
                    Session = DeviceListSession,
                    WindowEnd = row.Time(12).At,
                    Latitude = usePosition ? row.Real(13) : null,
                    Longitude = usePosition ? row.Real(14) : null,
                    AltitudeMeters = usePosition ? row.Real(15) : null,
                    AccuracyMeters = usePosition ? row.Real(16) : null,
                    Signal = row.Whole(17),
                    PacketCount = row.Whole(18),
                    Fields = fields,
                }).At(row.Time(11));
            }
        }

        /// <summary>
        /// The app keeps a second list of the cells that the phone used or could have used. It identifies them its own way,
        /// so they are given the key that the rest of the database has, or else each would seem to be a second tower.
        /// </summary>
        private IEnumerable<SourceRecord> ReadTowers() {
            if (!TowerIdentity.All(c => database.HasColumn("cell_tower", c))) {
                yield break;
            }

            string Optional(string column) => database.ColumnOrNull("cell_tower", "t", column);

            string sql =
                $"""
                SELECT t.rowid, t.tech, t.mcc || t.mnc || '_' || t.tac || '_' || t.cid AS key, {Optional("operator")},
                       {Optional("first_seen")}, {Optional("last_seen")}, {Optional("best_dbm")}, {Optional("times_seen")}
                FROM cell_tower t
                WHERE {HasIdentity} AND key NOT IN (SELECT o.key FROM observations o WHERE o.key IS NOT NULL)
                      AND key NOT IN (SELECT l.bssid FROM wigle_location l WHERE l.bssid IS NOT NULL)
                ORDER BY t.rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string technology = row.Text(1);
                string address = row.Text(2);
                List<SourceField> fields = [];
                fields.AddText("name", row.Text(3));
                fields.AddText("capabilities", technology);
                fields.Add(new SourceField("key", address));
                yield return new SourceRecord {
                    Key = $"C{row.GetInt64(0)}",
                    RadioType = technology.ToUpperInvariant(),
                    Identifier = WigleRadio.Identifier(technology.ToUpperInvariant(), address),
                    Kind = ObservationKind.SourceSummary,
                    Session = TowerListSession,
                    WindowEnd = row.Time(5).At,
                    Signal = row.Whole(6),
                    PacketCount = row.Whole(7),
                    Fields = fields,
                }.At(row.Time(4));
            }

            _notes.Set("towers_without_identity", database.Scalar($"SELECT count(*) FROM cell_tower t WHERE NOT ({HasIdentity})"));
        }

        /// <summary>
        /// Aircraft that broadcast who and where they are. The position and altitude are the last ones the aircraft gave,
        /// and there is no signal.
        /// </summary>
        private IEnumerable<SourceRecord> ReadAircraft() {
            if (!database.HasColumn("flights", "icao")) {
                yield break;
            }

            string Optional(string column) => database.ColumnOrNull("flights", "f", column);

            string sql =
                $"""
                SELECT f.rowid, f.icao, {Optional("first_seen")}, {Optional("last_seen")}, {Optional("lat")}, {Optional("lng")}, {Optional("alt")},
                       {Optional("sightings")}, {Optional("flight")}, {Optional("squawk")}, {Optional("cat")}, {Optional("reason")}
                FROM flights f ORDER BY f.rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                List<SourceField> fields = [];
                fields.AddText("flight", row.Text(8).Trim());
                fields.AddText("squawk", row.Text(9));
                fields.AddText("notable_category", row.Text(10));
                fields.AddText("notable_reason", row.Text(11));
                string address = row.Text(1);
                yield return new SourceRecord {
                    Key = $"F{row.GetInt64(0)}",
                    RadioType = "AIRCRAFT",
                    Identifier = address,
                    Kind = ObservationKind.SourceSummary,
                    Session = AircraftListSession,
                    WindowEnd = row.Time(3).At,
                    Latitude = row.Real(4),
                    Longitude = row.Real(5),
                    PositionOf = PositionSubject.Transmitter,
                    AltitudeMeters = row.Real(6) * MetersPerFoot,
                    PacketCount = row.Whole(7),
                    Fields = fields,
                }.At(row.Time(2));
            }
        }

        /// <summary>
        /// Whether the app took the device for something in particular, such as a camera. What it says about the others
        /// is too vague to be passed on as a finding: "Phone" for a car, for example.
        /// </summary>
        private static bool IsRecognized(SqliteDataReader row) => row.Integer(8) is not (null or 0);

        /// <summary>What the log and the device list have in common. The first columns must be the device's.</summary>
        private static SourceRecord Describe(SqliteDataReader row, string address) {
            string maker = row.Text(6);

            // For a recognized device without a name, the app stores the maker as the name.
            string written = row.Text(1);
            string name = IsRecognized(row) && written == maker ? string.Empty : written;
            string capabilities = row.Text(2);
            string type = row.Text(0).ToUpperInvariant();
            List<SourceField> fields = [];

            if (type == "CELL") {
                // The technology is in the capabilities, and once more at the end of the name: "Test Mobile · LTE".
                type = capabilities.Split(';')[0].ToUpperInvariant();
                string suffix = $" · {type}";
                name = name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : name;
                fields.AddText("name", name);
                fields.AddText("capabilities", capabilities);
                fields.Add(new SourceField("key", address));
            } else if (!WigleRadio.IsWifi(type)) {
                fields.AddText("name", name);
                fields.AddText("capabilities", capabilities);
            } else if (name.Length > 0 || capabilities.Length > 0) {
                // An empty name means a hidden network, but only if there is a network: mere clients have neither.
                fields.Add(new SourceField("name", name));
                fields.AddText("capabilities", capabilities);
            }

            // For whoever wants the app's own wording.
            if (name != written) {
                fields.Add(new SourceField("written_name", written));
            }

            if (IsRecognized(row)) {
                fields.AddText("notable_maker", maker);
                fields.AddText("notable_category", row.Text(7));
            }

            // The app leaves the number out if it heard none, so 0 is a company like any other.
            int? frequency = row.Whole(4);
            if (row.Integer(3) is { } company) {
                fields.Add(new SourceField("company_id", company.ToString(CultureInfo.InvariantCulture)));
            }

            if (!WigleRadio.IsWifi(type)) {
                fields.AddNumber("frequency", frequency);
            }

            WifiTuning tuning = WigleRadio.Tuning(type, frequency, row.Whole(5));
            return new SourceRecord {
                Key = string.Empty,
                RadioType = type,
                Identifier = WigleRadio.Identifier(type, address),
                FrequencyMhz = tuning.Megahertz,
                Channel = tuning.Channel,
                IsChannelDerived = tuning.IsDerived,
                Fields = fields,
            };
        }

        /// <summary>Adds no records, only notes.</summary>
        private IEnumerable<SourceRecord> CountTheRest() {
            if (database.HasColumn("observations", "times_seen")) {
                _notes["networks_without_sightings"] = database.Scalar("SELECT count(*) FROM observations WHERE times_seen <= 0");
            }

            if (database.HasTables("runs")) {
                _notes.Set("recording_runs", database.Scalar("SELECT count(*) FROM runs"));
            }

            // The app leaves these out of what it exports. A backup has them, and the user may not expect that.
            _notes["sightings_in_privacy_zones"] = CountInPrivacyZones();
            _notes["privacy_zones_switched_off"] = !database.HasTables("privacy_zones") ? 0 : database.Scalar(
                "SELECT count(*) FROM privacy_zones WHERE enabled = 0");
            _notes["privacy_zones_unreadable"] = !database.HasTables("privacy_zones") ? 0 : database.Scalar(
                $"SELECT count(*) FROM privacy_zones WHERE {IsSwitchedOn} AND NOT {IsReadable}");
            _notes["sightings_of_blocked_devices"] = !database.HasTables("blocked_devices") ? 0 : database.Scalar(
                "SELECT count(*) FROM wigle_location WHERE upper(bssid) IN (SELECT upper(bssid) FROM blocked_devices)");
            database.CountUnreadTables(_notes, "observations", "wigle_location", "cell_tower", "flights", "privacy_zones", "runs");
            yield break;
        }

        private List<SourcePrivacyZone> ReadPrivacyZones() {
            if (!database.HasTables("privacy_zones")) {
                return [];
            }

            const string sql =
                $"""
                SELECT label, lat, lng, radius_m FROM privacy_zones
                WHERE {IsSwitchedOn} AND {IsReadable}
                ORDER BY rowid
                """;
            return [.. database.Query(sql).Select(
                row => new SourcePrivacyZone(row.Text(0), row.GetDouble(1), row.GetDouble(2), row.GetDouble(3)))];
        }

        private long CountInPrivacyZones() {
            List<Circle> circles = [.. PrivacyZones.Select(z => new Circle(z.Latitude, z.Longitude, z.RadiusMeters))];

            // A sighting made without a GPS fix has no position, so it can't be in a zone.
            return circles.Count == 0 ? 0 : database.Query("SELECT lat, lon FROM wigle_location WHERE lat IS NOT NULL AND lon IS NOT NULL")
                .LongCount(row => circles.Exists(c => c.Contains(row.GetDouble(0), row.GetDouble(1))));
        }
    }

    /// <summary>A privacy zone, as far as counting what is inside goes.</summary>
    private sealed record Circle(double Latitude, double Longitude, double RadiusMeters) {
        private const double MetersPerDegree = 111_320;

        /// <summary>Treats the earth as flat, which is accurate enough across the size of a neighborhood.</summary>
        public bool Contains(double latitude, double longitude) {
            double north = (latitude - Latitude) * MetersPerDegree;
            double east = (longitude - Longitude) * MetersPerDegree * Math.Cos(double.DegreesToRadians(Latitude));
            return double.Hypot(north, east) <= RadiusMeters;
        }
    }
}
