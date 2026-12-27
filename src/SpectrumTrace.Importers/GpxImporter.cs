using System.Globalization;
using System.Xml.Linq;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the track of a GPX file: where the receiver was, and when. Waypoints and planned routes are only counted,
/// because neither says where the receiver was at a moment.
/// </summary>
internal sealed class GpxImporter : ICaptureImporter {
    public string ParserKey => "gpx";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new XmlCapture(SourceFile.Open(path)));

    private sealed class Reader(XmlCapture xml) : ICaptureReader {
        private readonly Dictionary<string, long> _notes = [];
        private readonly Dictionary<string, string> _details = [];

        public IReadOnlyDictionary<string, long> Notes => _notes;

        /// <summary>The program that wrote the file is known once the first record has been read, the number of segments at the end.</summary>
        public IReadOnlyDictionary<string, string> Details => _details;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => _details;

        public IEnumerable<SourceRecord> Read() => ReadPoints().Guarded();

        public void Dispose() => xml.Dispose();

        private IEnumerable<SourceRecord> ReadPoints() {
            long number = 0;
            long segment = 0;
            long previous = long.MinValue;
            while (xml.Reader.Read()) {
                if (xml.IsAt("gpx")) {
                    foreach (string name in new[] { "creator", "version" }) {
                        if (xml.Reader.GetAttribute(name) is { } value) {
                            _details[name] = value;
                        }
                    }
                } else if (xml.IsAt("wpt")) {
                    _notes.Count("waypoints");
                } else if (xml.IsAt("rtept")) {
                    _notes.Count("route_points");
                } else if (xml.IsAt("trkseg")) {
                    segment++;
                } else if (xml.IsAt("trkpt")) {
                    XElement point = xml.Element();

                    // The format defines its times as UTC. Some programs leave out the letter that says so.
                    SourceTime time = SourceTime.FromIso(point.ChildText("time"), TimeZoneInfo.Utc);
                    if (time.Wall is not null) {
                        _notes.Count("times_without_offset");
                    }

                    if (time.At is { } at) {
                        if (at.UnixMilliseconds < previous) {
                            _notes.Count("points_out_of_order");
                        }

                        previous = at.UnixMilliseconds;
                    }

                    yield return new SourceRecord {
                        Key = $"T{++number}",
                        Kind = ObservationKind.TrackPoint,
                        Session = $"segment {segment}",
                        Latitude = SourceText.Real(point.Attribute("lat")?.Value),
                        Longitude = SourceText.Real(point.Attribute("lon")?.Value),
                        AltitudeMeters = SourceText.Real(point.ChildText("ele")),
                    }.At(time);
                }
            }

            _details["segments"] = segment.ToString(CultureInfo.InvariantCulture);
            _notes.Set("unreadable_characters", xml.Replaced);
        }
    }
}

internal static class NoteExtensions {
    public static void Count(this Dictionary<string, long> notes, string name) => notes[name] = notes.GetValueOrDefault(name) + 1;

    /// <summary>Notes only what there is something to say about.</summary>
    public static void Set(this Dictionary<string, long> notes, string name, long value) {
        if (value != 0) {
            notes[name] = value;
        }
    }
}
