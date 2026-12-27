using System.Xml.Linq;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the network list that Kismet wrote as CSV before it had databases, and that airodump-ng still writes
/// (<c>*.kismet.csv</c>).
/// </summary>
internal sealed class KismetCsvImporter : ICaptureImporter {
    private const int Columns = 39;

    /// <summary>The columns after the name, which may itself contain semicolons. The line ends with an empty one.</summary>
    private const int AfterName = Columns - 3;

    private const int FirstTimeFromEnd = 20;

    public string ParserKey => "kismet_csv";

    public ICaptureReader Open(string path, ImportOptions options) => new LineReader(path, options.TimeZone, FirstTime(path), Read);

    private static DateTime? FirstTime(string path) => ReadGuard.Run(() => {
        using CsvLines lines = new(CsvText.Open(path));
        return Rows(lines).Min(r => r.Fields is { } f ? SourceTime.FromCtime(f[^FirstTimeFromEnd], null).Wall : null);
    });

    private static IEnumerable<(long Number, string Text, string[]? Fields)> Rows(CsvLines lines) {
        lines.Next();
        long number = 1;
        while (lines.Next() is { } line) {
            number++;
            if (!string.IsNullOrWhiteSpace(line)) {
                string[] fields = line.Split(';');
                yield return (number, line, fields.Length >= Columns ? fields : null);
            }
        }
    }

    private static IEnumerable<SourceRecord> Read(CsvLines lines, TimeZoneInfo zone) => Rows(lines).Select(r => Read(r.Number, r.Text, r.Fields, zone));

    private static SourceRecord Read(long number, string line, string[]? f, TimeZoneInfo zone) {
        SourceRecord record = new() { Key = $"L{number}", RadioType = "WIFI", Kind = ObservationKind.SourceSummary, Raw = line };
        if (f is null) {
            return record with { Problem = "The line has too few columns." };
        }

        // Counted from the end: FirstTime, LastTime, BestQuality, BestSignal, BestNoise, eight limits of the area, the
        // best position (latitude, longitude, altitude), DataSize, IPType, IP and the empty column.
        string address = f[^AfterName].Trim();
        string signal = f[^(FirstTimeFromEnd - 3)];
        string quality = f[^(FirstTimeFromEnd - 2)];

        // airodump-ng writes "0" for the kind of IP address, Kismet a word.
        bool isFromKismet = SourceText.Whole(f[^3]) is null;

        // airodump-ng puts the signal in the column for the quality. Neither column is dBm unless it is negative.
        int? strength = SourceText.Signal(signal) is { } s and < 0 ? s : SourceText.Signal(quality) is { } q and < 0 ? q : null;
        List<SourceField> fields = [];
        string name = string.Join(';', f[2..^AfterName]);
        fields.AddName(isFromKismet ? KismetText.OldName(name) : name, f[1] != "probe");
        fields.AddText("security", f[^(Columns - 7)].Trim());
        fields.AddText("network_type", f[1].Trim());
        if (strength is null) {
            fields.AddText("best_quality", quality.Trim());
            fields.AddText("best_signal", signal.Trim());
        }

        return (record with {
            Identifier = address,
            WindowEnd = SourceTime.FromCtime(f[^(FirstTimeFromEnd - 1)], zone).At,
            Signal = strength,
            Channel = SourceText.Whole(f[^(Columns - 5)]) is { } channel and > 0 ? channel : null,
            PacketCount = SourceText.Whole(f[^(Columns - 16)]),
            Latitude = SourceText.Real(f[^7]),
            Longitude = SourceText.Real(f[^6]),
            AltitudeMeters = isFromKismet ? KismetText.Meters(SourceText.Real(f[^5])) : SourceText.Real(f[^5]),
            Fields = fields,
            Problem = MacAddress.TryParse(address, out MacAddress _) ? null : "The line has no valid device address.",
        }).At(SourceTime.FromCtime(f[^FirstTimeFromEnd], zone));
    }
}

/// <summary>
/// Reads the XML that Kismet wrote before it had databases, and that airodump-ng still writes (<c>*.netxml</c>): the
/// networks, each with its clients.
/// </summary>
internal sealed class KismetXmlImporter : ICaptureImporter {
    public string ParserKey => "kismet_netxml";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(path, options.TimeZone);

    private sealed class Reader : ICaptureReader {
        private readonly XmlCapture _xml;
        private readonly TimeZoneInfo _zone;
        private readonly Dictionary<string, string> _details;
        private readonly Dictionary<string, long> _notes = [];
        private readonly bool _isFromKismet;

        public Reader(string path, TimeZoneInfo? zone) {
            (DateTime? first, string? program) = ReadGuard.Run(() => {
                using XmlCapture xml = OpenXml(path);
                xml.Reader.MoveToContent();
                return (SourceTime.FromCtime(xml.Reader.GetAttribute("start-time"), null).Wall, xml.Reader.GetAttribute("kismet-version"));
            });
            _details = new Dictionary<string, string>(LocalClock.Check(path, first, zone));
            if (program is not null) {
                _details["program"] = program;
            }

            // Kismet writes its version, like "2013.03.R1" or "old-2009.05.R1". Others write their own name.
            _isFromKismet = program is not null
                && (char.IsAsciiDigit(program.FirstOrDefault()) || program.StartsWith("old-", StringComparison.Ordinal));
            _zone = zone!;
            _xml = OpenXml(path);
        }

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => _details;

