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

        // A stranger may have written the file. Its views and triggers can't call functions that do more than calculate.
        using SqliteCommand settings = Command("PRAGMA trusted_schema = OFF; PRAGMA query_only = ON;", []);
        settings.ExecuteNonQuery();
    }

    /// <summary>The number that a program keeps in its database to tell the versions of its tables apart.</summary>
    public string SchemaVersion => Scalar("PRAGMA user_version").ToString(CultureInfo.InvariantCulture);

    public bool HasTables(params string[] tables) =>
        tables.All(t => Scalar("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name COLLATE NOCASE", ("$name", t)) == 1);

    public bool HasColumn(string table, string column) =>
        Scalar("SELECT count(*) FROM pragma_table_info($table) WHERE name = $column", ("$table", table), ("$column", column)) == 1;

    /// <summary>What to select for a column that not every version of a program writes.</summary>
    /// <param name="alias">What the query calls the table.</param>
    public string ColumnOrNull(string table, string alias, string column) => HasColumn(table, column) ? $"{alias}.{column}" : "NULL";

    /// <returns>0 when there is no number.</returns>
    public long Scalar(string sql, params (string Name, object Value)[] parameters) {
        using SqliteCommand command = Command(sql, parameters);
        return command.ExecuteScalar() as long? ?? 0;
    }

    /// <summary>Notes how many rows each other table has, as <c>not_read:</c> and its name, so that nothing is passed over in silence.</summary>
    /// <param name="notes">Receives a number for every table that isn't empty.</param>
    /// <param name="read">The tables that are read or have a note of their own.</param>
    public void CountUnreadTables(Dictionary<string, long> notes, params string[] read) {
        // SQLite's own tables hold nothing of the capture, and neither do Android's.
        const string sql =
            """
            SELECT name FROM sqlite_master
            WHERE type = 'table' AND rootpage > 0 AND name NOT LIKE 'sqlite\_%' ESCAPE '\' AND name NOT IN ('android_metadata', 'room_master_table')
            ORDER BY name
            """;
        foreach (string table in Query(sql).Select(row => row.Text(0)).Except(read, StringComparer.OrdinalIgnoreCase).ToList()) {
            if (Scalar($"SELECT count(*) FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\"") is > 0 and long rows) {
                notes[$"not_read:{table}"] = rows;
            }
        }
    }

    /// <summary>Reads rows one at a time. Damage found on the way becomes an error the user can understand.</summary>
    public IEnumerable<SqliteDataReader> Query(string sql, params (string Name, object Value)[] parameters) {
        using SqliteCommand command = Command(sql, parameters);
        using SqliteDataReader reader = Guard(command.ExecuteReader);
        while (Guard(reader.Read)) {
            yield return reader;
        }
    }

    /// <summary>Reads single rows whose numbers are known, in the order of the numbers. Those that don't exist are passed over.</summary>
    /// <param name="sql">Has the parameter <c>$row</c>.</param>
    public IEnumerable<SqliteDataReader> Lookup(string sql, IEnumerable<long> rows) {
        using SqliteCommand command = Command(sql, [("$row", 0L)]);
        foreach (long row in rows) {
            command.Parameters[0].Value = row;
            using SqliteDataReader reader = Guard(command.ExecuteReader);
            if (Guard(reader.Read)) {
                yield return reader;
            }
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
#pragma warning disable CA2100 // The text is always one of our own constants, but for the quoted name of a table.
        command.CommandText = sql;
#pragma warning restore CA2100
        foreach ((string name, object value) in parameters) {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}

/// <summary>
/// SQLite lets every column hold any type, whatever it was declared as. A value of the wrong type counts as missing, and
/// doesn't cost the rest of the row or the file.
/// </summary>
internal static class ReaderExtensions {
    /// <returns>The text as it is stored, null characters included. Never null.</returns>
    public static string Text(this SqliteDataReader reader, int column) =>
        reader.GetValue(column) as string ?? string.Empty;

    public static double? Real(this SqliteDataReader reader, int column) => reader.GetValue(column) switch {
        double value => value,
        long value => value,
        _ => null,
    };

    public static long? Integer(this SqliteDataReader reader, int column) => reader.GetValue(column) as long?;

    /// <summary>For measurements. A number that is too large becomes the largest there is, which no measurement can be.</summary>
    public static int? Whole(this SqliteDataReader reader, int column) =>
        reader.Integer(column) is { } value ? (int)long.Clamp(value, int.MinValue, int.MaxValue) : null;

    /// <summary>A time in milliseconds since 1970.</summary>
    public static SourceTime Time(this SqliteDataReader reader, int column) =>
        reader.Integer(column) is { } value ? SourceTime.FromUnixMilliseconds(value) : new SourceTime(null, null, TimeIssue.Missing);
}

/// <summary>Adds what a source reported and passes over what it left empty.</summary>
internal static class SourceFieldExtensions {
    public static void AddText(this List<SourceField> fields, string name, string value) {
        if (value.Length > 0) {
            fields.Add(new SourceField(name, value));
        }
    }

    /// <summary>For numbers where 0 means "not reported".</summary>
    public static void AddNumber(this List<SourceField> fields, string name, long? value) {
        if (value is { } number and not 0) {
            fields.Add(new SourceField(name, number.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
