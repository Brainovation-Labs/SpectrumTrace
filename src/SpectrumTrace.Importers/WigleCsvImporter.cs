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
        private static readonly string[] Required = ["MAC", "FirstSeen"];

        private const string FormatName = "WigleWifi-";

        private readonly CsvLines _lines;
        private readonly Dictionary<string, string> _details = [];
        private readonly List<string> _columns;
        private readonly Positions _at;
        private readonly Dictionary<string, long> _notes = [];
        private readonly bool _isWardriveGo;

        /// <summary>How many fields a row needs at least, so that it says what was heard and when.</summary>
        private readonly int _needed;

        private (string Text, SourceTime Time) _last = (string.Empty, new SourceTime(null, string.Empty, TimeIssue.Missing));

        public Reader(string path) {
            _lines = new CsvLines(CsvText.Open(path));
            string first = (Guard(_lines.Next) ?? string.Empty).Replace("\0", null, StringComparison.Ordinal);
            foreach (string item in first.Split(',')) {
                string[] pair = item.Split('=', 2);
                if (pair.Length == 2) {
                    _details[pair[0].Trim()] = pair[1].Trim();
                }
            }

            string format = first.Split(',')[0].Trim();
            Details = new Dictionary<string, string>(_details) {
                ["format_version"] = format.StartsWith(FormatName, StringComparison.Ordinal) ? format[FormatName.Length..] : format,
            };
            _isWardriveGo = _details.GetValueOrDefault("appRelease", string.Empty).StartsWith("WardriveGo", StringComparison.OrdinalIgnoreCase);
            _columns = [.. (_lines.NextRow(0, _ => true)?.Fields ?? []).Select(c => c.Trim())];
            Dictionary<string, int> positions = _columns.Index().DistinctBy(c => c.Item, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(c => c.Item, c => c.Index, StringComparer.OrdinalIgnoreCase);
            if (!Required.All(positions.ContainsKey)) {
                _lines.Dispose();
                throw new ImportFormatException("The file's column headings are missing or not the ones WiGLE uses.");
            }

            _at = new Positions(_columns, positions);
            _needed = Math.Max(Math.Max(_at.Address, _at.FirstSeen), _at.Type) + 1;
        }

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> Details { get; }

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => _details;

        public IEnumerable<SourceRecord> Read() {
            while (Guard(() => _lines.NextRow(_columns.Count, IsRow)) is { } row) {
                if (row.NulCharacters > 0) {
                    _notes["nul_characters"] = _notes.GetValueOrDefault("nul_characters") + row.NulCharacters;
                }

                if (row.Text.Length > 0) {
                    yield return row.Fields.Count < _needed ? Broken(row) : Convert(row);
                }
            }
        }

        public void Dispose() => _lines.Dispose();

        /// <summary>Rows are numbered from the first one after the headings, by the line they begin on.</summary>
        private static string Key(CsvRow row) => $"R{row.Line - 2}";

        private static int? Integer(string text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

        private static double? Real(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

        private static T Guard<T>(Func<T> read) {
            try {
                return read();
            } catch (InvalidDataException e) {
                throw new ImportFormatException("The compressed file is damaged or incomplete.", e);
            }
        }

        /// <summary>Whether fields begin with the address of a device or the numbers of a cell.</summary>
        private bool IsRow(List<string> fields) {
            string address = fields[_at.Address].Trim();
            return MacAddress.TryParse(address, out MacAddress _)
                || (address.Contains('_', StringComparison.Ordinal) && address.All(c => char.IsAsciiDigit(c) || c == '_'));
        }

        private SourceRecord Broken(CsvRow row) => new() {
            Key = Key(row),
            Problem = $"Expected {_columns.Count} fields but found {row.Fields.Count}.",
            Raw = row.Text,
            Fields = [.. row.Fields.Zip(_columns, (value, name) => new SourceField(name, value))],
        };

        /// <summary>Many rows in a row have the same time.</summary>
        private SourceTime Time(string text) {
            if (text != _last.Text) {
                // The format's times are UTC. A program that departs from it and states an offset is taken at its word.
                _last = (text, SourceTime.FromIso(text, TimeZoneInfo.Utc));
            }

            return _last.Time;
        }

        private SourceRecord Convert(CsvRow row) {
            List<string> fields = row.Fields;
            string Get(int position) => position >= 0 && position < fields.Count ? fields[position] : string.Empty;

            // The oldest files have no Type column, because WiGLE then recorded nothing but Wi-Fi.
            string type = _at.Type >= 0 ? Get(_at.Type).Trim().ToUpperInvariant() : "WIFI";
            string address = Get(_at.Address);
            WifiTuning tuning = WigleRadio.Tuning(type, Integer(Get(_at.Frequency)), Integer(Get(_at.Channel)));

            // Wardrive Go also lists clients and Bluetooth devices, which have no security to report. If it knows the brand,
            // it writes that in place of a name. Leaving out the name also keeps a client from counting as a hidden network.
            bool isBrand = _isWardriveGo && !WigleRadio.IsCellular(type) && WardriveGoLabels.Contains(Get(_at.Name));
            bool isLabel = isBrand && Get(_at.Security).Length == 0;
            if (isBrand && !isLabel) {
                _notes["brands_kept_as_names"] = _notes.GetValueOrDefault("brands_kept_as_names") + 1;
            }

            List<SourceField> named = new(_at.Others.Length + 3);
            foreach (int i in _at.Others) {
                if (i < fields.Count) {
                    named.Add(new SourceField(isLabel && i == _at.Name ? "notable_maker" : _columns[i], fields[i]));
                }
            }

            // What the file has in these columns, where it isn't what the record's own properties say.
            if (tuning.Megahertz is null) {
                named.Add(new SourceField("Frequency", Get(_at.Frequency)));
            }

            if (tuning.Channel is null || tuning.IsDerived) {
                named.Add(new SourceField("Channel", Get(_at.Channel)));
            }

            if (WigleRadio.IsCellular(type)) {
                named.Add(new SourceField("MAC", address));
            }

            SourceTime time = Time(Get(_at.FirstSeen));
            return new SourceRecord {
                Key = Key(row),
                RadioType = type,
                Identifier = WigleRadio.Identifier(type, address),
                ObservedAt = time.At,
                WrittenTime = time.Written,
                TimeIssue = time.Issue,
                LacksOffset = time.Wall is not null,
                Latitude = Real(Get(_at.Latitude)),
                Longitude = Real(Get(_at.Longitude)),
                AltitudeMeters = Real(Get(_at.Altitude)),
                AccuracyMeters = Real(Get(_at.Accuracy)),
                Signal = Integer(Get(_at.Signal)),
                FrequencyMhz = tuning.Megahertz,
                Channel = tuning.Channel,
                IsChannelDerived = tuning.IsDerived,
                Fields = named,
                Raw = row.Text,
            };
        }

        /// <summary>Where the columns are, looked up once for the whole file. -1 stands for one that the file lacks.</summary>
        private sealed class Positions {
            public Positions(List<string> names, Dictionary<string, int> columns) {
                HashSet<string> measurements = new(StringComparer.OrdinalIgnoreCase);
                int Measurement(string column) {
                    measurements.Add(column);
                    return columns.GetValueOrDefault(column, -1);
                }

                Address = Measurement("MAC");
                FirstSeen = Measurement("FirstSeen");
                Channel = Measurement("Channel");
                Frequency = Measurement("Frequency");
                Signal = Measurement("RSSI");
                Latitude = Measurement("CurrentLatitude");
                Longitude = Measurement("CurrentLongitude");
                Altitude = Measurement("AltitudeMeters");
                Accuracy = Measurement("AccuracyMeters");
                Type = Measurement("Type");
                Name = columns.GetValueOrDefault("SSID", -1);
                Security = columns.GetValueOrDefault("AuthMode", -1);
                Others = [.. names.Index().Where(n => !measurements.Contains(n.Item)).Select(n => n.Index)];
            }

            public int Address { get; }

            public int FirstSeen { get; }

            public int Channel { get; }

            public int Frequency { get; }

            public int Signal { get; }

            public int Latitude { get; }

            public int Longitude { get; }

            public int Altitude { get; }

            public int Accuracy { get; }

            public int Type { get; }

            public int Name { get; }

            public int Security { get; }

            /// <summary>The columns that don't become measurements. They are passed on as named fields.</summary>
            public int[] Others { get; }
        }
    }
}
