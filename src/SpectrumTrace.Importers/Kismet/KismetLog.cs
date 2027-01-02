using System.Text.Json;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// A Kismet database (<c>.kismet</c>) as typed objects. Experimental: it was written from Kismet's source code and has
/// been tested with made-up files only.
/// </summary>
/// <remarks>
/// Devices and packets are read from the file one at a time, and the log keeps none of them, so a large file needs hardly
/// more memory than a small one unless the program collects what it gets. Only <see cref="KismetDevice.Sightings"/> needs
/// an index, which has a limit. The file is never changed. Use a log from one thread at a time.
/// </remarks>
public sealed class KismetLog : IDisposable {
    /// <summary>What SQLite adds to the name of a database for the file in which it keeps changes that aren't in it yet.</summary>
    private static readonly string[] PendingChanges = ["-journal", "-wal"];

    private readonly CaptureDatabase _database;
    private readonly KismetLogOptions _options;
    private readonly KismetRows _rows;
    private readonly string _selectDevices;
    private readonly bool _separatesPositions;
    private readonly HashSet<long> _unreadableRows = [];
    private readonly HashSet<long> _unreadableDetails = [];
    private readonly HashSet<long> _unreadableAlerts = [];

    // Few different ones occur, and every device has one.
    private readonly Dictionary<(string Phy, string Type), RadioType> _radios = [];
    private Dictionary<KismetDeviceId, int> _indexed = [];
    private KismetSightingIndex? _index;
    private long _packetNumbers;
    private long? _unlinked;
    private bool _isDisposed;

    private KismetLog(CaptureDatabase database, string path, KismetLogOptions options) {
        _database = database;
        _options = options;
        _rows = new KismetRows(database);
        _separatesPositions = SeparatesPositions(database);
        string[] columns =
        [
            "first_time", "last_time", "phyname", "devmac", "type", "strongest_signal", "bytes_data",
            "min_lat", "min_lon", "max_lat", "max_lon", "avg_lat", "avg_lon",
            "reported_min_lat", "reported_min_lon", "reported_max_lat", "reported_max_lon", "reported_avg_lat", "reported_avg_lon",
        ];
        _selectDevices = $"SELECT d.rowid, {string.Join(", ", columns.Select(c => database.ColumnOrNull("devices", "d", c)))} FROM devices d";
        Info = ReadInfo(path);
        DataSources = ReadDataSources();
    }

    /// <summary>What the file says about itself.</summary>
    public KismetLogInfo Info { get; }

    /// <summary>The receivers that Kismet listened with.</summary>
    public IReadOnlyList<KismetDataSource> DataSources { get; }

    /// <summary>
    /// Every device in the file, always in the same order. Each pass reads the file again. A row without a radio or a
    /// usable address is left out, and <see cref="Notes"/> counts it.
    /// </summary>
    public IEnumerable<KismetDevice> Devices => ReadDevices($"{_selectDevices} ORDER BY d.rowid");

    /// <summary>Every packet, in the order in which Kismet wrote them. Several receivers write at once, so that is only roughly the order of time.</summary>
    public IEnumerable<KismetPacket> Packets => WhileOpen(() => _rows.Packets.Select(row => ToPacket(row, null)));

    /// <summary>
    /// Every packet, by the second in which it was heard. This takes longer than <see cref="Packets"/>, and for a log with
    /// many millions of packets SQLite sorts their numbers in a temporary file.
    /// </summary>
    public IEnumerable<KismetPacket> PacketsInTimeOrder => WhileOpen(() => _rows.PacketsInTimeOrder.Select(row => ToPacket(row, null)));

    /// <summary>
    /// What receivers reported instead of packets, in the order in which Kismet wrote it. Some of it also is in
    /// <see cref="Packets"/>; <see cref="KismetDevice.Sightings"/> puts the two together.
    /// </summary>
    public IEnumerable<KismetDataRecord> DataRecords => WhileOpen(() => _rows.Data.Select(ToDataRecord));

    /// <summary>What Kismet warned about, in the order in which it wrote it.</summary>
    public IEnumerable<KismetAlert> Alerts => ReadEvents("alerts",
        ["ts_sec", "ts_usec", "phyname", "devmac", "lat", "lon", "header", "json"], ToAlert);

