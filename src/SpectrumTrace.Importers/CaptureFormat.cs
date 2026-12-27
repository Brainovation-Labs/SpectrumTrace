namespace SpectrumTrace.Importers;

/// <summary>How far a format can be relied on.</summary>
public enum FormatSupport {
    /// <summary>What people mainly use the format for was checked against real files.</summary>
    Tested,

    /// <summary>
    /// Written from descriptions of the format, and tested with made-up files only, or with real ones that lack
    /// something important.
    /// </summary>
    Experimental,
}

/// <summary>A kind of file that can be read.</summary>
/// <param name="Code">What <see cref="IFormatDetector"/> returns.</param>
/// <param name="Importer">Reads it. Some importers read more than one format.</param>
/// <param name="Untested">What hasn't been checked against real files, if anything.</param>
/// <param name="NeedsTimeZone">Its times are local, so it can't be read unless <see cref="ImportOptions.TimeZone"/> is set.</param>
public sealed record CaptureFormat(
    string Code, string Name, ICaptureImporter Importer, FormatSupport Support = FormatSupport.Tested, string? Untested = null,
    bool NeedsTimeZone = false);
