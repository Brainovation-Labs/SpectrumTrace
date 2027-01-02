using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>A row of the devices, with its numbers and texts as the file has them.</summary>
internal readonly record struct KismetDeviceRow(
    long RowId, long? FirstSeconds, long? LastSeconds, string Phy, string Address, string Type, double? StrongestSignal, long? DataBytes,
    KismetRowArea Heard, KismetRowArea Reported);

internal readonly record struct KismetRowArea(KismetRowPosition Low, KismetRowPosition High, KismetRowPosition Average);

/// <summary>A row of the packets, with its numbers as the file has them.</summary>
/// <param name="Sender">For Wi-Fi, what the frame says about its sender.</param>
/// <param name="AccessPoint">For Wi-Fi, the access point that a client sent the frame to, if it did.</param>
internal readonly record struct KismetPacketRow(
    long RowId, long? Seconds, long? Microseconds, string Phy, string Source, string Destination, string DataSource,
    KismetRowPosition Receiver, KismetRowPosition Reported, double? Signal, double? Kilohertz, bool IsDamaged, int? LinkType,
    int? Length, long? PacketId, string Tags, KismetDeviceId? Device, FrameSender Sender, KismetAddress? AccessPoint);

/// <summary>A row of the data records, with its numbers as the file has them.</summary>
internal readonly record struct KismetDataRow(
    long RowId, long? Seconds, long? Microseconds, string Phy, string DataSource, KismetRowPosition Receiver,
    KismetRowPosition Reported, double? Signal, string Type, KismetDeviceId? Device);

internal readonly record struct KismetRowPosition(double? Latitude, double? Longitude, double? Altitude) {
    public KismetPosition? Typed => Latitude is { } latitude && Longitude is { } longitude && GeoPoint.TryCreate(latitude, longitude) is { } point
        ? new KismetPosition(point, Altitude)
        : null;
}

/// <summary>
/// Reads the devices and what Kismet heard, and finds out which device that was. Kismet's own column for the device is the same in every
/// row, so the addresses have to do.
/// </summary>
internal sealed class KismetRows {
    public const string Wifi = "IEEE802.11";
    private const string Cellular = "Cellular";

    /// <summary>Only the beginning of a packet is read: the header of the receiver and that of the frame. Not what people sent.</summary>
    private const int HeaderBytes = 512;

    private const int RowsAtOnce = 256;

    private readonly CaptureDatabase _database;
    private readonly string _devices;
    private readonly string? _packets;
    private readonly string? _data;
    private readonly string? _packetLinks;
    private readonly string? _dataLinks;
    private readonly Dictionary<MacAddress, KismetAddress> _addresses = [];

    // Few different ones occur, and every row has them.
    private readonly Dictionary<string, string> _words = [];

    public KismetRows(CaptureDatabase database) {
        _database = database;
        _devices = Select("devices", "d",
            "first_time", "last_time", "phyname", "devmac", "type", "strongest_signal", "bytes_data",
            "min_lat", "min_lon", "max_lat", "max_lon", "avg_lat", "avg_lon",
            "reported_min_lat", "reported_min_lon", "reported_max_lat", "reported_max_lon", "reported_avg_lat", "reported_avg_lon");
        if (database.HasTables("packets")) {
            _packets = Select("packets", "p",
                "ts_sec", "ts_usec", "phyname", "sourcemac", "destmac", "datasource", "lat", "lon", "alt", "reported_lat", "reported_lon",
                "reported_alt", "signal", "frequency", "error", "dlt", "packet_len", "packetid", "tags");
            _packetLinks = Select("packets", "p", "phyname", "sourcemac", "destmac", "error", "dlt");
        }

        if (database.HasTables("data")) {
            _data = Select("data", "d",
                "ts_sec", "ts_usec", "phyname", "devmac", "datasource", "lat", "lon", "alt", "reported_lat", "reported_lon", "reported_alt",
                "signal", "type");
            _dataLinks = Select("data", "d", "phyname", "devmac");
        }

        string Select(string table, string alias, params string[] columns) =>
            $"SELECT {alias}.rowid, {string.Join(", ", columns.Select(c => database.ColumnOrNull(table, alias, c)))}"
            + (table == "packets" ? $", CASE p.phyname WHEN '{Wifi}' THEN substr({database.ColumnOrNull(table, alias, "packet")}, 1, {HeaderBytes}) END" : string.Empty)
            + $" FROM {table} {alias}";
    }