    /// <summary>Kismet's own log, in the order in which it wrote it.</summary>
    public IEnumerable<KismetMessage> Messages => ReadEvents("messages", ["ts_sec", "msgtype", "message", "lat", "lon"],
        row => new KismetMessage(KismetJson.Time(row.Integer(1)), _rows.Word(row.Text(2)), row.Text(3), PointAt(row, 4)));

    /// <summary>What Kismet wrote down at regular times, in that order. Among it is where the receiver was.</summary>
    public IEnumerable<KismetSnapshot> Snapshots => ReadEvents("snapshots", ["ts_sec", "ts_usec", "snaptype", "lat", "lon"],
        row => new KismetSnapshot(this, row.GetInt64(0)) {
            Time = KismetJson.Time(row.Integer(1), row.Integer(2)),
            Type = _rows.Word(row.Text(3)),
            Position = PointAt(row, 4),
        });

    /// <summary>
    /// What couldn't be read so far: <c>unreadable_devices</c> counts rows, <c>unreadable_device_details</c> devices whose
    /// details have a <see cref="KismetDeviceDetails.Problem"/>, and <c>unreadable_alerts</c> alerts without a text. Reading something twice doesn't count it twice. Once there
    /// is an index, <c>unlinked_sightings</c> counts the packets and data records that belong to no device in the list.
    /// </summary>
    public IReadOnlyDictionary<string, long> Notes {
        get {
            Dictionary<string, long> notes = new() {
                ["unreadable_devices"] = _unreadableRows.Count,
                ["unreadable_device_details"] = _unreadableDetails.Count,
                ["unreadable_alerts"] = _unreadableAlerts.Count,
            };
            if (_unlinked is { } unlinked) {
                notes["unlinked_sightings"] = unlinked;
            }

            return notes;
        }
    }

    /// <param name="path">A full path.</param>
    /// <exception cref="ImportFormatException">The file isn't a Kismet database, or it is damaged.</exception>
    public static KismetLog Open(string path, KismetLogOptions? options = null) {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!Path.IsPathFullyQualified(path)) {
            throw new ArgumentException("The path must be a full path.", nameof(path));
        }

        if (!File.Exists(path)) {
            throw new FileNotFoundException("The capture doesn't exist.", path);
        }

