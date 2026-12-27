using System.IO.Compression;
using System.Xml.Linq;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>Reads the wireless devices among the placemarks of a KML file, or of the KML file in a KMZ archive.</summary>
internal sealed class KmlImporter : ICaptureImporter {
    public string ParserKey => "kml";

    /// <summary>The main file of a KMZ archive: the first one whose name ends in .kml. Google Earth ignores any others.</summary>
    public static ZipArchiveEntry? MainFile(ZipArchive archive) =>
        archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".kml", StringComparison.OrdinalIgnoreCase)
            && !e.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal));

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(() => OpenContent(path), options.TimeZone);

    private static Stream OpenContent(string path) {
        FileStream file = File.OpenRead(path);
        try {
            Span<byte> start = stackalloc byte[4];
            file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            file.Position = 0;
            if (!start.SequenceEqual("PK\x03\x04"u8)) {
                return SourceFile.Unpacked(file);
            }

            ZipArchive archive = ReadGuard.Run(() => new ZipArchive(file, ZipArchiveMode.Read));
            ZipArchiveEntry main = MainFile(archive) ?? throw new ImportFormatException("There is no KML file in the archive.");
            return new ArchivedStream(new CheckedStream(main.Open(), main.Length, main.Crc32), archive);
        } catch {
            file.Dispose();
            throw;
        }
    }

    private sealed class Reader : ICaptureReader {
        private readonly Func<Stream> _open;
        private readonly TimeZoneInfo? _zone;
        private readonly LatinFallback _latin = new();
        private readonly XmlCapture _xml;
        private readonly Lazy<Shape> _shape;
        private readonly Dictionary<string, long> _notes = [];

        public Reader(Func<Stream> open, TimeZoneInfo? zone) {
            _open = open;
            _zone = zone;
            _xml = new XmlCapture(open(), fallback: _latin);
            _shape = new Lazy<Shape>(Measure);
        }

        public IReadOnlyDictionary<string, long> Notes => _notes;

        /// <summary>The layout that most placemarks have. Finding out takes a pass over the whole file.</summary>
        public IReadOnlyDictionary<string, string> DescribeSession(string session) => ReadGuard.Run(() => _shape.Value).Layout is { } layout
            ? new Dictionary<string, string> { ["layout"] = layout.Name }
            : [];

        public IEnumerable<SourceRecord> Read() => ReadPlacemarks().Guarded();

        public void Dispose() => _xml.Dispose();

        private static IEnumerable<KmlPlacemark> Placemarks(XmlCapture xml) {
            Stack<(int Depth, string Name)> folders = [];
            long number = 0;
            while (xml.Reader.Read()) {
                if (xml.Reader.NodeType == System.Xml.XmlNodeType.EndElement && xml.Reader.LocalName == "Folder") {
                    folders.Pop();
                } else if (xml.IsAt("Folder") && !xml.Reader.IsEmptyElement) {
                    folders.Push((xml.Reader.Depth, string.Empty));
                } else if (xml.IsAt("name") && folders.TryPeek(out (int Depth, string Name) folder) && xml.Reader.Depth == folder.Depth + 1) {
                    XElement name = xml.Element();
                    folders.Pop();
                    folders.Push((folder.Depth, name.Value.Trim()));
                } else if (xml.IsAt("Placemark")) {
                    yield return new KmlPlacemark(++number, folders.TryPeek(out folder) ? folder.Name : string.Empty, xml.Element());
                }
            }
        }

        private static string DeviceKey(SourceRecord record) => MacAddress.TryParse(record.Identifier, out MacAddress address)
            ? address.ToString()
            : (record.Identifier ?? string.Empty).ToUpperInvariant();

        private IEnumerable<SourceRecord> ReadPlacemarks() {
            foreach (KmlPlacemark placemark in Placemarks(_xml)) {
                string key = $"P{placemark.Number}";
                if (KmlLayout.Read(placemark, _zone) is not var (layout, record)) {
                    _notes.Count("placemarks_without_device");
                    yield return new SourceRecord { Key = key, Problem = "The placemark names no wireless device.", Raw = placemark.Raw(), Session = placemark.Folder };
                    continue;
                }

                _notes.Count($"placemarks_{layout.Name}");
                yield return record with { Key = key, Kind = layout.Kind ?? _shape.Value.Kind, Session = placemark.Folder, Layout = layout.Name };
            }

            _notes.Set("latin_characters", _latin.Count);
            _notes.Set("unreadable_characters", _xml.Replaced);
        }

        private Shape Measure() {
            using XmlCapture xml = new(_open());
            Dictionary<KmlLayout, long> counts = [];
            HashSet<(KmlLayout, string, string)> devices = [];
            foreach (KmlPlacemark placemark in Placemarks(xml)) {
                if (KmlLayout.Read(placemark, _zone) is var (layout, record)) {
                    counts[layout] = counts.GetValueOrDefault(layout) + 1;
                    devices.Add((layout, record.RadioType, DeviceKey(record)));
                }
            }

            if (counts.Count == 0) {
                return new Shape(null, ObservationKind.SourceSummary);
            }

            // A file that lists every device once is a summary, unless its layout says otherwise.
            KmlLayout commonest = counts.MaxBy(c => c.Value).Key;
            return new Shape(commonest, commonest.Kind
                ?? (devices.Count(d => d.Item1 == commonest) == counts[commonest] ? ObservationKind.SourceSummary : ObservationKind.RawEncounter));
        }

        private sealed record Shape(KmlLayout? Layout, ObservationKind Kind);
    }

    /// <summary>Closes the archive together with the file inside it.</summary>
    private sealed class ArchivedStream(Stream content, ZipArchive archive) : JoinedStream(default, content) {
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) {
                archive.Dispose();
            }
        }
    }
}
