using System.Buffers.Binary;
using System.Text;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

/// <summary>The files that airodump-ng and older versions of Kismet write. Their times are local.</summary>
public sealed class MonitorTests : IDisposable {
    private const string Denver = "America/Denver";

    private const string Log =
        "LocalTime, GPSTime, ESSID, BSSID, Power, Security, Latitude, Longitude, Latitude Error, Longitude Error, Type\r\n"
        + "2026-02-01 19:40:00,1900-01-00 00:00:00,Smith, Jones,02:00:00:00:00:0A,-61, WPA2,12.500000,-45.250000,0.000,0.000,AP\r\n"
        + "2026-02-01 19:40:00,1900-01-00 00:00:00,,02:00:00:00:00:0B,-1, ,0.000000,0.000000,0.000,0.000,Client\r\n"
        + "cut off\r\n";

    private const string Summary =
        "\r\nBSSID, First time seen, Last time seen, channel, Speed, Privacy, Cipher, Authentication, Power, # beacons, # IV, LAN IP, ID-length, ESSID, Key\r\n"
        + "02:00:00:00:00:0A, 2026-02-01 19:40:00, 2026-02-01 19:41:00,  6, 130, WPA2, CCMP, PSK, -61,       12,        3,   0.  0.  0.  0,  12, Smith, Jones, hunter2\r\n"
        + "02:00:00:00:00:0C, 2026-02-01 19:40:00, 2026-02-01 19:41:00, -1, -1, , , ,  -1,        0,        0,   0.  0.  0.  0,   0, , \r\n"
        + "\r\nStation MAC, First time seen, Last time seen, Power, # packets, BSSID, Probed ESSIDs\r\n"
        + "02:00:00:00:00:0B, 2026-02-01 19:40:30, 2026-02-01 19:41:00, -70,        9, 02:00:00:00:00:0A,Home,Work\r\n"
        + "02:00:00:00:00:0D, 2026-02-01 19:40:30, 2026-02-01 19:41:00, -70,        9, (not associated) ,\r\n";

    private const string KismetCsv =
        "Network;NetType;ESSID;BSSID;Info;Channel;Cloaked;Encryption;Decrypted;MaxRate;MaxSeenRate;Beacon;LLC;Data;Crypt;Weak;Total;Carrier;Encoding;FirstTime;LastTime;BestQuality;BestSignal;BestNoise;GPSMinLat;GPSMinLon;GPSMinAlt;GPSMinSpd;GPSMaxLat;GPSMaxLon;GPSMaxAlt;GPSMaxSpd;GPSBestLat;GPSBestLon;GPSBestAlt;DataSize;IPType;IP;\r\n"
        + "1;infrastructure;Smith; Jones;02:00:00:00:00:0A;;6;No;WPA2,AES-CCM;No;260.0;0;78;0;0;0;0;5;;;Sun Feb  1 19:40:00 2026;Sun Feb  1 19:41:00 2026;-61;0;0;1;1;1;1;1;1;1;1;12.5;-45.25;1600.5;0;0;0.0.0.0;\r\n";

    private const string KismetXml = """
        <?xml version="1.0" encoding="ISO-8859-1"?>
        <!DOCTYPE detection-run SYSTEM "http://example.invalid/kismet.dtd">
        <detection-run kismet-version="made-up-1.0" start-time="Sun Feb  1 19:40:00 2026">
          <wireless-network number="1" type="infrastructure" first-time="Sun Feb  1 19:40:00 2026" last-time="Sun Feb  1 19:41:00 2026">
            <SSID><encryption>WPA+PSK</encryption><encryption>WPA+AES-CCM</encryption><essid cloaked="false">Café</essid></SSID>
            <BSSID>02:00:00:00:00:0A</BSSID><channel>6</channel><freqmhz>2412 3</freqmhz><freqmhz>2437 357</freqmhz>
            <packets><total>360</total></packets><snr-info><max_signal_dbm>-61</max_signal_dbm></snr-info>
            <gps-info><avg-lat>12.5</avg-lat><avg-lon>-45.25</avg-lon><avg-alt>1600.5</avg-alt></gps-info>
            <wireless-client><client-mac>02:00:00:00:00:0A</client-mac></wireless-client>
            <wireless-client first-time="Sun Feb  1 19:40:00 2026"><client-mac>02:00:00:00:00:0B</client-mac><snr-info><max_signal_dbm>0</max_signal_dbm></snr-info></wireless-client>
          </wireless-network>
          <wireless-network number="2" type="probe"><BSSID>02:00:00:00:00:0D</BSSID>
            <wireless-client><client-mac>02:00:00:00:00:0D</client-mac><SSID><ssid>Home</ssid></SSID></wireless-client>
          </wireless-network>
        </detection-run>
        """;

    private static readonly Instant Start = new(1_770_000_000_000);

    private readonly TestFolder _folder = new();

    [Fact]
    public void The_log_gives_every_reading() {
        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Text(Log), Denver);

