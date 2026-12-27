using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

public sealed class TrackTests : IDisposable {
    private readonly TestFolder _folder = new();

    [Fact]
    public void A_gpx_track_gives_points_and_counts_the_rest() {
        string file = _folder.Text("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!-- <kml> -->
            <gpx version="1.1" creator="Made up" xmlns="http://www.topografix.com/GPX/1/1">
              <wpt lat="1" lon="2"/>
              <rte><rtept lat="1" lon="2"/></rte>
              <trk><trkseg>
                <trkpt lat="12.5" lon="-45.25"><ele>1600.5</ele><time>2026-02-02T02:40:00Z</time></trkpt>
                <trkpt lat="12.6" lon="-45.25"><time>2026-02-02T02:40:01</time></trkpt>
              </trkseg><trkseg>
                <trkpt lat="north" lon="-45.25"><time>2026-02-02T02:39:00Z</time></trkpt>
                <trkpt lat="12.7" lon="-45.25"/>
              </trkseg></trk>
            </gpx>
            """);

        (string format, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(file);

        Assert.Equal("gpx", format);
        using (ICaptureReader reader = CaptureFormats.Find("gpx")!.Importer.Open(file, new ImportOptions())) {
            Assert.All(reader.Read(), Assert.NotNull);
            Assert.Equal(("Made up", "1.1", "2"), (reader.Details["creator"], reader.Details["version"], reader.Details["segments"]));
        }

        Assert.Equal(["T1", "T2", "T3", "T4"], records.Select(r => r.Key));
        Assert.Equal(["segment 1", "segment 1", "segment 2", "segment 2"], records.Select(r => r.Session));
        Assert.All(records, r => Assert.Equal(ObservationKind.TrackPoint, r.Kind));
        Assert.Equal((12.5, -45.25, 1600.5), (records[0].Latitude, records[0].Longitude, records[0].AltitudeMeters));
        Assert.Equal(new Instant(1_770_000_000_000), records[0].ObservedAt);
        Assert.Equal(new Instant(1_770_000_001_000), records[1].ObservedAt);
        Assert.Null(records[2].Latitude);
        Assert.Equal(TimeIssue.Missing, records[3].TimeIssue);
        Assert.Equal(
            new Dictionary<string, long> { ["waypoints"] = 1, ["route_points"] = 1, ["times_without_offset"] = 1, ["points_out_of_order"] = 1 }, notes);
    }

    [Fact]
    public void A_damaged_or_dangerous_xml_file_is_refused() {
        string cutOff = _folder.Text("<gpx><trk><trkseg><trkpt lat=\"1\" lon=\"2\"/>");
        string withEntities = _folder.Text("<!DOCTYPE gpx [<!ENTITY a \"b\">]><gpx><trk><name>&a;</name></trk></gpx>");

        Assert.Throws<ImportFormatException>(() => TestFolder.Read(cutOff));
        Assert.Throws<ImportFormatException>(() => TestFolder.Read(withEntities));
    }

    [Fact]
    public void Sentences_with_the_same_time_become_one_point() {
        string file = _folder.Text(
            "$GPGGA,235959.500,4807.038,N,01131.000,W,1,08,0.9,545.4,M,46.9,M,,*42\r\n"
            + "$GNRMC,235959.500,A,4807.038,N,01131.000,W,022.4,084.4,310126,003.1,W*79\r\n"
            + "$GPGSV,3,1,11,03,03,111,00,04,15,270,00,06,01,010,00,13,06,292,00*74\r\n"
            + "$GPGGA,000000.500,4807.040,S,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*43\r\n"
            + "$GPGGA,000001.500,,,,,0,00,,,M,,M,,*7C\r\n"
            + "$GPRMC,000002,A,1,N,1,E,,,010226,,*00\r\n"
            + "something else\r\n");

        (string format, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(file);

        Assert.Equal("nmea", format);
        Assert.Equal(["L1", "L4"], records.Select(r => r.Key));
        Assert.Equal(48.1173, records[0].Latitude!.Value, 9);
        Assert.Equal(-11.516666667, records[0].Longitude!.Value, 9);
        Assert.Equal(545.4, records[0].AltitudeMeters);
        Assert.Contains(new SourceField("satellites", "08"), records[0].Fields);
        Assert.Equal(new Instant(1_769_903_999_500), records[0].ObservedAt);

        // This sentence has only a time, and it is after midnight.
        Assert.Equal(new Instant(1_769_904_000_500), records[1].ObservedAt);
        Assert.Equal(-48.117333333, records[1].Latitude!.Value, 9);
        Assert.Equal(new Dictionary<string, long> { ["points_without_fix"] = 1, ["damaged_sentences"] = 1, ["other_lines"] = 1 }, notes);
    }

    [Fact]
    public void A_point_has_no_time_until_the_day_is_known() {
        List<SourceRecord> records = TestFolder.Read(_folder.Text("$GPGGA,000000.500,4807.040,S,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*43\n")).Records;

        Assert.Equal(TimeIssue.Missing, Assert.Single(records).TimeIssue);
    }

    public void Dispose() => _folder.Dispose();
}