        public IEnumerable<SourceRecord> Read() => ReadNetworks().Guarded();

        public void Dispose() => _xml.Dispose();

        /// <summary>These files name a document type.</summary>
        private static XmlCapture OpenXml(string path) => new(SourceFile.Open(path), allowDocumentType: true);

        private IEnumerable<SourceRecord> ReadNetworks() {
            long number = 0;
            while (_xml.Reader.Read()) {
                if (!_xml.IsAt("wireless-network")) {
                    continue;
                }

                XElement network = _xml.Element();
                string address = network.ChildText("BSSID") ?? string.Empty;
                string type = network.Attribute("type")?.Value ?? string.Empty;
                number++;

                // A client that no network answered gets a "network" of its own, with its own address.
                bool isNetwork = type != "probe";
                if (isNetwork) {
                    yield return Describe($"N{number}", network, address, NetworkFields(network, type));
                } else {
                    _notes.Count("probe_networks");
                }

                long client = 0;
                foreach (XElement element in network.Children("wireless-client")) {
                    client++;
                    string clientAddress = element.ChildText("client-mac") ?? string.Empty;
                    if (isNetwork && clientAddress.Equals(address, StringComparison.OrdinalIgnoreCase)) {
                        _notes.Count("access_points_among_clients");
                    } else {
                        yield return Describe($"N{number}C{client}", element, clientAddress, ClientFields(element, isNetwork ? address : null));
                    }
                }
            }

            _notes.Set("unreadable_characters", _xml.Replaced);
        }

        private List<SourceField> NetworkFields(XElement network, string type) {
            List<SourceField> fields = [];
            foreach (XElement ssid in network.Children("SSID")) {
                fields.AddName(ssid.HasElements ? Name(ssid.Child("essid")) : _isFromKismet ? KismetText.OldName(ssid.Value) : ssid.Value, true);
            }

            // Versions before 2009 give the encryption of the network instead of that of each name.
            foreach (XElement encryption in network.Children("SSID").Append(network).SelectMany(e => e.Children("encryption"))) {
                fields.AddText("encryption", encryption.Value.Trim());
            }

            fields.AddText("manuf", network.ChildText("manuf") ?? string.Empty);
            fields.AddText("network_type", type);
            return fields;
        }

        private List<SourceField> ClientFields(XElement client, string? network) {
            List<SourceField> fields = [];
            if (MacAddress.TryParse(network, out MacAddress accessPoint)) {
                fields.Add(new SourceField("associated_bssid", accessPoint.ToString()));
            }

            foreach (XElement ssid in client.Children("SSID")) {
                fields.AddText("probed_ssid", Name(ssid.Child("ssid")));
            }

            fields.AddText("manuf", client.ChildText("client-manuf") ?? string.Empty);
            return fields;
        }

        /// <summary>Without a position, Kismet writes a smallest latitude of 90 and a greatest of -90.</summary>
        private static bool HasArea(XElement? area, string smallest, string greatest) =>
            SourceText.Real(area?.ChildText(smallest)) <= SourceText.Real(area?.ChildText(greatest));

        private string Name(XElement? element) => _isFromKismet ? KismetText.Name(element?.Value ?? string.Empty) : element?.Value ?? string.Empty;

        private SourceRecord Describe(string key, XElement element, string address, List<SourceField> fields) {
            XElement? signal = element.Child("snr-info");
            string? strongest = KismetText.Signal(signal?.ChildText("max_signal_dbm"));
            fields.AddPower(strongest ?? string.Empty);

            // Like "2412 357": a frequency, and how many packets were on it. Kismet lists one line per frequency.
            int? frequency = element.Children("freqmhz").Select(f => f.Value.Trim().Split(' '))
                .MaxBy(f => SourceText.Whole(f.ElementAtOrDefault(1)) ?? 0) is { } best ? SourceText.Whole(best[0]) : null;
            XElement? position = element.Child("gps-info");
            if (position?.Child("avg-lat") is null && HasArea(position, "min-lat", "max-lat")
                || HasArea(element.Child("client-gps-info"), "client-min-lat", "client-max-lat")) {
                _notes.Count("devices_with_area_only");
            }

            return new SourceRecord {
                Key = key,
                RadioType = "WIFI",
                Identifier = address,
                Kind = ObservationKind.SourceSummary,
                WindowEnd = SourceTime.FromCtime(element.Attribute("last-time")?.Value, _zone).At,
                Signal = SourceText.Signal(strongest),
                FrequencyMhz = frequency > 0 ? frequency : null,
                Channel = SourceText.Whole(element.ChildText("channel")) is { } channel and > 0 ? channel : null,
                PacketCount = SourceText.Whole(element.Child("packets")?.ChildText("total")),
                Latitude = SourceText.Real(position?.ChildText("avg-lat")),
                Longitude = SourceText.Real(position?.ChildText("avg-lon")),
                AltitudeMeters = SourceText.Real(position?.ChildText("avg-alt")),
                Fields = fields,
                Problem = MacAddress.TryParse(address, out MacAddress _) ? null : "The entry has no valid device address.",
            }.At(SourceTime.FromCtime(element.Attribute("first-time")?.Value, _zone));
        }
    }
}
