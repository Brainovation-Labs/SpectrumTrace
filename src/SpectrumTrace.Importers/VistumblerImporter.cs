using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads Vistumbler's detailed CSV, which has a line for every reading. Depending on the version, it starts with a line
/// of column names or doesn't.
/// </summary>
internal sealed partial class VistumblerImporter : ICaptureImporter {
    private static readonly string[] Columns =
    [
        "SSID", "BSSID", "MANUFACTURER", "SIGNAL", "AUTHENTICATION", "ENCRYPTION", "RADIO TYPE", "CHANNEL", "BTX", "OTX", "NETWORK TYPE",
        "LABEL", "LATITUDE", "LONGITUDE", "SATELLITES", "HDOP", "ALTITUDE", "HEIGHT OF GEOID", "SPEED(km/h)", "SPEED(MPH)", "TRACK ANGLE",
        "DATE(UTC)", "TIME(UTC)",
    ];

    public string ParserKey => "vistumbler_csv";

    public static bool Recognizes(string text) {
        string line = text.Split('\n', 2)[0].TrimEnd('\r');
        return IsHeader(line) || (CsvText.Split(line) is { } fields && fields.Count == Columns.Length
            && MacAddress.TryParse(fields[1], out MacAddress _) && Date().IsMatch(fields[21]) && Time().IsMatch(fields[22]));
    }

    public ICaptureReader Open(string path, ImportOptions options) => new LineReader(path, TimeZoneInfo.Utc, null, Read);

    private static bool IsHeader(string line) => line.StartsWith("SSID,BSSID,MANUFACTURER,SIGNAL,AUTHENTICATION,", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<SourceRecord> Read(CsvLines lines, TimeZoneInfo zone) {
        IReadOnlyList<string> columns = Columns;
        long number = 0;
        while (lines.Next() is { } line) {
            long first = ++number;
            if (first == 1 && IsHeader(line)) {
                columns = CsvText.Split(line) ?? columns;
                continue;
            }

            if (string.IsNullOrWhiteSpace(line)) {
                continue;
            }

            (List<string>? fields, int used) = lines.Split(line);
            number += used;
            SourceRecord record = new() { Key = $"L{first}", RadioType = "WIFI", Raw = line };
            yield return fields is null || fields.Count < columns.Count
                ? record with { Problem = "The line has too few columns or a misplaced quotation mark." }
                : Read(record, name => fields.ElementAtOrDefault(IndexOf(columns, name)) ?? string.Empty);
        }
    }

    private static int IndexOf(IReadOnlyList<string> columns, string name) {
        for (int i = 0; i < columns.Count; i++) {
            if (columns[i].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) {
                return i;
            }
        }

        return -1;
    }

    private static SourceRecord Read(SourceRecord record, Func<string, string> get) {
        List<SourceField> fields = [];
        fields.AddName(get("SSID"), true);
        fields.AddText("authentication", get("AUTHENTICATION"));
        fields.AddText("encryption", get("ENCRYPTION"));
        fields.AddText("manuf", get("MANUFACTURER"));
        fields.AddText("network_type", get("NETWORK TYPE"));
        fields.AddText("signal_percent", get("SIGNAL")); // Windows gives a quality in percent, which isn't dBm.
        string address = get("BSSID").Trim();
        return (record with {
            Identifier = address,
            Channel = SourceText.Whole(get("CHANNEL")) is { } channel and > 0 ? channel : null,
            Latitude = SourceText.Real(get("LATITUDE")),
            Longitude = SourceText.Real(get("LONGITUDE")),
            AltitudeMeters = SourceText.Real(get("ALTITUDE")),
            Fields = fields,
            Problem = MacAddress.TryParse(address, out MacAddress _) ? null : "The line has no valid device address.",
        }).At(SourceTime.FromIso($"{get("DATE(UTC)")} {get("TIME(UTC)")}", TimeZoneInfo.Utc));
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Date();

    [GeneratedRegex(@"^\d{2}:\d{2}:\d{2}(\.\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Time();
}