        CaptureDatabase? database = null;
        try {
            database = new CaptureDatabase(path);
            return database.HasTables("devices")
                ? new KismetLog(database, path, options ?? new KismetLogOptions())
                : throw new ImportFormatException("The file is a database, but not one of Kismet's.");
        } catch (SqliteException e) {
            database?.Dispose();
            throw new ImportFormatException("The file isn't a Kismet database, or it is damaged.", e);
        } catch (ImportFormatException) {
            database?.Dispose();
            throw;
        }
    }

    /// <summary>Finds one device without reading the others.</summary>
    /// <returns>Null when the file doesn't have it.</returns>
    public KismetDevice? Find(KismetDeviceId id) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (id.Phy is null || id.Address == default) {
            return null;
        }

        // Kismet writes addresses in capitals. Asking for both forms still uses the table's index, which ignoring case wouldn't.
        string address = id.Address.ToString();
        return ReadDevices(
            $"{_selectDevices} WHERE d.phyname = $phy AND d.devmac IN ($address, $capitals)",
            ("$phy", id.Phy), ("$address", address), ("$capitals", address.ToUpperInvariant())).FirstOrDefault();
    }

    /// <summary>
    /// Finds out which packets and data records belong to which device. <see cref="KismetDevice.Sightings"/> does this by
    /// itself when it is first used, but reading the whole file can take a while, so a program may want to choose the moment.
    /// </summary>
    /// <param name="progress">Receives how much is done, from 0 to 1.</param>
    /// <exception cref="OperationCanceledException">It was canceled. It can be started again.</exception>
    public void BuildSightingIndex(IProgress<double>? progress = null, CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_index is not null) {
            progress?.Report(1);
            return;
        }

        Dictionary<KismetDeviceId, int> numbers = [];
        foreach (KismetDevice device in Devices) {
            cancellationToken.ThrowIfCancellationRequested();
            numbers.TryAdd(device.Id, numbers.Count);
        }

        (long packets, long data) = _rows.Highest;
        long total = packets + data;
        long done = 0;
        long unlinked = 0;
        KismetSightingIndex index = KismetSightingIndex.Create(numbers.Count, total, _options.SightingIndexMemory);
        try {
            foreach ((long row, KismetDeviceId? device) in _rows.PacketLinks.Concat(_rows.DataLinks.Select(link => (packets + link.Row, link.Device)))) {
                if (device is { } id && numbers.TryGetValue(id, out int number)) {
                    index.Add(number, row);
                } else {
                    unlinked++;
                }

                if (++done % 65_536 == 0) {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(Math.Min((double)done / total, 1));
                }
            }

            index.Complete();
        } catch {
            index.Dispose();
            throw;
        }

        (_index, _indexed, _packetNumbers, _unlinked) = (index, numbers, packets, unlinked);
        progress?.Report(1);
    }

    public void Dispose() {
        _isDisposed = true;
        _index?.Dispose();
        _database.Dispose();
    }

    /// <summary>Later versions have columns of their own for the position that a device reports.</summary>
    internal static bool SeparatesPositions(CaptureDatabase database) => database.HasColumn("devices", "reported_avg_lat");

    /// <summary>
    /// Versions from 2022 to 2025 stored the position that an aircraft or a drone reports as if the receiver had been
    /// there, but only once they knew it.
    /// </summary>
    internal static PositionSubject PositionOf(string phy, bool separatesPositions) =>
        !separatesPositions && BuiltInCatalog.Catalog.FromSource(phy) is AircraftRadio or DroneRadio
            ? PositionSubject.Unknown
            : PositionSubject.Receiver;

    internal KismetDeviceDetails ReadDetails(KismetDevice device) {
        try {
            using JsonDocument json = KismetJson.Parse(ReadStoredJson(device));
            return KismetDetailsReader.Read(json.RootElement);
        } catch (Exception e) when (KismetJson.IsUnreadable(e)) {
            _unreadableDetails.Add(device.RowId);
            return new KismetDeviceDetails { Problem = "Kismet's details of this device can't be read." };
        }
    }

    internal JsonDocument ReadJson(KismetDevice device) => ParseJson(ReadStoredJson(device));

    internal JsonDocument ReadJson(KismetDataRecord record) => ParseJson(ReadValue("SELECT json FROM data WHERE rowid = $row", record.RowId));

    internal JsonDocument ReadJson(KismetSnapshot snapshot) => ParseJson(ReadValue("SELECT json FROM snapshots WHERE rowid = $row", snapshot.RowId));

    internal byte[] ReadBytes(KismetPacket packet) => _options.AllowPacketContents
        ? ReadValue("SELECT packet FROM packets WHERE rowid = $row", packet.RowId) as byte[] ?? []
        : throw new InvalidOperationException($"Packets can contain what people sent. Set {nameof(KismetLogOptions.AllowPacketContents)} to read them.");

    /// <summary>
    /// Everything that was heard of a device: packets, then data records. Kismet can keep one reception as both, with the
    /// same time and receiver. It then counts once, as a packet.
    /// </summary>
    internal IEnumerable<KismetSighting> ReadSightings(KismetDeviceId id) => WhileOpen(() => FindSightings(id));

    private static JsonDocument ParseJson(object json) {
        try {
            return KismetJson.Parse(json);
        } catch (JsonException e) {
            throw new ImportFormatException("What Kismet stored here can't be read.", e);
        }
    }

    private object ReadStoredJson(KismetDevice device) => ReadValue("SELECT device FROM devices WHERE rowid = $row", device.RowId);

    private object ReadValue(string sql, long row) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return _database.Lookup(sql, [row]).Select(r => r.GetValue(0)).FirstOrDefault() ?? string.Empty;
    }

    private IEnumerable<KismetSighting> FindSightings(KismetDeviceId id) {
        BuildSightingIndex();
        if (_index is not { } index || !_indexed.TryGetValue(id, out int number)) {
            yield break;
        }

        IEnumerable<long> packets = index.RowsOf(number).TakeWhile(row => row <= _packetNumbers);
        IEnumerable<long> records = index.RowsOf(number).SkipWhile(row => row <= _packetNumbers).Select(row => row - _packetNumbers);

        // Devices that Kismet keeps both of are rare, and have few data records.
        Dictionary<(long?, long?, string), long> unpaired = [];
        if (packets.Any()) {
            foreach (KismetDataRow row in _rows.DataAt(records)) {
                unpaired.TryAdd((row.Seconds, row.Microseconds, row.DataSource), row.RowId);
            }
        }

        HashSet<long> paired = [];
        foreach (KismetPacketRow row in _rows.PacketsAt(packets)) {
            KismetDataRecord? record = null;
            if (unpaired.Remove((row.Seconds, row.Microseconds, row.DataSource), out long found)) {
                paired.Add(found);
                record = _rows.DataAt([found]).Select(ToDataRecord).FirstOrDefault();
            }

            yield return ToPacket(row, record);
        }

        foreach (KismetDataRow row in _rows.DataAt(records.Where(r => !paired.Contains(r)))) {
            yield return ToDataRecord(row);
        }
    }

    private KismetPacket ToPacket(KismetPacketRow row, KismetDataRecord? record) => new(this, row.RowId) {
        Phy = row.Phy,
        DeviceId = row.Device,
        Time = KismetJson.Time(row.Seconds, row.Microseconds),
        DataSource = row.DataSource,
        ReceiverPosition = row.Receiver.Typed,
        ReportedPosition = row.Reported.Typed,
        Signal = KismetJson.Signal(row.Signal),
        Source = KismetJson.Address(row.Source),
        Destination = KismetJson.Address(row.Destination),
        FrequencyMhz = KismetJson.Megahertz(row.Kilohertz),
        Length = row.Length,
        LinkType = row.LinkType,
        IsDamaged = row.IsDamaged,
        PacketId = row.PacketId,
        Tags = row.Tags.Length > 0 ? row.Tags : null,
        DataRecord = record,
    };

    private KismetDataRecord ToDataRecord(KismetDataRow row) => new(this, row.RowId) {
        Phy = row.Phy,
        DeviceId = row.Device,
        Time = KismetJson.Time(row.Seconds, row.Microseconds),
        DataSource = row.DataSource,
        ReceiverPosition = row.Receiver.Typed,
        ReportedPosition = row.Reported.Typed,
        Signal = KismetJson.Signal(row.Signal),
        Type = row.Type,
    };

    /// <summary>The program may close the log while it goes through the items. SQLite alone would only say that something is closed.</summary>
    private IEnumerable<T> WhileOpen<T>(Func<IEnumerable<T>> read) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        foreach (T item in read()) {
            yield return item;
            ObjectDisposedException.ThrowIf(_isDisposed, this);
        }
    }

    /// <returns>Nothing if the file doesn't have the table.</returns>
    private IEnumerable<T> ReadEvents<T>(string table, string[] columns, Func<SqliteDataReader, T> read) => WhileOpen(() => !_database.HasTables(table)
        ? []
        : _database.Query($"SELECT t.rowid, {string.Join(", ", columns.Select(c => _database.ColumnOrNull(table, "t", c)))} FROM {table} t ORDER BY t.rowid")
            .Select(read));

    private KismetAlert ToAlert(SqliteDataReader row) {
        string phy = _rows.Word(row.Text(3));
        KismetAlert alert = new() {
            RowId = row.GetInt64(0),
            Time = KismetJson.Time(row.Integer(1), row.Integer(2)),
            Phy = phy,
            DeviceId = phy.Length > 0 && KismetJson.Address(row.Text(4)) is { } address ? new KismetDeviceId(phy, address) : null,
            Position = PointAt(row, 5),
            Header = _rows.Word(row.Text(7)),
        };

        try {
            using JsonDocument json = KismetJson.Parse(row.GetValue(8));
            JsonElement details = json.RootElement;
            return alert with {
                Text = details.Text("kismet.alert.text"),
                Class = details.TextOrNull("kismet.alert.class"),
                Severity = details.SmallCount("kismet.alert.severity") is { } severity && Enum.IsDefined((KismetAlertSeverity)severity)
                    ? (KismetAlertSeverity)severity
                    : null,
                Source = KismetJson.Address(details.Text("kismet.alert.source_mac")),
                Destination = KismetJson.Address(details.Text("kismet.alert.dest_mac")),
                Other = KismetJson.Address(details.Text("kismet.alert.other_mac")),
                Channel = details.Text("kismet.alert.channel") is { Length: > 0 } and not "0" and { } channel ? channel : null,
                FrequencyMhz = KismetJson.Megahertz(details.Number("kismet.alert.frequency")),
            };
        } catch (Exception e) when (KismetJson.IsUnreadable(e)) {
            _unreadableAlerts.Add(alert.RowId);
            return alert;
        }
    }

    /// <param name="first">The column with the latitude. The longitude follows it.</param>
    private static KismetPosition? PointAt(SqliteDataReader row, int first) =>
        new KismetRowPosition(row.Real(first), row.Real(first + 1), null).Typed;

    private IEnumerable<KismetDevice> ReadDevices(string sql, params (string Name, object Value)[] parameters) =>
        WhileOpen(() => _database.Query(sql, parameters).Select(ToDevice).OfType<KismetDevice>());

    private KismetDevice? ToDevice(SqliteDataReader row) {
        string phy = _rows.Word(row.Text(3));
        if (phy.Length == 0 || !KismetAddress.TryParse(row.Text(4), out KismetAddress address)) {
            _unreadableRows.Add(row.GetInt64(0));
            return null;
        }

        string type = _rows.Word(row.Text(5));
        return new KismetDevice(this, row.GetInt64(0)) {
            Id = new KismetDeviceId(phy, address),
            Type = type,
            Radio = RadioOf(phy, type),
            FirstSeen = KismetJson.Time(row.Integer(1)),
            LastSeen = KismetJson.Time(row.Integer(2)),
            StrongestSignal = KismetJson.Signal(row.Real(6)),
            DataBytes = row.Integer(7),
            Heard = Area(row, 8, PositionOf(phy, _separatesPositions)),
            Reported = Area(row, 14, PositionSubject.Transmitter),
        };
    }

    /// <param name="first">The column with the lowest latitude. The others follow it.</param>
    private static KismetArea? Area(SqliteDataReader row, int first, PositionSubject subject) {
        GeoPoint? Corner(int column) =>
            row.Real(column) is { } latitude && row.Real(column + 1) is { } longitude ? GeoPoint.TryCreate(latitude, longitude) : null;

        GeoPoint? low = Corner(first);
        GeoPoint? high = Corner(first + 2);
        GeoPoint? average = Corner(first + 4);
        GeoBounds? bounds = low is not null && high is not null && low.Latitude <= high.Latitude && low.Longitude <= high.Longitude
            ? new GeoBounds(low.Longitude, low.Latitude, high.Longitude, high.Latitude)
            : null;
        return bounds is null && average is null ? null : new KismetArea(bounds, average, subject);
    }

    private RadioType RadioOf(string phy, string type) {
        if (!_radios.TryGetValue((phy, type), out RadioType? radio)) {
            _radios[(phy, type)] = radio = BuiltInCatalog.Catalog.FromSource($"{phy}/{type}");
        }

        return radio;
    }

    private KismetLogInfo ReadInfo(string path) {
        bool hasPendingChanges = PendingChanges.Select(suffix => new FileInfo(path + suffix)).Any(f => f is { Exists: true, Length: > 0 });
        KismetLogInfo unknown = new(null, null, hasPendingChanges);
        return !_database.HasTables("KISMET") ? unknown : _database.Query("SELECT kismet_version, db_version FROM KISMET LIMIT 1")
            .Select(row => new KismetLogInfo(row.Text(0) is { Length: > 0 } version ? version : null, row.Whole(1), hasPendingChanges))
            .FirstOrDefault() ?? unknown;
    }

    private List<KismetDataSource> ReadDataSources() => !_database.HasTables("datasources") ? [] : [.. _database
        .Query("SELECT uuid, typestring, name, interface FROM datasources ORDER BY rowid")
        .Select(row => new KismetDataSource(row.Text(0), row.Text(1), row.Text(2), row.Text(3)))];
}

/// <summary>What a Kismet database says about itself.</summary>
/// <param name="LayoutVersion">The number that Kismet gives to the layout of its tables.</param>
/// <param name="HasPendingChanges">
/// Beside the file lies one with changes that SQLite hasn't put into it yet, because Kismet is still running or crashed.
/// Those changes aren't read. Close Kismet, or open a copy of both files with a SQLite program once, to get them.
/// </param>
public sealed record KismetLogInfo(string? KismetVersion, int? LayoutVersion, bool HasPendingChanges);

/// <summary>A receiver that Kismet listened with.</summary>
/// <param name="Uuid">What sightings and <see cref="KismetReceiver.DataSource"/> name it by.</param>
/// <param name="Type">Kismet's word for the kind of receiver, such as <c>linuxwifi</c>.</param>
public sealed record KismetDataSource(string Uuid, string Type, string Name, string Interface);
