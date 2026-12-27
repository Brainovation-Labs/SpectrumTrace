using System.Globalization;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the CSV format that WiGLE defined and Wardrive Go also writes. Its times are UTC: WiGLE's description of the
/// format says so, and every sighting that also appears in a WiGLE database backup has the same instant there.
/// </summary>
internal sealed class WigleCsvImporter : ICaptureImporter {
    public string ParserKey => "wigle_csv";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(path);

    private sealed class Reader : ICaptureReader {
        private static readonly string[] Required = ["MAC", "FirstSeen", "RSSI", "CurrentLatitude", "CurrentLongitude"];

        /// <summary>K stands for Z, an offset such as -07:00, or nothing.</summary>
        private static readonly string[] TimeFormats =
        [
            "yyyy-MM-dd HH:mm:ssK", "yyyy-MM-dd HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        ];

        /// <summary>Columns that become measurements. All others are passed on as named fields.</summary>
        private static readonly HashSet<string> Measurements = new(StringComparer.OrdinalIgnoreCase) {
            "MAC", "FirstSeen", "Channel", "Frequency", "RSSI", "CurrentLatitude", "CurrentLongitude",
            "AltitudeMeters", "AccuracyMeters", "Type",
        };

        private readonly CsvLines _lines;
        private readonly Dictionary<string, string> _details = [];
        private readonly List<string> _columns;
        private readonly Dictionary<string, int> _positions;
        private readonly Dictionary<string, long> _notes = [];
        private readonly bool _isWardriveGo;

        public Reader(string path) {
            _lines = new CsvLines(CsvText.Open(path));
            foreach (string item in (_lines.Next() ?? string.Empty).Split(',')) {
                string[] pair = item.Split('=', 2);
                if (pair.Length == 2) {
                    _details[pair[0].Trim()] = pair[1].Trim();
                }
            }

            _isWardriveGo = _details.GetValueOrDefault("appRelease", string.Empty).StartsWith("WardriveGo", StringComparison.OrdinalIgnoreCase);
            _columns = CsvText.Split(_lines.Next() ?? string.Empty) ?? [];
            _positions = _columns.Index().DistinctBy(c => c.Item, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(c => c.Item, c => c.Index, StringComparer.OrdinalIgnoreCase);
            if (!Required.All(_positions.ContainsKey)) {
                _lines.Dispose();
                throw new ImportFormatException("The file's column headings are missing or not the ones WiGLE uses.");
            }
        }

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => _details;

        public IEnumerable<SourceRecord> Read() {
            long number = 0;
            while (Guard(_lines.Next) is { } line) {
                number++;
                if (line.Length == 0) {
                    continue;
                }

                string key = $"R{number}";
                (List<string>? fields, int used) = Guard(() => _lines.Split(line));
                number += used;
                if (fields is not null && fields.Any(f => f.Contains('\0', StringComparison.Ordinal))) {
                    _notes["rows_with_nul_characters"] = _notes.GetValueOrDefault("rows_with_nul_characters") + 1;
                    fields = fields.ConvertAll(f => f.Replace("\0", null, StringComparison.Ordinal));
                }

                yield return fields is null ? Broken(key, line, "The quotation marks don't match up.")
                    : fields.Count != _columns.Count ? Broken(key, line, $"Expected {_columns.Count} fields but found {fields.Count}.")
                    : Convert(key, line, fields);
            }
        }

        public void Dispose() => _lines.Dispose();

        private static SourceRecord Broken(string key, string line, string problem) => new() { Key = key, Problem = problem, Raw = line };

        private static int? Integer(string text) =>
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : null;

        private static double? Real(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

        /// <summary>A program that departs from the format and does state an offset is taken at its word.</summary>
        private static Instant? Time(string text) => DateTimeOffset.TryParseExact(
            text, TimeFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? Instant.From(value) : null;

        private static T Guard<T>(Func<T> read) {
            try {
                return read();
            } catch (InvalidDataException e) {
                throw new ImportFormatException("The compressed file is damaged or incomplete.", e);
            }
        }

        private SourceRecord Convert(string key, string line, List<string> fields) {
            string Get(string column) => _positions.TryGetValue(column, out int position) ? fields[position] : string.Empty;

            // The oldest files have no Type column, because WiGLE then recorded nothing but Wi-Fi.
            string type = _positions.ContainsKey("Type") ? Get("Type").ToUpperInvariant() : "WIFI";
            string address = Get("MAC");
            (int? frequency, int? channel) = WigleRadio.Tuning(type, Integer(Get("Frequency")), Integer(Get("Channel")));

            // Wardrive Go also lists clients, which have no security to report. If it knows the brand, it writes that in
            // place of a network name. Leaving out the name also keeps the device from counting as a hidden network.
            bool isLabel = _isWardriveGo && WigleRadio.IsWifi(type) && Get("AuthMode").Length == 0 && WardriveGoLabels.Contains(Get("SSID"));
            List<SourceField> named = [];
            for (int i = 0; i < _columns.Count; i++) {
                if (isLabel && _columns[i].Equals("SSID", StringComparison.OrdinalIgnoreCase)) {
                    named.Add(new SourceField("notable_maker", fields[i]));
                } else if (!Measurements.Contains(_columns[i])) {
                    named.Add(new SourceField(_columns[i], fields[i]));
                }
            }

            if (!WigleRadio.IsWifi(type)) {
                named.Add(new SourceField("Frequency", Get("Frequency")));
                named.Add(new SourceField("Channel", Get("Channel")));
            }

            if (WigleRadio.IsCellular(type)) {
                named.Add(new SourceField("MAC", address));
            }

            return new SourceRecord {
                Key = key,
                RadioType = type,
                Identifier = WigleRadio.Identifier(type, address),
                ObservedAt = Time(Get("FirstSeen")),
                Latitude = Real(Get("CurrentLatitude")),
                Longitude = Real(Get("CurrentLongitude")),
                AltitudeMeters = Real(Get("AltitudeMeters")),
                AccuracyMeters = Real(Get("AccuracyMeters")),
                Signal = Integer(Get("RSSI")),
                FrequencyMhz = frequency,
                Channel = channel,
                Fields = named,
                Raw = line,
            };
        }
    }
}
