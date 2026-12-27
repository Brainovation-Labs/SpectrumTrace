using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SpectrumTrace.Importers;

/// <summary>Asks one signature after another. Only databases and archives can't be judged by their beginning.</summary>
internal sealed partial class FormatDetector : IFormatDetector {
    private const int StartLength = 1 << 16;

    private static readonly Signature[] Signatures =
    [
        new("wardrive_go_csv", s => s.Text.StartsWith("WigleWifi", StringComparison.Ordinal)
            && s.Text[..Math.Min(s.Text.Length, 512)].Contains("appRelease=WardriveGo", StringComparison.OrdinalIgnoreCase)),
        new("wigle_csv", s => s.Text.StartsWith("WigleWifi", StringComparison.Ordinal)),
        new("airodump_log", s => s.Text.StartsWith("LocalTime, GPSTime, ESSID, BSSID,", StringComparison.Ordinal)),
        new("airodump_summary", s => s.Text.StartsWith("BSSID, First time seen, Last time seen,", StringComparison.Ordinal)),
        new("kismet_csv", s => s.Text.StartsWith("Network;NetType;ESSID;BSSID;", StringComparison.Ordinal)),
        new("vistumbler_csv", s => VistumblerImporter.Recognizes(s.Text)),
        new("kml", s => s.XmlRoot == "kml"),
        new("gpx", s => s.XmlRoot == "gpx"),
        new("kismet_netxml", s => s.XmlRoot == "detection-run"),
        new("wardrive_go_aircraft", s => Aircraft().IsMatch(s.Text)),
        new("nmea", s => NmeaImporter.Recognizes(s.Text)),
        new("pcap", s => PcapSource.Recognizes(s.Bytes)),
        new("pcapng", s => PcapNgSource.Recognizes(s.Bytes)),
    ];

    public string? Detect(string path) {
        Start start;
        using (FileStream file = File.OpenRead(path)) {
            start = Start.Read(file);
        }

        return start.IsDatabase ? DetectDatabase(path) : start.IsArchive ? DetectArchive(path) : Match(start);
    }

    public bool MayBeCapture(Stream content) {
        ArgumentNullException.ThrowIfNull(content);
        Start start = Start.Read(content);

        // Which tables a database has, or which files an archive, only shows once all of it is there.
        return start.IsDatabase || start.IsArchive || Match(start) is not null;
    }

    private static string? Match(Start start) => Signatures.FirstOrDefault(s => s.Matches(start))?.Code;

    private static string? DetectDatabase(string path) {
        try {
            using CaptureDatabase database = new(path);
            return database.HasTables("packets", "devices") && (database.HasTables("KISMET") || database.HasTables("datasources")) ? "kismet_db"
                : database.HasTables("network", "location") ? "wigle_sqlite"
                : database.HasTables("observations", "wigle_location") ? "wardrive_go_sqlite"
                : null;
        } catch (SqliteException) {
            return null;
        }
    }

    /// <summary>
    /// An archive is a KMZ file when a KML file is the only capture in it. One that holds several is somebody's
    /// collection, and reading just its first KML file would lose the others.
    /// </summary>
    private static string? DetectArchive(string path) {
        try {
            using ZipArchive archive = ZipFile.OpenRead(path);
            return KmlImporter.MainFile(archive) is { } main && archive.Entries.All(e => e == main || !IsCapture(e)) ? "kmz" : null;
        } catch (InvalidDataException) {
            return null;
        }

        static bool IsCapture(ZipArchiveEntry entry) {
            using Stream content = entry.Open();
            Start start = Start.Read(content);
            return start.IsDatabase || start.IsArchive || Match(start) is not null;
        }
    }

    [GeneratedRegex(@"^\{\s*""(?:now""\s*:\s*[\d.]+\s*,.*?""aircraft""\s*:\s*\[|aircraft""\s*:\s*\[.*""now""\s*:)", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Aircraft();

    private sealed record Signature(string Code, Func<Start, bool> Matches);

    /// <summary>The beginning of a file, unpacked if it is compressed.</summary>
    private sealed partial class Start {
        private readonly Lazy<string> _text;
        private readonly Lazy<string?> _xmlRoot;

        private Start(byte[] bytes) {
            Bytes = bytes;
            _text = new Lazy<string>(() => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', '\r', '\n', ' ', '\0'));
            _xmlRoot = new Lazy<string?>(() =>
                Text.StartsWith('<') && XmlElement().Match(XmlComment().Replace(Text, string.Empty)) is { Success: true } match ? match.Groups["name"].Value : null);
        }

        public byte[] Bytes { get; }

        public string Text => _text.Value;

        /// <summary>The name of the first element, without its prefix, if this is XML.</summary>
        public string? XmlRoot => _xmlRoot.Value;

        public bool IsDatabase => Bytes.AsSpan().StartsWith("SQLite format 3\0"u8);

        public bool IsArchive => Bytes.AsSpan().StartsWith("PK\x03\x04"u8);

        public static Start Read(Stream content) {
            byte[] bytes = ReadStart(content);
            if (!bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B])) {
                return new Start(bytes);
            }

            using GZipStream unpacked = new(new MemoryStream(bytes), CompressionMode.Decompress);
            byte[] start = new byte[StartLength];
            int length = 0;
            try {
                int read;
                while (length < start.Length && (read = unpacked.Read(start, length, start.Length - length)) > 0) {
                    length += read;
                }
            } catch (InvalidDataException) {
                // It began like a gzip file but isn't one, or it is one that ends too early. What there is decides.
            }

            // A compressed database or archive isn't one that can be opened.
            Start result = new(start[..length]);
            return result.IsDatabase || result.IsArchive ? new Start([]) : result;
        }

        private static byte[] ReadStart(Stream content) {
            byte[] start = new byte[StartLength];
            return start[..content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)];
        }

        [GeneratedRegex(@"<(?:[\w.-]+:)?(?<name>[A-Za-z_][\w.-]*)", RegexOptions.CultureInvariant)]
        private static partial Regex XmlElement();

        [GeneratedRegex("<!--.*?-->", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
        private static partial Regex XmlComment();
    }
}
