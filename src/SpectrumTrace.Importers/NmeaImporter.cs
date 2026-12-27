using System.Globalization;
using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the track in a log of what a GPS receiver said (NMEA 0183). The sentences RMC and GGA are used, and those with
/// the same time become one point.
/// </summary>
internal sealed partial class NmeaImporter : ICaptureImporter {
    public string ParserKey => "nmea";

    public static bool Recognizes(string text) => text.StartsWith('$') && FirstSentence().IsMatch(text);

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CsvLines(CsvText.Open(path)));

    [GeneratedRegex(@"^\$[A-Z]{2}(?:RMC|GGA),[\d.]*,", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex FirstSentence();

    private sealed class Reader(CsvLines lines) : ICaptureReader {
        private readonly Dictionary<string, long> _notes = [];

        /// <summary>The day of the last point, because GGA sentences have only a time.</summary>
        private DateOnly? _day;
        private TimeSpan _lastTime;

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() => ReadPoints().Guarded();

        public void Dispose() => lines.Dispose();

        private static bool HasValidChecksum(string sentence, int star) {
            int sum = 0;
            foreach (char c in sentence.AsSpan(1, star - 1)) {
                sum ^= c;
            }

            return int.TryParse(sentence.AsSpan(star + 1).Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int expected) && sum == expected;
        }

        /// <summary>Degrees and minutes without anything between them: <c>4807.038,N</c> is 48 degrees and 7.038 minutes.</summary>
        private static double? Degrees(string text, string hemisphere) {
            if (SourceText.Real(text) is not { } value || value < 0 || hemisphere is not ("N" or "S" or "E" or "W")) {
                return null;
            }

            double degrees = Math.Floor(value / 100);
            return (degrees + ((value - (degrees * 100)) / 60)) * (hemisphere is "S" or "W" ? -1 : 1);
        }

        private static TimeSpan? Time(string text) =>
            TimeSpan.TryParseExact(text.Split('.')[0], "hhmmss", CultureInfo.InvariantCulture, out TimeSpan time)
                ? time + TimeSpan.FromMilliseconds(int.TryParse(
                    text.Contains('.') ? text.Split('.')[1].PadRight(3, '0')[..3] : "0", NumberStyles.None, CultureInfo.InvariantCulture, out int fraction) ? fraction : 0)
                : null;

        private IEnumerable<SourceRecord> ReadPoints() {
            Point? point = null;
            long number = 0;
            while (lines.Next() is { } line) {
                number++;
                if (Fields(line.Trim()) is not { } f) {
                    continue;
                }

                if (point is not null && point.Time != f[1]) {
                    if (Finish(point) is { } record) {
                        yield return record;
                    }

                    point = null;
                }

                point ??= new Point(number, f[1]);
                if (f[0].EndsWith("RMC", StringComparison.Ordinal)) {
                    point.IsFix &= f[2] == "A";
                    (point.Latitude, point.Longitude) = (Degrees(f[3], f[4]), Degrees(f[5], f[6]));
                    point.Date = f[9];
                } else {
                    point.IsFix &= f[6] is not ("" or "0");
                    (point.Latitude, point.Longitude) = (Degrees(f[2], f[3]), Degrees(f[4], f[5]));
                    point.Altitude = SourceText.Real(f[9]);
                    point.Satellites = f[7];
                    point.Hdop = f[8];
                }
            }

            if (point is not null && Finish(point) is { } last) {
                yield return last;
            }
        }

        /// <returns>The fields of a sentence that we use, or null.</returns>
        private string[]? Fields(string line) {
            if (!line.StartsWith('$')) {
                if (line.Length > 0) {
                    _notes.Count("other_lines");
                }

                return null;
            }

            int star = line.LastIndexOf('*');
            if (star >= 0 && !HasValidChecksum(line, star)) {
                _notes.Count("damaged_sentences");
                return null;
            }

            string[] fields = (star < 0 ? line : line[..star]).Split(',');
            bool isRmc = fields[0].Length == 6 && fields[0].EndsWith("RMC", StringComparison.Ordinal);
            if (!isRmc && !(fields[0].Length == 6 && fields[0].EndsWith("GGA", StringComparison.Ordinal))) {
                return null; // Satellites, speeds and so on.
            }

            if (fields.Length < 10) {
                _notes.Count("damaged_sentences");
                return null;
            }

            return fields;
        }

        private SourceRecord? Finish(Point point) {
            SourceTime time = Resolve(point);
            if (!point.IsFix) {
                _notes.Count("points_without_fix");
                return null;
            }

            List<SourceField> fields = [];
            fields.AddText("satellites", point.Satellites);
            fields.AddText("hdop", point.Hdop);
            return new SourceRecord {
                Key = $"L{point.Line}",
                Kind = ObservationKind.TrackPoint,
                Latitude = point.Latitude,
                Longitude = point.Longitude,
                AltitudeMeters = point.Altitude,
                Fields = fields,
            }.At(time);
        }

        private SourceTime Resolve(Point point) {
            string written = point.Date is { Length: > 0 } ? $"{point.Date} {point.Time}" : point.Time;
            if (point.Time.Length == 0) {
                return new SourceTime(null, written, TimeIssue.Missing);
            }

            if (Time(point.Time) is not { } time) {
                return new SourceTime(null, written, TimeIssue.Unreadable);
            }

            if (point.Date is { Length: > 0 }) {
                if (point.Date.Length != 6 || !int.TryParse(point.Date[4..], NumberStyles.None, CultureInfo.InvariantCulture, out int year)
                    || !DateOnly.TryParseExact(
                        $"{(year < 80 ? 20 : 19)}{point.Date[4..]}{point.Date[2..4]}{point.Date[..2]}", "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateOnly day)) {
                    return new SourceTime(null, written, TimeIssue.Unreadable);
                }

                _day = day;
            } else if (_day is { } known && _lastTime - time > TimeSpan.FromHours(12)) {
                _day = known.AddDays(1); // It went past midnight.
            }

            _lastTime = time;
            return _day is { } date
                ? SourceTime.FromUnixMilliseconds((long)(date.ToDateTime(TimeOnly.MinValue) + time - DateTime.UnixEpoch).TotalMilliseconds, written)
                : new SourceTime(null, written, TimeIssue.Missing);
        }

        private sealed class Point(long line, string time) {
            public long Line { get; } = line;

            public string Time { get; } = time;

            public string? Date { get; set; }

            public bool IsFix { get; set; } = true;

            public double? Latitude { get; set; }

            public double? Longitude { get; set; }

            public double? Altitude { get; set; }

            public string Satellites { get; set; } = string.Empty;

            public string Hdop { get; set; } = string.Empty;
        }
    }
}
