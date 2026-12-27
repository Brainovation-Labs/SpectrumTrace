using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads airodump-ng's running log (<c>*.log.csv</c>), which has a line for every reading of an access point or client.
/// It repeats the last reading of a device many times a second.
/// </summary>
internal sealed class AirodumpLogImporter : ICaptureImporter {
    private const int Columns = 11;

    public string ParserKey => "airodump_log";

    public ICaptureReader Open(string path, ImportOptions options) => new LineReader(path, options.TimeZone, FirstTime(path), Read);

    private static DateTime? FirstTime(string path) => ReadGuard.Run(() => {
        using CsvLines lines = new(CsvText.Open(path));
        lines.Next();
        return SourceTime.FromIso(lines.Next()?.Split(',')[0], null).Wall;
    });

    private static IEnumerable<SourceRecord> Read(CsvLines lines, TimeZoneInfo zone) {
        lines.Next();
        (string Text, SourceTime Time) last = (string.Empty, default);
        long number = 1;
        while (lines.Next() is { } line) {
            number++;
            if (string.IsNullOrWhiteSpace(line)) {
                continue;
            }

            // Names are written without quotes even if they have commas, so the other columns are counted from both ends.
            string[] f = line.Split(',');
            SourceRecord record = new() { Key = $"L{number}", RadioType = "WIFI", Raw = line };
            if (f.Length < Columns) {
                yield return record with { Problem = "The line has too few columns." };
                continue;
            }

            if (f[0] != last.Text) {
                last = (f[0], SourceTime.FromIso(f[0], zone));
            }

            string kind = f[^1].Trim();
            List<SourceField> fields = [];
            fields.AddName(string.Join(',', f[2..^8]), kind == "AP");
            fields.AddText("security", f[^6].Trim());
            fields.AddText("device_kind", kind);
            fields.AddPower(f[^7]);
            string address = f[^8].Trim();
            yield return (record with {
                Identifier = address,
                Signal = SourceText.Signal(f[^7]),
                Latitude = SourceText.Real(f[^5]),
                Longitude = SourceText.Real(f[^4]),
                Fields = fields,
                Problem = MacAddress.TryParse(address, out MacAddress _) ? null : "The line has no valid device address.",
            }).At(last.Time);
        }
    }
}

/// <summary>
/// Reads airodump-ng's summary of a session (<c>*-01.csv</c>): a table of access points, then one of clients. The last
/// column can hold a network's password. It is never read, and is left out of <see cref="SourceRecord.Raw"/>.
/// </summary>
internal sealed class AirodumpSummaryImporter : ICaptureImporter {
    private const int AccessPointColumns = 15;
    private const int ClientColumns = 7;

    public string ParserKey => "airodump_summary";

    public ICaptureReader Open(string path, ImportOptions options) => new LineReader(path, options.TimeZone, FirstTime(path), Read);

    /// <summary>The tables aren't sorted by time.</summary>
    private static DateTime? FirstTime(string path) => ReadGuard.Run(() => {
        using CsvLines lines = new(CsvText.Open(path));
        return Rows(lines).Min(r => SourceTime.FromIso(r.Text.Split(',', 3).ElementAtOrDefault(1), null).Wall);
    });

