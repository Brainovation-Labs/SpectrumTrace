using System.Text;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers;

internal sealed class FormatDetector : IFormatDetector {
    /// <summary>Enough to unpack the first line, should the file be compressed.</summary>
    private const int StartLength = 1 << 16;

    private static readonly byte[] SqliteHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");

    public string? Detect(string path) {
        using (FileStream file = File.OpenRead(path)) {
            byte[] start = new byte[SqliteHeader.Length];
            int length = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            if (!start.AsSpan(0, length).SequenceEqual(SqliteHeader)) {
                return DetectText(CsvText.Open(path));
            }
        }

        try {
            using CaptureDatabase database = new(path);
            return database.HasTables("packets", "devices", "datasources") ? "kismet_db"
                : database.HasTables("network", "location") ? "wigle_sqlite"
                : database.HasTables("observations", "wigle_location") ? "wardrive_go_sqlite"
                : null;
        } catch (SqliteException) {
            return null;
        }
    }

    public bool MayBeCapture(Stream content) {
        ArgumentNullException.ThrowIfNull(content);
        byte[] start = new byte[StartLength];
        int length = content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);

        // Which tables a database has only shows once all of it is there.
        return start.AsSpan(0, length).StartsWith(SqliteHeader)
            || DetectText(CsvText.Open(new MemoryStream(start, 0, length))) is not null;
    }

    private static string? DetectText(StreamReader reader) {
        using StreamReader _ = reader;
        try {
            char[] start = new char[512];
            int length = reader.ReadBlock(start, 0, start.Length);
            string text = new(start, 0, length);
            return !text.StartsWith("WigleWifi", StringComparison.Ordinal) ? null
                : text.Contains("appRelease=WardriveGo", StringComparison.OrdinalIgnoreCase) ? "wardrive_go_csv"
                : "wigle_csv";
        } catch (InvalidDataException) {
            return null; // It began like a gzip file but isn't one.
        }
    }
}
