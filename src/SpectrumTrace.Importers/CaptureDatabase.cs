using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SpectrumTrace.Importers;

/// <summary>A capture file that is itself a SQLite database, opened so that nothing can change it.</summary>
internal sealed class CaptureDatabase : IDisposable {
    private readonly SqliteConnection _connection;

    public CaptureDatabase(string path) {
        // "Immutable" also keeps SQLite from creating journal files next to the stored original.
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = $"{new Uri(path).AbsoluteUri}?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        _connection.Open();
    }

    public bool HasTables(params string[] tables) =>
        tables.All(t => Scalar("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name", ("$name", t)) == 1);

    public bool HasColumn(string table, string column) =>
        Scalar("SELECT count(*) FROM pragma_table_info($table) WHERE name = $column", ("$table", table), ("$column", column)) == 1;

    public long Scalar(string sql, params (string Name, object Value)[] parameters) {
        using SqliteCommand command = Command(sql, parameters);
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>Reads rows one at a time. Damage found on the way becomes an error the user can understand.</summary>
    public IEnumerable<SqliteDataReader> Query(string sql) {
        using SqliteCommand command = Command(sql, []);
        using SqliteDataReader reader = Guard(command.ExecuteReader);
        while (Guard(reader.Read)) {
            yield return reader;
        }
    }

    public void Dispose() => _connection.Dispose();

    private static T Guard<T>(Func<T> read) {
        try {
            return read();
        } catch (SqliteException e) {
            throw new ImportFormatException("The capture database is damaged or incomplete.", e);
        }
    }

    private SqliteCommand Command(string sql, (string Name, object Value)[] parameters) {
        SqliteCommand command = _connection.CreateCommand();
#pragma warning disable CA2100 // The text is always one of our own constants.
        command.CommandText = sql;
#pragma warning restore CA2100
        foreach ((string name, object value) in parameters) {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}

internal static class ReaderExtensions {
    public static string Text(this SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? string.Empty : reader.GetString(column).Replace("\0", null, StringComparison.Ordinal);

    public static double? Real(this SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDouble(column);

    public static long Integer(this SqliteDataReader reader, int column) => reader.IsDBNull(column) ? 0 : reader.GetInt64(column);
}

/// <summary>Adds what a source reported and passes over what it left empty.</summary>
internal static class SourceFieldExtensions {
    public static void AddText(this List<SourceField> fields, string name, string value) {
        if (value.Length > 0) {
            fields.Add(new SourceField(name, value));
        }
    }

    /// <summary>For numbers where 0 means "not reported".</summary>
    public static void AddNumber(this List<SourceField> fields, string name, long value) {
        if (value != 0) {
            fields.Add(new SourceField(name, value.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