    private static IEnumerable<(long Number, string Text, bool IsClient)> Rows(CsvLines lines) {
        bool isClient = false;
        long number = 0;
        while (lines.Next() is { } line) {
            number++;
            if (line.StartsWith("Station MAC,", StringComparison.Ordinal)) {
                isClient = true;
            } else if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith("BSSID,", StringComparison.Ordinal)) {
                yield return (number, line, isClient);
            }
        }
    }

    private static IEnumerable<SourceRecord> Read(CsvLines lines, TimeZoneInfo zone) =>
        Rows(lines).Select(r => (r.IsClient ? ReadClient(r.Text, zone) : ReadAccessPoint(r.Text, zone)) with { Key = $"L{r.Number}" });

    private static SourceRecord ReadAccessPoint(string line, TimeZoneInfo zone) {
        string[] f = line.Split(',');

        // In a line with too few columns the password can be further left, but it is still the last one.
        string raw = string.Join(',', f[..^1]);
        if (f.Length < AccessPointColumns) {
            return Damaged(raw);
        }

        List<SourceField> fields = [];
        string name = string.Join(',', f[13..^1]);
        fields.AddName(name.StartsWith(' ') ? name[1..] : name, true);
        fields.AddText("privacy", f[5].Trim());
        fields.AddText("cipher", f[6].Trim());
        fields.AddText("authentication", f[7].Trim());
        fields.AddText("device_kind", "AP");
        fields.AddPower(f[8]);
        return Summarize(raw, f[0], f[1], f[2], f[8], fields, zone) with {
            Channel = SourceText.Whole(f[3]) is { } channel and > 0 ? channel : null,
            PacketCount = SourceText.Whole(f[9]) + SourceText.Whole(f[10]),
        };
    }

    private static SourceRecord ReadClient(string line, TimeZoneInfo zone) {
        string[] f = line.Split(',');
        if (f.Length < ClientColumns) {
            return Damaged(line);
        }

        List<SourceField> fields = [];
        if (MacAddress.TryParse(f[5], out MacAddress accessPoint)) { // Otherwise it says "(not associated)".
            fields.Add(new SourceField("associated_bssid", accessPoint.ToString()));
        }

        // A comma in a name can't be told from one between two names.
        foreach (string probed in f[6..]) {
            fields.AddText("probed_ssid", probed.Trim());
        }

        fields.AddText("device_kind", "Client");
        fields.AddPower(f[3]);
        return Summarize(line, f[0], f[1], f[2], f[3], fields, zone) with { PacketCount = SourceText.Whole(f[4]) };
    }

    private static SourceRecord Damaged(string raw) => new() {
        Key = string.Empty,
        RadioType = "WIFI",
        Kind = ObservationKind.SourceSummary,
        Raw = raw,
        Problem = "The line has too few columns.",
    };

    private static SourceRecord Summarize(
        string raw, string address, string first, string last, string power, List<SourceField> fields, TimeZoneInfo zone) => new SourceRecord {
            Key = string.Empty,
            RadioType = "WIFI",
            Identifier = address.Trim(),
            WindowEnd = SourceTime.FromIso(last, zone).At,
            Signal = SourceText.Signal(power),
            Kind = ObservationKind.SourceSummary,
            Fields = fields,
            Raw = raw,
            Problem = MacAddress.TryParse(address, out MacAddress _) ? null : "The line has no valid device address.",
        }.At(SourceTime.FromIso(first.Trim(), zone));
}

/// <summary>One pass over a text file whose times are local.</summary>
internal sealed class LineReader : ICaptureReader {
    private readonly TimeZoneInfo _zone;
    private readonly CsvLines _lines;
    private readonly IReadOnlyDictionary<string, string> _clock;
    private readonly Func<CsvLines, TimeZoneInfo, IEnumerable<SourceRecord>> _read;

    public LineReader(string path, TimeZoneInfo? zone, DateTime? first, Func<CsvLines, TimeZoneInfo, IEnumerable<SourceRecord>> read) {
        _clock = LocalClock.Check(path, first, zone);
        _zone = zone!;
        _read = read;
        _lines = new CsvLines(CsvText.Open(path));
    }

    public IReadOnlyDictionary<string, long> Notes => new Dictionary<string, long>();

    public IReadOnlyDictionary<string, string> DescribeSession(string session) => _clock;

    public IEnumerable<SourceRecord> Read() => _read(_lines, _zone).Guarded();

    public void Dispose() => _lines.Dispose();
}

internal static class MonitorFieldExtensions {
    /// <param name="isNetwork">An empty name then means that the network hides it. Some programs write it as NUL characters.</param>
    public static void AddName(this List<SourceField> fields, string name, bool isNetwork) {
        name = name.Replace("\0", string.Empty, StringComparison.Ordinal);
        if (isNetwork || !string.IsNullOrWhiteSpace(name)) {
            fields.Add(new SourceField("name", string.IsNullOrWhiteSpace(name) ? string.Empty : name));
        }
    }

    /// <summary>Keeps the text of a signal strength that <see cref="SourceText.Signal"/> doesn't accept.</summary>
    public static void AddPower(this List<SourceField> fields, string text) {
        if (SourceText.Signal(text) is null) {
            fields.AddText("power", text.Trim());
        }
    }
}
