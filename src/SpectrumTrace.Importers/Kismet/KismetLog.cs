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
/// Devices are read from the file one at a time, and the log keeps none of them, so a large file needs no more memory
/// than a small one unless the program collects what it gets. The file is never changed. Use a log from one thread at a
/// time.
/// </remarks>
public sealed class KismetLog : IDisposable {
    /// <summary>What SQLite adds to the name of a database for the file in which it keeps changes that aren't in it yet.</summary>
    private static readonly string[] PendingChanges = ["-journal", "-wal"];

    private readonly CaptureDatabase _database;
    private readonly string _selectDevices;
    private readonly bool _separatesPositions;
    private readonly HashSet<long> _unreadableRows = [];
    private readonly HashSet<long> _unreadableDetails = [];

    // Few different ones occur, and every device has one of each.
    private readonly Dictionary<string, string> _words = [];
    private readonly Dictionary<(string Phy, string Type), RadioType> _radios = [];
    private bool _isDisposed;

    private KismetLog(CaptureDatabase database, string path) {
        _database = database;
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

    /// <summary>
    /// What couldn't be read so far: <c>unreadable_devices</c> counts rows, <c>unreadable_device_details</c> devices whose
    /// details have a <see cref="KismetDeviceDetails.Problem"/>. Reading something twice doesn't count it twice.
    /// </summary>
    public IReadOnlyDictionary<string, long> Notes => new Dictionary<string, long> {
        ["unreadable_devices"] = _unreadableRows.Count,
        ["unreadable_device_details"] = _unreadableDetails.Count,
    };

    /// <param name="path">A full path.</param>
    /// <exception cref="ImportFormatException">The file isn't a Kismet database, or it is damaged.</exception>
    public static KismetLog Open(string path) {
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
                ? new KismetLog(database, path)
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

    public void Dispose() {
        _isDisposed = true;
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

    internal JsonDocument ReadJson(KismetDevice device) {
        try {
            return KismetJson.Parse(ReadStoredJson(device));
        } catch (JsonException e) {
            throw new ImportFormatException("Kismet's details of this device can't be read.", e);
        }
    }

    private object ReadStoredJson(KismetDevice device) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return _database.Query("SELECT device FROM devices WHERE rowid = $row", ("$row", device.RowId))
            .Select(row => row.GetValue(0))
            .FirstOrDefault() ?? string.Empty;
    }

    private IEnumerable<KismetDevice> ReadDevices(string sql, params (string Name, object Value)[] parameters) {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        foreach (SqliteDataReader row in _database.Query(sql, parameters)) {
            if (ToDevice(row) is { } device) {
                yield return device;

                // The program may have closed the log in the meantime.
                ObjectDisposedException.ThrowIf(_isDisposed, this);
            } else {
                _unreadableRows.Add(row.GetInt64(0));
            }
        }
    }

    private KismetDevice? ToDevice(SqliteDataReader row) {
        string phy = Word(row.Text(3));
        if (phy.Length == 0 || !KismetAddress.TryParse(row.Text(4), out KismetAddress address)) {
            return null;
        }

        string type = Word(row.Text(5));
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

    private string Word(string text) {
        if (!_words.TryGetValue(text, out string? word)) {
            _words[text] = word = text;
        }

        return word;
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
