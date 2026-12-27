using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>Reads the database backup of the WiGLE app: one record per row of its location table.</summary>
internal sealed class WigleDatabaseImporter : ICaptureImporter {
    public string ParserKey => "wigle_sqlite";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CaptureDatabase(path));

    private sealed class Reader(CaptureDatabase database) : ICaptureReader {
        private readonly Dictionary<string, long> _notes = [];

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() {
            // Later versions of the app added these columns.
            string Optional(string column) => database.HasColumn("network", column) ? $"n.{column}" : "NULL";

            string sql =
                $"""
                SELECT l._id, l.bssid, l.level, l.lat, l.lon, l.altitude, l.accuracy, l.time,
                       n.type, n.ssid, n.frequency, n.capabilities,
                       {Optional("rcois")}, {Optional("mfgrid")}, {Optional("service")}
                FROM location l LEFT JOIN network n ON n.bssid = l.bssid
                ORDER BY l._id
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                yield return Convert(row);
            }

            long unseen = database.Scalar("SELECT count(*) FROM network WHERE bssid NOT IN (SELECT bssid FROM location)");
            if (unseen > 0) {
                _notes["networks_without_sightings"] = unseen;
            }
        }

        public void Dispose() => database.Dispose();

        private static SourceRecord Convert(SqliteDataReader row) {
            string address = row.Text(1);
            string type = row.Text(8).ToUpperInvariant();
            int frequency = (int)row.Integer(10);

            List<SourceField> fields = [new("ssid", row.Text(9)), new("capabilities", row.Text(11)), new("rcois", row.Text(12))];
            fields.AddNumber("mfgrid", row.Integer(13)); // The app stores 0 when no manufacturer was reported.
            fields.Add(new SourceField("service", row.Text(14)));
            if (!WigleRadio.IsWifi(type)) {
                fields.AddNumber("frequency", frequency);
            }

            if (WigleRadio.IsCellular(type)) {
                fields.Add(new SourceField("bssid", address));
            }

            (int? megahertz, int? channel) = WigleRadio.Tuning(type, frequency, null);
            return new SourceRecord {
                Key = $"L{row.GetInt64(0)}",
                RadioType = type,
                Identifier = WigleRadio.Identifier(type, address),
                ObservedAt = row.IsDBNull(7) ? null : new Instant(row.GetInt64(7)),
                Latitude = row.Real(3),
                Longitude = row.Real(4),
                AltitudeMeters = row.Real(5),
                AccuracyMeters = row.Real(6),
                Signal = row.IsDBNull(2) ? null : (int)row.GetInt64(2),
                FrequencyMhz = megahertz,
                Channel = channel,
                Fields = fields,
            };
        }
    }
}