    public IEnumerable<KismetDeviceRow> Devices => _database.Query($"{_devices} ORDER BY d.rowid").Select(ToDevice);

    public IEnumerable<KismetPacketRow> Packets => _packets is null ? [] : _database.Query($"{_packets} ORDER BY p.rowid").Select(ToPacket);

    /// <summary>
    /// Sorts only the numbers of the rows, and not the rows, which SQLite would copy to temporary files for that. Several
    /// receivers write at once, so the rows are nearly in order, and those that follow each other lie close together.
    /// </summary>
    public IEnumerable<KismetPacketRow> PacketsInTimeOrder {
        get {
            if (_packets is null) {
                yield break;
            }

            KismetPacketRow[] near = new KismetPacketRow[2 * RowsAtOnce];
            IEnumerable<long> sorted = _database.Query("SELECT rowid FROM packets ORDER BY ts_sec, rowid").Select(row => row.GetInt64(0));
            foreach (long[] numbers in sorted.Chunk(RowsAtOnce)) {
                long first = numbers.Min();
                long last = numbers.Max();
                if (last - first >= near.Length) {
                    foreach (KismetPacketRow row in PacketsAt(numbers)) {
                        yield return row;
                    }

                    continue;
                }

                // One pass over this part of the file is faster than fetching its rows one by one.
                foreach (SqliteDataReader row in _database.Query($"{_packets} WHERE p.rowid BETWEEN $first AND $last", ("$first", first), ("$last", last))) {
                    near[row.GetInt64(0) - first] = ToPacket(row);
                }

                foreach (long number in numbers) {
                    yield return near[number - first];
                }
            }
        }
    }

    public IEnumerable<KismetDataRow> Data => _data is null ? [] : _database.Query($"{_data} ORDER BY d.rowid").Select(ToData);

    /// <summary>An upper limit for how many packets and data records there are, found without counting them.</summary>
    public (long Packets, long Data) Highest => (
        _packets is null ? 0 : _database.Scalar("SELECT max(rowid) FROM packets"),
        _data is null ? 0 : _database.Scalar("SELECT max(rowid) FROM data"));

    /// <summary>Which device each packet belongs to, without reading more of it than that takes.</summary>
    public IEnumerable<(long Row, KismetDeviceId? Device)> PacketLinks => _packetLinks is null ? [] : _database
        .Query($"{_packetLinks} ORDER BY p.rowid")
        .Select(row => (row.GetInt64(0), FindDevice(Word(row.Text(1)), row.Text(2), row.Text(3), IsSet(row.Integer(4)), row.Whole(5), row, 6).Device));

    public IEnumerable<(long Row, KismetDeviceId? Device)> DataLinks => _dataLinks is null ? [] : _database
        .Query($"{_dataLinks} ORDER BY d.rowid")
        .Select(row => (row.GetInt64(0), FindDevice(Word(row.Text(1)), row.Text(2))));

    public IEnumerable<KismetPacketRow> PacketsAt(IEnumerable<long> rows) =>
        _packets is null ? [] : _database.Lookup($"{_packets} WHERE p.rowid = $row", rows).Select(ToPacket);

    public IEnumerable<KismetDataRow> DataAt(IEnumerable<long> rows) =>
        _data is null ? [] : _database.Lookup($"{_data} WHERE d.rowid = $row", rows).Select(ToData);

    public IEnumerable<KismetDeviceRow> FindDevices(string phy, KismetAddress address) {
        // Kismet writes addresses in capitals. Asking for both forms still uses the table's index, which ignoring case wouldn't.
        string text = address.ToString();
        return _database.Query(
            $"{_devices} WHERE d.phyname = $phy AND d.devmac IN ($address, $capitals)",
            ("$phy", phy), ("$address", text), ("$capitals", text.ToUpperInvariant())).Select(ToDevice);
    }

    /// <summary>Kismet's description of a device, which can be much larger than the rest of its row.</summary>
    public object DeviceJson(long row) => Value("SELECT device FROM devices WHERE rowid = $row", row);

    /// <returns>An empty text if there is no such row.</returns>
    public object Value(string sql, long row) => _database.Lookup(sql, [row]).Select(r => r.GetValue(0)).FirstOrDefault() ?? string.Empty;

