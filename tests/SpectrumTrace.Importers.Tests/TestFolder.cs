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

    public string Database(string sql) {
        string file = NewPath();
        using SqliteConnection connection = new($"Data Source={file};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
        return file;
    }

    public void Dispose() => Directory.Delete(_path, recursive: true);

    /// <summary>Has a space and a hash sign, which would break a carelessly built database address.</summary>
    private string NewPath() => Path.Combine(_path, $"capture # {Path.GetRandomFileName()}");
}
