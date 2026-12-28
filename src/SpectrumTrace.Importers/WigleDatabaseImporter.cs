using System.Globalization;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the database backup of the WiGLE app: one record per row of its location table, then a summary of each network
/// that has no location left, and then the route that the phone took.
/// </summary>
internal sealed class WigleDatabaseImporter : ICaptureImporter {
    public string ParserKey => "wigle_sqlite";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CaptureDatabase(path));

    private sealed class Reader(CaptureDatabase database) : ICaptureReader {
        private const string NetworkListSession = "networks";

        /// <summary>Older versions of the app kept no route, or left out some of these.</summary>
        private static readonly string[] RouteColumns = ["_id", "run_id", "lat", "lon", "altitude", "accuracy", "time"];

        private readonly Dictionary<string, long> _notes = [];

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> Details => new Dictionary<string, string> {
            ["schema_version"] = database.SchemaVersion,
            ["sightings"] = database.Scalar("SELECT count(*) FROM location").ToString(CultureInfo.InvariantCulture),
        };

        /// <summary>The part of every query that <see cref="Describe"/> reads. Later versions of the app added some of the columns.</summary>
        private string NetworkColumns => $"n.type, n.ssid, n.frequency, n.capabilities, {Network("rcois")}, {Network("service")}";

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() => ReadSightings().Concat(ReadNetworks()).Concat(ReadRoute()).Concat(CountTheRest());

        public void Dispose() => database.Dispose();

        /// <summary>What the location table and the network table have in common. The first columns must be the network's.</summary>
        private static SourceRecord Describe(SqliteDataReader row) {
            string type = row.Text(0).ToUpperInvariant();
            string address = row.Text(6);
            int? frequency = row.Whole(2);

            List<SourceField> fields = [new("ssid", row.Text(1)), new("capabilities", row.Text(3)), new("rcois", row.Text(4))];
            fields.AddNumber("mfgrid", row.Integer(7)); // The app stores 0 when no manufacturer was reported.
            fields.Add(new SourceField("service", row.Text(5)));
            if (!WigleRadio.IsWifi(type)) {
                fields.AddNumber("frequency", frequency);
            }

            if (WigleRadio.IsCellular(type)) {
                fields.Add(new SourceField("bssid", address));
            }

            WifiTuning tuning = WigleRadio.Tuning(type, frequency, null);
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

        private string Network(string column) => database.ColumnOrNull("network", "n", column);

        private IEnumerable<SourceRecord> ReadSightings() {
            // Newer versions of the app store the manufacturer with every sighting.
            string manufacturer = database.HasColumn("location", "mfgrid") ? "l.mfgrid" : Network("mfgrid");
            string sql =
                $"""
                SELECT {NetworkColumns}, l.bssid, {manufacturer}, l._id, l.time, l.level, l.lat, l.lon, l.altitude, l.accuracy
                FROM location l LEFT JOIN network n ON n.bssid = l.bssid
                ORDER BY l._id
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                SourceTime time = row.Time(9);
                yield return Describe(row) with {
                    Key = $"L{row.GetInt64(8)}",
                    ObservedAt = time.At,
                    WrittenTime = time.Written,
                    TimeIssue = time.Issue,
                    Signal = row.Whole(10),
                    Latitude = row.Real(11),
                    Longitude = row.Real(12),
                    AltitudeMeters = row.Real(13),
                    AccuracyMeters = row.Real(14),
                };
            }
        }

        /// <summary>
        /// The app deletes old sightings but keeps the networks. Their time is that of the last sighting, but the signal
        /// is the best one ever, and so is the position if the app knows where that was. It stores 0 for what it doesn't.
        /// </summary>
        private IEnumerable<SourceRecord> ReadNetworks() {
            string sql =
                $"""
                SELECT {NetworkColumns}, n.bssid, {Network("mfgrid")}, n.rowid, {Network("lasttime")}, {Network("bestlevel")},
                       {Network("bestlat")}, {Network("bestlon")}, {Network("lastlat")}, {Network("lastlon")}
                FROM network n WHERE n.bssid NOT IN (SELECT bssid FROM location WHERE bssid IS NOT NULL)
                ORDER BY n.rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                _notes.Count("networks_without_sightings");
                bool isBestKnown = row.Real(11) is not (null or 0) || row.Real(12) is not (null or 0);
                yield return (Describe(row) with {
                    Key = $"N{row.GetInt64(8)}",
                    Kind = ObservationKind.SourceSummary,
                    Session = NetworkListSession,
                    Signal = row.Whole(10) is { } best and not 0 ? best : null,
                    Latitude = row.Real(isBestKnown ? 11 : 13),
                    Longitude = row.Real(isBestKnown ? 12 : 14),
                }).At(row.Time(9));
            }
        }

        /// <summary>Adds no records, only notes.</summary>
        private IEnumerable<SourceRecord> CountTheRest() {
            database.CountUnreadTables(_notes, "location", "network", "route");
            yield break;
        }

        private IEnumerable<SourceRecord> ReadRoute() {
            if (!RouteColumns.All(c => database.HasColumn("route", c))) {
                yield break;
            }

            foreach (SqliteDataReader row in database.Query("SELECT _id, time, lat, lon, altitude, accuracy, run_id FROM route ORDER BY _id")) {
                yield return new SourceRecord {
                    Key = $"T{row.GetInt64(0)}",
                    Kind = ObservationKind.TrackPoint,
                    Session = $"run {row.Integer(6) ?? 0}",
                    Latitude = row.Real(2),
                    Longitude = row.Real(3),
                    AltitudeMeters = row.Real(4),
                    AccuracyMeters = row.Real(5),
                }.At(row.Time(1));
            }
        }
    }
}
