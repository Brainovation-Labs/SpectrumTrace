using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the database inside a Wardrive Go backup. The app writes every sighting to a log, which is also what its CSV
/// exports are made from, and later deletes the oldest ones. After the log comes one summary per device, because for
/// most devices that is all that is left.
/// </summary>
internal sealed class WardriveGoDatabaseImporter : ICaptureImporter {
    public string ParserKey => "wardrive_go_sqlite";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CaptureDatabase(path));

    private sealed class Reader(CaptureDatabase database) : ICaptureReader {
        private const string DeviceListSession = "devices";
        private const string RunPrefix = "run ";

        /// <summary>
        /// The part of every query that <see cref="Describe"/> reads. Not every version of the app marks the devices it
        /// recognizes.
        /// </summary>
        private readonly string _deviceColumns =
            "o.type, o.name, o.capabilities, o.company_id, o.frequency, o.channel, o.maker, o.category, "
            + (database.HasColumn("observations", "notable") ? "o.notable" : "0");

        private readonly Dictionary<string, long> _notes = [];

        /// <summary>
        /// Devices with a sighting in the log. Upper and lower case count: the app writes Wi-Fi and Bluetooth addresses
        /// differently, and the same address can belong to one of each.
        /// </summary>
        private readonly HashSet<string> _logged = new(StringComparer.Ordinal);

        private List<SourcePrivacyZone>? _privacyZones;

        public IReadOnlyDictionary<string, long> Notes => _notes;

        /// <summary>The ones that are switched on, because the others don't affect the app's own exports either.</summary>
        public IReadOnlyList<SourcePrivacyZone> PrivacyZones => _privacyZones ??= ReadPrivacyZones();

        public IEnumerable<SourceRecord> Read() => ReadLog().Concat(ReadDevices()).Concat(CountTheRest());

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => session.StartsWith(RunPrefix, StringComparison.Ordinal)
            ? new Dictionary<string, string> { ["run"] = session[RunPrefix.Length..] }
            : [];

        public void Dispose() => database.Dispose();

        private IEnumerable<SourceRecord> ReadLog() {
            string sql =
                $"""
                SELECT {_deviceColumns}, l.id, l.bssid, l.time, l.lat, l.lon, l.altitude, l.accuracy, l.level, l.run_id
                FROM wigle_location l LEFT JOIN observations o ON o.key = l.bssid
                ORDER BY l.id
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string address = row.Text(10);
                _logged.Add(address);
                yield return Describe(row, address) with {
                    Key = $"L{row.GetInt64(9)}",
                    Session = $"{RunPrefix}{row.Integer(17)}",
                    ObservedAt = new Instant(row.Integer(11)),
                    Latitude = row.Real(12),
                    Longitude = row.Real(13),
                    AltitudeMeters = row.Real(14),
                    AccuracyMeters = row.Real(15),
                    Signal = (int)row.Integer(16),
                };
            }
        }

        private IEnumerable<SourceRecord> ReadDevices() {
            string sql =
                $"""
                SELECT {_deviceColumns}, o.rowid, o.key, o.first_seen, o.last_seen, o.lat, o.lng, o.altitude, o.accuracy,
                       o.best_rssi, o.times_seen, o.wifi_standard
                FROM observations o WHERE o.times_seen > 0
                ORDER BY o.rowid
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
                yield return device with {
                    Key = $"D{row.GetInt64(9)}",
                    Kind = ObservationKind.SourceSummary,
                    Session = DeviceListSession,
                    ObservedAt = new Instant(row.Integer(11)),
                    WindowEnd = new Instant(row.Integer(12)),
                    Latitude = usePosition ? row.Real(13) : null,
                    Longitude = usePosition ? row.Real(14) : null,
                    AltitudeMeters = usePosition ? row.Real(15) : null,
                    AccuracyMeters = usePosition ? row.Real(16) : null,
                    Signal = (int)row.Integer(17),
                    PacketCount = (int)row.Integer(18),
                    Fields = fields,
                };
            }
        }

        /// <summary>
        /// Whether the app took the device for something in particular, such as a camera. What it says about the others
        /// is too vague to be passed on as a finding: "Phone" for a car, for example.
        /// </summary>
        private static bool IsRecognized(SqliteDataReader row) => row.Integer(8) != 0;

        /// <summary>What the log and the device list have in common. The first columns must be the device's.</summary>
        private static SourceRecord Describe(SqliteDataReader row, string address) {
            string maker = row.Text(6);

            // For a recognized device without a name, the app stores the maker as the name.
            string name = IsRecognized(row) && row.Text(1) == maker ? string.Empty : row.Text(1);
            string capabilities = row.Text(2);
            string type = row.Text(0).ToUpperInvariant();
            List<SourceField> fields = [];

            if (type == "CELL") {
                // The technology is in the capabilities, and once more at the end of the name: "Test Mobile · LTE".
                type = capabilities.Split(';')[0].ToUpperInvariant();
                string suffix = $" · {type}";
                fields.AddText("name", name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : name);
                fields.Add(new SourceField("key", address));
            } else if (!WigleRadio.IsWifi(type)) {
                fields.AddText("name", name);
                fields.AddText("capabilities", capabilities);
            } else if (name.Length > 0 || capabilities.Length > 0) {
                // An empty name means a hidden network, but only if there is a network: mere clients have neither.
                fields.Add(new SourceField("name", name));
                fields.AddText("capabilities", capabilities);
            }

            if (IsRecognized(row)) {
                fields.AddText("notable_maker", maker);
                fields.AddText("notable_category", row.Text(7));
            }

            int frequency = (int)row.Integer(4);
            fields.AddNumber("company_id", row.Integer(3));
            if (!WigleRadio.IsWifi(type)) {
                fields.AddNumber("frequency", frequency);
            }

            (int? megahertz, int? channel) = WigleRadio.Tuning(type, frequency, (int)row.Integer(5));
            return new SourceRecord {
                Key = string.Empty,
                RadioType = type,
                Identifier = WigleRadio.Identifier(type, address),
                FrequencyMhz = megahertz,
                Channel = channel,
                Fields = fields,
            };
        }

        /// <summary>Adds no records, only notes.</summary>
        private IEnumerable<SourceRecord> CountTheRest() {
            _notes["networks_without_sightings"] = database.Scalar("SELECT count(*) FROM observations WHERE times_seen <= 0");

            // The app leaves these out of what it exports. A backup has them, and the user may not expect that.
            _notes["sightings_in_privacy_zones"] = CountInPrivacyZones();
            _notes["privacy_zones_switched_off"] = !database.HasTables("privacy_zones") ? 0 : database.Scalar(
                "SELECT count(*) FROM privacy_zones WHERE enabled = 0");
            _notes["sightings_of_blocked_devices"] = !database.HasTables("blocked_devices") ? 0 : database.Scalar(
                "SELECT count(*) FROM wigle_location WHERE upper(bssid) IN (SELECT upper(bssid) FROM blocked_devices)");
            yield break;
        }

        private List<SourcePrivacyZone> ReadPrivacyZones() {
            if (!database.HasTables("privacy_zones")) {
                return [];
            }

            const string sql =
                """
                SELECT label, lat, lng, radius_m FROM privacy_zones
                WHERE enabled <> 0 AND lat IS NOT NULL AND lng IS NOT NULL AND radius_m IS NOT NULL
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
