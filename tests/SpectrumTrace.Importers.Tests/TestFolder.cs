using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SpectrumTrace.Importers.Tests;

/// <summary>Capture files made up for the tests. Real ones would reveal where somebody lives.</summary>
internal sealed class TestFolder : IDisposable {
    public const string WigleHeader =
        "WigleWifi-1.6,appRelease=2.111,model=Test,release=16\n"
        + "MAC,SSID,AuthMode,FirstSeen,Channel,Frequency,RSSI,CurrentLatitude,CurrentLongitude,AltitudeMeters,AccuracyMeters,RCOIs,MfgrId,Type\n";

    private readonly string _path = Directory.CreateTempSubdirectory("spectrumtrace-importers-").FullName;

    public string Text(string content) => Bytes(Encoding.UTF8.GetBytes(content));

    public string Compressed(string content) {
        using MemoryStream target = new();
        using (GZipStream zip = new(target, CompressionLevel.Fastest)) {
            zip.Write(Encoding.UTF8.GetBytes(content));
        }

        return Bytes(target.ToArray());
    }

    public string Bytes(byte[] content) {
        string file = NewPath();
        File.WriteAllBytes(file, content);
        return file;
    }

    /// <summary>For the readers that look for a second file beside theirs.</summary>
    public string Named(string name, byte[] content) {
        string file = Path.Combine(_path, name);
        File.WriteAllBytes(file, content);
        return file;
    }

    /// <summary>A zip file.</summary>
    public string Archive(params (string Name, string Content)[] files) {
        using MemoryStream target = new();
        using (ZipArchive zip = new(target, ZipArchiveMode.Create, leaveOpen: true)) {
            foreach ((string name, string content) in files) {
                using Stream entry = zip.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return Bytes(target.ToArray());
    }

    public string Database(string sql) {
        string file = NewPath();
        using SqliteConnection connection = new($"Data Source={file};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
        return file;
    }

    /// <summary>Finds out the format and reads the whole file, as a program would.</summary>
    public static (string Format, List<SourceRecord> Records, IReadOnlyDictionary<string, long> Notes) Read(string path, string? zone = null) {
        CaptureFormat format = CaptureFormats.Find(CaptureFormats.Detector.Detect(path)) ?? throw new InvalidOperationException("The file wasn't recognized.");
        using ICaptureReader reader = format.Importer.Open(path, new ImportOptions(TimeZone: zone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(zone)));
        List<SourceRecord> records = [.. reader.Read()];
        return (format.Code, records, reader.Notes);
    }

    public void Dispose() => Directory.Delete(_path, recursive: true);

    /// <summary>Has a space and a hash sign, which would break a carelessly built database address.</summary>
    private string NewPath() => Path.Combine(_path, $"capture # {Path.GetRandomFileName()}");
}
