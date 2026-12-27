namespace SpectrumTrace.Importers;

/// <summary>Choices the user makes for an import.</summary>
/// <param name="KismetReduction">Combine this many consecutive packets of a device into one observation: 1, 2 or 5.</param>
/// <param name="TimeZone">
/// The time zone that the capturing computer's clock was set to. Some formats write local times without saying where;
/// <see cref="CaptureFormat.NeedsTimeZone"/> tells which. It never affects times that are UTC or state their offset.
/// </param>
public sealed record ImportOptions(int KismetReduction = 1, TimeZoneInfo? TimeZone = null);

/// <summary>Reads one family of file formats.</summary>
public interface ICaptureImporter {
    string ParserKey { get; }

    ICaptureReader Open(string path, ImportOptions options);
}

/// <summary>
/// One pass over a file. The same file and options must always give the same records in the same order, because an
/// interrupted import continues by skipping the records it already has.
/// </summary>
public interface ICaptureReader : IDisposable {
    IEnumerable<SourceRecord> Read();

    /// <summary>Places that the file marks as private. They are taken over before its first record is stored.</summary>
    IReadOnlyList<SourcePrivacyZone> PrivacyZones => [];

    /// <summary>What the file says about a session, such as the app and phone that recorded it.</summary>
    IReadOnlyDictionary<string, string> DescribeSession(string session);

    /// <summary>Counts of what the file held that did not become records. Complete once <see cref="Read"/> has ended.</summary>
    IReadOnlyDictionary<string, long> Notes { get; }
}

/// <summary>Recognizes a file by its contents, never by its name.</summary>
public interface IFormatDetector {
    /// <returns>The code of a source format, or null when the file isn't one we can read.</returns>
    string? Detect(string path);

    /// <summary>
    /// Judges a file by its beginning, so that one inside an archive needn't be unpacked just to be turned away.
    /// </summary>
    /// <returns>False when <see cref="Detect"/> would certainly return null.</returns>
    bool MayBeCapture(Stream content);
}

/// <summary>The file can't be read as the format it appeared to be. The message is shown to the user.</summary>
public sealed class ImportFormatException : Exception {
    public ImportFormatException(string message)
        : base(message) {
    }

    public ImportFormatException(string message, Exception innerException)
        : base(message, innerException) {
    }

    public ImportFormatException() {
    }
}