    /// <returns>An equal text that other rows use, too.</returns>
    public string Word(string text) {
        if (!_words.TryGetValue(text, out string? word)) {
            _words[text] = word = text;
        }

        return word;
    }

    private static bool IsSet(long? flag) => flag is not (null or 0);

    private KismetDeviceRow ToDevice(SqliteDataReader row) => new(
        row.GetInt64(0), row.Integer(1), row.Integer(2), Word(row.Text(3)), row.Text(4), Word(row.Text(5)), row.Real(6), row.Integer(7),
        Area(row, 8), Area(row, 14));

    private static KismetRowArea Area(SqliteDataReader row, int first) => new(Corner(row, first), Corner(row, first + 2), Corner(row, first + 4));

    private static KismetRowPosition Corner(SqliteDataReader row, int first) => new(row.Real(first), row.Real(first + 1), null);

    private KismetPacketRow ToPacket(SqliteDataReader row) {
        string phy = Word(row.Text(3));
        string source = row.Text(4);
        string destination = row.Text(5);
        bool isDamaged = IsSet(row.Integer(15));
        int? linkType = row.Whole(16);
        (KismetDeviceId? device, FrameSender sender, KismetAddress? accessPoint) = FindDevice(phy, source, destination, isDamaged, linkType, row, 20);
        return new KismetPacketRow(
            row.GetInt64(0), row.Integer(1), row.Integer(2), phy, source, destination, Word(row.Text(6)), Position(row, 7), Position(row, 10),
            row.Real(13), row.Real(14), isDamaged, linkType, row.Whole(17), row.Integer(18), Word(row.Text(19)), device, sender, accessPoint);
    }

    private KismetDataRow ToData(SqliteDataReader row) {
        string phy = Word(row.Text(3));
        return new KismetDataRow(
            row.GetInt64(0), row.Integer(1), row.Integer(2), phy, Word(row.Text(5)), Position(row, 6), Position(row, 9), row.Real(12),
            Word(row.Text(13)), FindDevice(phy, row.Text(4)));
    }

    private static KismetRowPosition Position(SqliteDataReader row, int first) => new(row.Real(first), row.Real(first + 1), row.Real(first + 2));

    /// <param name="header">The column with the beginning of the packet.</param>
    private (KismetDeviceId? Device, FrameSender Sender, KismetAddress? AccessPoint) FindDevice(
        string phy, string source, string destination, bool isDamaged, int? linkType, SqliteDataReader row, int header) {
        if (isDamaged) {
            return (null, FrameSender.Damaged, null);
        }

        // Kismet's source is wrong for a frame that an access point passes on, so for Wi-Fi the frame itself is asked.
        if (phy == Wifi) {
            FrameSender sender = ReadSender(linkType ?? 0, row.GetValue(header) as byte[] ?? [], out WifiHeader frame);
            return sender == FrameSender.Known
                ? (new KismetDeviceId(phy, AddressOf(frame.Sender)), sender, frame.AccessPoint is { } accessPoint ? AddressOf(accessPoint) : null)
                : (null, sender, null);
        }

        // The modem that reports a cell tower is the source, under an address that Kismet makes up.
        return (Identify(phy, phy == Cellular ? destination : source), FrameSender.Unsupported, null);
    }

    /// <summary>For a data record. Those about cell towers name only the modem.</summary>
    private static KismetDeviceId? FindDevice(string phy, string address) => phy == Cellular ? null : Identify(phy, address);

    private static KismetDeviceId? Identify(string phy, string text) =>
        phy.Length > 0 && KismetJson.Address(text) is { } address ? new KismetDeviceId(phy, address) : null;

    private static FrameSender ReadSender(int linkType, ReadOnlySpan<byte> packet, out WifiHeader header) {
        header = default;
        return LinkLayer.Find(linkType) is not { } layer ? FrameSender.Unsupported
            : layer.Read(packet, out _) is not { } start ? FrameSender.Damaged
            : WifiHeader.Read(packet[start..], out header);
    }

    /// <summary>A capture has millions of packets, but few devices.</summary>
    private KismetAddress AddressOf(MacAddress mac) {
        if (!_addresses.TryGetValue(mac, out KismetAddress address)) {
            _addresses[mac] = address = KismetAddress.From(mac);
        }

        return address;
    }
}
