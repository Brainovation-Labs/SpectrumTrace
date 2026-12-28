using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

public sealed class OtherFormatTests : IDisposable {
    private const string VistumblerLine =
        "\"Home, sweet\",02:00:00:00:00:0A,\"Made up\",57,WPA2-Personal,CCMP,802.11n,6,1 2 5.5 11,6 9 12,Infrastructure,\"Unknown\",12.5,-45.25,8,1.1,1600.5,-20.1,40.2,25.0,180.5,2026-02-02,02:40:00.123\r\n";

    private readonly TestFolder _folder = new();

    [Fact]
    public void Aircraft_say_where_they_are_themselves() {
        string file = _folder.Compressed("""
            {"now":1770000010.5,"aircraft":[{"hex":"abc123","lat":12.5,"lon":-45.25,"alt_baro":10000,"seen":10,"flight":"TEST1  "},
            {"hex":"abc124","alt_baro":"ground"},{"flight":"nobody"},{"hex":"\ud800"}]}
            """);

        (string format, List<SourceRecord> records, _) = TestFolder.Read(file);

        Assert.Equal("wardrive_go_aircraft", format);
        Assert.Equal(("AIRCRAFT", "abc123", PositionSubject.Transmitter, ObservationKind.SourceSummary),
            (records[0].RadioType, records[0].Identifier, records[0].PositionOf, records[0].Kind));
        Assert.Equal((null, TimeIssue.Relative, "10"), (records[0].ObservedAt, records[0].TimeIssue, records[0].WrittenTime));
        Assert.Contains(new SourceField("seen", "10"), records[0].Fields);
        Assert.Equal(3048, records[0].AltitudeMeters!.Value, 6);
        Assert.Contains(new SourceField("flight", "TEST1"), records[0].Fields);
        Assert.Contains(new SourceField("alt_baro", "10000"), records[0].Fields);
        Assert.Equal((null, TimeIssue.Missing), (records[1].AltitudeMeters, records[1].TimeIssue));
        Assert.NotNull(records[2].Problem);
        Assert.NotNull(records[3].Problem);
    }

    [Fact]
    public void A_list_of_aircraft_that_breaks_off_is_refused() {
        string file = _folder.Text("{\"now\":1770000010,\"aircraft\":[{\"hex\":\"abc123\"");

        Assert.Throws<ImportFormatException>(() => TestFolder.Read(file));
        Assert.Null(CaptureFormats.Detector.Detect(_folder.Text("{\"aircraft\":[]}")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("SSID,BSSID,MANUFACTURER,SIGNAL,AUTHENTICATION,ENCRYPTION,RADIO TYPE,CHANNEL,BTX,OTX,NETWORK TYPE,LABEL,LATITUDE,LONGITUDE,SATELLITES,HDOP,ALTITUDE,HEIGHT OF GEOID,SPEED(km/h),SPEED(MPH),TRACK ANGLE,DATE(UTC),TIME(UTC)\r\n")]
    public void A_vistumbler_file_is_read_with_and_without_column_names(string header) {
        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Text(header + VistumblerLine + "\"broken\r\n"));

        Assert.Equal("vistumbler_csv", format);
        Assert.Equal(2, records.Count);
        SourceRecord record = records[0];
        Assert.Equal(("02:00:00:00:00:0A", 6, 12.5, -45.25, 1600.5),
            (record.Identifier, record.Channel, record.Latitude, record.Longitude, record.AltitudeMeters));
        Assert.Equal(new Instant(1_770_000_000_123), record.ObservedAt);

        // The signal is a percentage, so it must not pass for dBm.
        Assert.Null(record.Signal);
        Assert.Contains(new SourceField("signal_percent", "57"), record.Fields);
        Assert.Contains(new SourceField("name", "Home, sweet"), record.Fields);
        Assert.NotNull(records[1].Problem);
    }

    [Fact]
    public void Every_format_is_listed_once_and_says_what_is_untested() {
        Assert.Equal(CaptureFormats.All.Count, CaptureFormats.All.Select(f => f.Code).Distinct().Count());
        Assert.All(CaptureFormats.All.Where(f => f.Support == FormatSupport.Experimental), f => Assert.NotNull(f.Untested));
        Assert.Null(CaptureFormats.Find("something else"));
        Assert.Null(CaptureFormats.Find(null));
    }

    public void Dispose() => _folder.Dispose();
}
