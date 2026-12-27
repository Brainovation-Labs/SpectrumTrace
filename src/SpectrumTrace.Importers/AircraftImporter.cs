using System.Globalization;
using System.Text.Json;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads Wardrive Go's list of aircraft: the last known state of each, in the layout of ADS-B receivers. The positions
/// are the aircraft's own. Unlike other files, this small one is read as a whole.
/// </summary>
internal sealed class AircraftImporter : ICaptureImporter {
    private const double MetersPerFoot = 0.3048;

    public string ParserKey => "wardrive_go_aircraft";

    public ICaptureReader Open(string path, ImportOptions options) {
        using Stream content = SourceFile.Open(path);
        return new Reader(ReadGuard.Run(() => JsonDocument.Parse(content)));
    }

    private sealed class Reader(JsonDocument document) : ICaptureReader {
        public IReadOnlyDictionary<string, long> Notes { get; } = new Dictionary<string, long>();

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() {
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("aircraft", out JsonElement list) || list.ValueKind != JsonValueKind.Array) {
                throw new ImportFormatException("The file has no list of aircraft.");
            }

            double? now = Number(document.RootElement, "now");
            return list.EnumerateArray().Select((aircraft, index) => TryRead(aircraft, index + 1, now));
        }

        public void Dispose() => document.Dispose();

        private static double? Number(JsonElement parent, string name) =>
            parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

        private static SourceRecord TryRead(JsonElement aircraft, int number, double? now) {
            SourceRecord record = new() {
                Key = $"A{number}",
                RadioType = "AIRCRAFT",
                Kind = ObservationKind.SourceSummary,
                PositionOf = PositionSubject.Transmitter,
            };
            try {
                return Read(record, aircraft, now);
            } catch (InvalidOperationException) { // What .NET throws for a text that isn't valid Unicode.
                return record with { Problem = "The entry has unreadable characters." };
            }
        }

        private static SourceRecord Read(SourceRecord record, JsonElement aircraft, double? now) {
            if (aircraft.ValueKind != JsonValueKind.Object || !aircraft.TryGetProperty("hex", out JsonElement hex) || hex.ValueKind != JsonValueKind.String) {
                return record with { Problem = "The entry has no aircraft address.", Raw = aircraft.GetRawText() };
            }

            List<SourceField> fields = [];
            foreach (JsonProperty property in aircraft.EnumerateObject()) {
                if (property.Name is not ("hex" or "lat" or "lon" or "seen")
                    && property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number) {
                    fields.AddText(property.Name, property.Value.ToString().Trim());
                }
            }

            // "seen" counts the seconds since the aircraft was last heard, back from the time of the file.
            double? seen = Number(aircraft, "seen");
            SourceTime time = now is { } end && seen is { } ago
                ? SourceTime.FromUnixMilliseconds((long)Math.Floor((end - ago) * 1000), string.Create(CultureInfo.InvariantCulture, $"{end} - {ago}"))
                : new SourceTime(null, null, TimeIssue.Missing);
            return (record with {
                Identifier = hex.GetString(),
                Latitude = Number(aircraft, "lat"),
                Longitude = Number(aircraft, "lon"),
                AltitudeMeters = Number(aircraft, "alt_baro") * MetersPerFoot,
                Fields = fields,
            }).At(time);
        }
    }
}