        Assert.Equal("airodump_log", format);
        Assert.Equal(["L2", "L3", "L4"], records.Select(r => r.Key));
        Assert.Equal((Start, "02:00:00:00:00:0A", -61, 12.5, -45.25),
            (records[0].ObservedAt, records[0].Identifier, records[0].Signal, records[0].Latitude, records[0].Longitude));
        Assert.Contains(new SourceField("name", "Smith, Jones"), records[0].Fields);
        Assert.Contains(new SourceField("security", "WPA2"), records[0].Fields);

        // -1 means that the adapter doesn't measure signals.
        Assert.Null(records[1].Signal);
        Assert.Contains(new SourceField("power", "-1"), records[1].Fields);
        Assert.DoesNotContain(records[1].Fields, f => f.Name == "name");
        Assert.Equal(("cut off", true), (records[2].Raw, records[2].Problem is not null));
    }

    [Fact]
    public void The_summary_gives_access_points_and_clients_but_never_a_password() {
        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Text(Summary), Denver);

        Assert.Equal("airodump_summary", format);
        Assert.Equal(4, records.Count);
        Assert.All(records, r => Assert.Equal((ObservationKind.SourceSummary, null), (r.Kind, r.Problem)));
        Assert.Equal((Start, new Instant(1_770_000_060_000), 6, 15), (records[0].ObservedAt, records[0].WindowEnd, records[0].Channel, records[0].PacketCount));
        Assert.Contains(new SourceField("name", "Smith, Jones"), records[0].Fields);
        Assert.DoesNotContain("hunter2", string.Join('|', records[0].Fields.Select(f => f.Value).Append(records[0].Raw)), StringComparison.Ordinal);
        Assert.Contains(new SourceField("name", string.Empty), records[1].Fields);
        Assert.Equal((null, null), (records[1].Signal, records[1].Channel));
        Assert.Contains(new SourceField("associated_bssid", "02:00:00:00:00:0a"), records[2].Fields);
        Assert.Equal(["Home", "Work"], records[2].Fields.Where(f => f.Name == "probed_ssid").Select(f => f.Value));
        Assert.DoesNotContain(records[3].Fields, f => f.Name is "associated_bssid" or "probed_ssid");
    }

    [Fact]
    public void A_short_line_of_the_summary_cannot_leak_a_password_either() {
        string file = _folder.Text(Summary.Replace(" WPA2, CCMP, PSK,", string.Empty, StringComparison.Ordinal).Replace("Smith, Jones", "Smith", StringComparison.Ordinal));

        SourceRecord damaged = TestFolder.Read(file, Denver).Records[0];

        Assert.NotNull(damaged.Problem);
        Assert.DoesNotContain("hunter2", damaged.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void The_kismet_csv_file_is_read() {
        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Text(KismetCsv), Denver);

        SourceRecord record = Assert.Single(records);
        Assert.Equal(("kismet_csv", "02:00:00:00:00:0A", null), (format, record.Identifier, record.Problem));
        Assert.Equal((Start, new Instant(1_770_000_060_000), -61, 6, 5),
            (record.ObservedAt, record.WindowEnd, record.Signal, record.Channel, record.PacketCount));
        Assert.Equal((12.5, -45.25, 1600.5), (record.Latitude, record.Longitude, record.AltitudeMeters));
        Assert.Contains(new SourceField("name", "Smith; Jones"), record.Fields);
        Assert.Contains(new SourceField("security", "WPA2,AES-CCM"), record.Fields);
    }

    [Fact]
    public void The_kismet_xml_file_is_read_in_its_own_encoding() {
        (string format, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) =
            TestFolder.Read(_folder.Bytes(Encoding.Latin1.GetBytes(KismetXml)), Denver);

        Assert.Equal("kismet_netxml", format);
        Assert.Equal(["N1", "N1C2", "N2C1"], records.Select(r => r.Key));
        Assert.Equal((Start, -61, 2437, 6, 360),
            (records[0].ObservedAt, records[0].Signal, records[0].FrequencyMhz, records[0].Channel, records[0].PacketCount));
        Assert.Equal((12.5, -45.25), (records[0].Latitude, records[0].Longitude));
        Assert.Contains(new SourceField("name", "Café"), records[0].Fields);
        Assert.Null(records[1].Signal);
        Assert.Contains(new SourceField("associated_bssid", "02:00:00:00:00:0a"), records[1].Fields);
        Assert.Contains(new SourceField("probed_ssid", "Home"), records[2].Fields);
        Assert.DoesNotContain(records[2].Fields, f => f.Name == "associated_bssid");
        Assert.Equal(new Dictionary<string, long> { ["access_points_among_clients"] = 1, ["probe_networks"] = 1 }, notes);
    }

    [Fact]
    public void What_only_Kismet_itself_writes_into_its_csv_files_is_understood() {
        string line = KismetCsv.Replace("Smith; Jones", @"Caf\303\251\073 \134101", StringComparison.Ordinal);
        string kismet = line.Replace("0;0;0.0.0.0;", "0;None;0.0.0.0;", StringComparison.Ordinal);
        string hidden = kismet.Replace(@"Caf\303\251\073 \134101", "<no ssid>", StringComparison.Ordinal);

        SourceRecord airodump = Assert.Single(TestFolder.Read(_folder.Text(line), Denver).Records);
        SourceRecord record = Assert.Single(TestFolder.Read(_folder.Text(kismet), Denver).Records);

        Assert.Contains(new SourceField("name", @"Caf\303\251\073 \134101"), airodump.Fields);
        Assert.Contains(new SourceField("name", @"Café; \101"), record.Fields);
        Assert.Equal(1600.5, airodump.AltitudeMeters);
        Assert.Equal(485, record.AltitudeMeters!.Value, 9); // Kismet multiplied the meters by 3.3.
        Assert.Contains(new SourceField("name", string.Empty), Assert.Single(TestFolder.Read(_folder.Text(hidden), Denver).Records).Fields);
    }

    [Fact]
    public void What_only_Kismet_itself_writes_into_its_xml_files_is_understood() {
        string file = KismetXml.Replace("made-up-1.0", "2013.03.1", StringComparison.Ordinal)
            .Replace("Café", @"Caf\303\251 \101", StringComparison.Ordinal)
            .Replace("<max_signal_dbm>-61<", "<max_signal_dbm>-256<", StringComparison.Ordinal);

        SourceRecord record = TestFolder.Read(_folder.Text(file), Denver).Records[0];

        Assert.Contains(new SourceField("name", @"Café \101"), record.Fields);
        Assert.Null(record.Signal);
        Assert.Equal((12.5, 1600.5), (record.Latitude, record.AltitudeMeters));
    }

    [Fact]
    public void The_xml_layout_from_before_2009_is_read() {
        const string file = """
            <?xml version="1.0" encoding="ISO-8859-1"?>
            <!DOCTYPE detection-run SYSTEM "http://example.invalid/kismet.dtd">
            <detection-run kismet-version="old-2009.05.R1" start-time="Sun Feb  1 19:40:00 2026" end-time="Sun Feb  1 19:41:00 2026">
              <wireless-network number="1" type="infrastructure" wep="true" cloaked="false" first-time="Sun Feb  1 19:40:00 2026" last-time="Sun Feb  1 19:41:00 2026">
                <SSID>Caf\303\251 \134101</SSID><BSSID>02:00:00:00:00:0A</BSSID><channel>6</channel>
                <encryption>WPA</encryption><encryption>PSK</encryption><packets><total>9</total></packets>
                <gps-info unit="english"><min-lat>12.5</min-lat><max-lat>12.75</max-lat></gps-info>
                <wireless-client number="1" first-time="Sun Feb  1 19:40:00 2026"><client-mac>02:00:00:00:00:0B</client-mac>
                  <client-gps-info unit="english"><client-min-lat>12.5</client-min-lat><client-max-lat>12.5</client-max-lat></client-gps-info></wireless-client>
              </wireless-network>
              <wireless-network number="2" type="infrastructure"><BSSID>02:00:00:00:00:0C</BSSID>
                <gps-info unit="english"><min-lat>90.000000</min-lat><max-lat>-90.000000</max-lat></gps-info>
              </wireless-network>
            </detection-run>
            """;

        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Text(file), Denver);

        Assert.Equal(["N1", "N1C1", "N2"], records.Select(r => r.Key));
        Assert.Equal((Start, 6, 9, null), (records[0].ObservedAt, records[0].Channel, records[0].PacketCount, records[0].Latitude));
        Assert.Contains(new SourceField("name", @"Café \101"), records[0].Fields);
        Assert.Equal(["WPA", "PSK"], records[0].Fields.Where(f => f.Name == "encryption").Select(f => f.Value));
        Assert.Equal(2, notes["devices_with_area_only"]);
    }

    [Theory]
    [InlineData("s-01.log.csv", Log)]
    [InlineData("s-01.csv", Summary)]
    [InlineData("s-01.kismet.csv", KismetCsv)]
    [InlineData("s-01.kismet.netxml", KismetXml)]
    public void The_time_zone_must_be_given_and_agree_with_the_packet_capture(string name, string content) {
        string file = _folder.Named(name, Encoding.Latin1.GetBytes(content));
        Assert.Throws<ImportFormatException>(() => TestFolder.Read(file));

        byte[] capture = new byte[28];
        BinaryPrimitives.WriteUInt32LittleEndian(capture, 0xA1B2C3D4);
        BinaryPrimitives.WriteUInt32LittleEndian(capture.AsSpan(24), 1_770_000_002);
        _folder.Named("s-01.cap", capture);

        Assert.Contains("UTC-07:00", Assert.Throws<ImportFormatException>(() => TestFolder.Read(file)).Message, StringComparison.Ordinal);
        Assert.Contains("UTC-07:00", Assert.Throws<ImportFormatException>(() => TestFolder.Read(file, "Europe/Berlin")).Message, StringComparison.Ordinal);
        Assert.Equal(Start, TestFolder.Read(file, Denver).Records[0].ObservedAt);
    }

    public void Dispose() => _folder.Dispose();
}
