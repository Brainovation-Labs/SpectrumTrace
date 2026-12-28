using System.Globalization;
using System.Text.Json;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads Wardrive Go's list of aircraft: the last known state of each, in the layout of ADS-B receivers. The positions
/// are the aircraft's own. Unlike other files, this small one is read as a whole.
/// </summary>
/// <remarks>
/// Receivers count <c>seen</c> back from the time of the file, <c>now</c>. Wardrive Go counts it back from the aircraft
/// it heard last, which can be weeks before the export: the newest entry always has 0. Comparing two exports with the
/// app's database showed that <c>now - seen</c> was 8 and 15 days late for every aircraft. So the file tells how far
/// apart its entries are, but not when any of them was heard.
/// </remarks>
internal sealed class AircraftImporter : ICaptureImporter {
    private const double MetersPerFoot = 0.3048;

    public string ParserKey => "wardrive_go_aircraft";

    public ICaptureReader Open(string path, ImportOptions options) {
        using Stream content = SourceFile.Open(path);
        return new Reader(ReadGuard.Run(() => JsonDocument.Parse(content)));
    }

    private sealed class Reader(JsonDocument document) : ICaptureReader {
        public IReadOnlyDictionary<string, long> Notes { get; } = new Dictionary<string, long>();

        public IReadOnlyDictionary<string, string> Details { get; } = Number(document.RootElement, "now") is { } now
            ? new Dictionary<string, string> { ["now"] = now.ToString(CultureInfo.InvariantCulture) }
            : [];

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() {
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("aircraft", out JsonElement list) || list.ValueKind != JsonValueKind.Array) {
                throw new ImportFormatException("The file has no list of aircraft.");
            }

            return list.EnumerateArray().Select((aircraft, index) => TryRead(aircraft, index + 1));
        }

        public void Dispose() => document.Dispose();

        private static double? Number(JsonElement parent, string name) =>
            parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

        private static SourceRecord TryRead(JsonElement aircraft, int number) {
            SourceRecord record = new() {
                Key = $"A{number}",
                RadioType = "AIRCRAFT",
                Kind = ObservationKind.SourceSummary,
                PositionOf = PositionSubject.Transmitter,
            };
            try {
                return Read(record, aircraft);
            } catch (InvalidOperationException) { // What .NET throws for a text that isn't valid Unicode.
                return record with { Problem = "The entry has unreadable characters." };
            }
        }

        private static SourceRecord Read(SourceRecord record, JsonElement aircraft) {
            if (aircraft.ValueKind != JsonValueKind.Object || !aircraft.TryGetProperty("hex", out JsonElement hex) || hex.ValueKind != JsonValueKind.String) {
                return record with { Problem = "The entry has no aircraft address.", Raw = aircraft.GetRawText() };
            }

            List<SourceField> fields = [];
            foreach (JsonProperty property in aircraft.EnumerateObject()) {
                if (property.Name is not ("hex" or "lat" or "lon")
                    && property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number) {
                    fields.AddText(property.Name, property.Value.ToString().Trim());
                }
            }

            double? seen = Number(aircraft, "seen");
            return (record with {
                Identifier = hex.GetString(),
                Latitude = Number(aircraft, "lat"),
                Longitude = Number(aircraft, "lon"),
                AltitudeMeters = Number(aircraft, "alt_baro") * MetersPerFoot,
                Fields = fields,
            }).At(new SourceTime(null, seen?.ToString(CultureInfo.InvariantCulture), seen is null ? TimeIssue.Missing : TimeIssue.Relative));
        }
    }
}
