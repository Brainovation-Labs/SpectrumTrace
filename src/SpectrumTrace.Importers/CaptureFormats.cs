namespace SpectrumTrace.Importers;

/// <summary>
/// The way in to everything that reads captures. A new format needs its importer here and its detection. None of these
/// objects keeps any state, so threads can share them.
/// </summary>
public static class CaptureFormats {
    public static IReadOnlyList<ICaptureImporter> Importers { get; } =
        [new WigleCsvImporter(), new WigleDatabaseImporter(), new WardriveGoDatabaseImporter(), new KismetImporter()];

    public static IFormatDetector Detector { get; } = new FormatDetector();

    public static IArchiveReader Archives { get; } = new ZipArchiveReader();
}
