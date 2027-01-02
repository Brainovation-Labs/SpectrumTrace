using Microsoft.Data.Sqlite;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// Which rows belong to which device, because Kismet's tables have no index for that. The data records are numbered on from
/// the packets, so that one number is enough.
/// </summary>
internal abstract class KismetSightingIndex(int devices) : IDisposable {
    private const int BytesPerRow = 12;

    protected int Devices => devices;

    /// <param name="rows">The highest number that a row can have, and so also a limit for how many there are.</param>
    /// <param name="memory">How many bytes of memory may be used.</param>
    public static KismetSightingIndex Create(int devices, long rows, long memory) =>
        rows <= memory / BytesPerRow && rows <= Array.MaxLength
            ? new InMemory(devices, (int)rows)
            : new InFile(devices);

    /// <summary>Rows have to come in the order of their numbers.</summary>
    /// <param name="device">The number of the device, from 0.</param>
    public abstract void Add(int device, long row);

    /// <summary>To be called once, after the last row and before anything is read.</summary>
    public abstract void Complete();

    public abstract IEnumerable<long> RowsOf(int device);

    public abstract void Dispose();

    private sealed class InMemory(int devices, int rows) : KismetSightingIndex(devices) {
        private int[] _device = new int[rows];
        private int[] _row = new int[rows];
        private int _count;
        private int[] _start = [];
        private int[] _sorted = [];

        public override void Add(int device, long row) => (_device[_count], _row[_count++]) = (device, (int)row);

        /// <summary>Counts the rows of each device first, which tells where its rows begin. So nothing has to be compared.</summary>
        public override void Complete() {
            _start = new int[Devices + 1];
            for (int i = 0; i < _count; i++) {
                _start[_device[i] + 1]++;
            }

            for (int i = 0; i < Devices; i++) {
                _start[i + 1] += _start[i];
            }

            int[] next = [.. _start];
            _sorted = new int[_count];
            for (int i = 0; i < _count; i++) {
                _sorted[next[_device[i]]++] = _row[i];
            }

            _device = _row = [];
        }

        public override IEnumerable<long> RowsOf(int device) {
            for (int i = _start[device]; i < _start[device + 1]; i++) {
                yield return _sorted[i];
            }
        }

        public override void Dispose() {
        }
    }

    /// <summary>A database without a name, which SQLite keeps in a temporary file and removes when it is closed.</summary>
    private sealed class InFile : KismetSightingIndex {
        private readonly SqliteConnection _connection = new("Data Source=;Pooling=False");
        private readonly SqliteCommand _add;

        public InFile(int devices) : base(devices) {
            _connection.Open();
            Run("PRAGMA journal_mode = OFF; PRAGMA temp_store = FILE; PRAGMA cache_size = -32768; CREATE TABLE sightings (device INT, row INT); BEGIN;");
            _add = _connection.CreateCommand();
            _add.CommandText = "INSERT INTO sightings VALUES ($device, $row)";
            _add.Parameters.Add("$device", SqliteType.Integer);
            _add.Parameters.Add("$row", SqliteType.Integer);
            _add.Prepare();
        }

        public override void Add(int device, long row) {
            _add.Parameters[0].Value = device;
            _add.Parameters[1].Value = row;
            _add.ExecuteNonQuery();
        }

        public override void Complete() => Run("COMMIT; CREATE INDEX by_device ON sightings (device, row);");

        public override IEnumerable<long> RowsOf(int device) {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT row FROM sightings WHERE device = $device ORDER BY row";
            command.Parameters.AddWithValue("$device", device);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read()) {
                yield return reader.GetInt64(0);
            }
        }

        public override void Dispose() {
            _add.Dispose();
            _connection.Dispose();
        }

        private void Run(string sql) {
            using SqliteCommand command = _connection.CreateCommand();
#pragma warning disable CA2100 // Always one of the constants above.
            command.CommandText = sql;
#pragma warning restore CA2100
            command.ExecuteNonQuery();
        }
    }
}
