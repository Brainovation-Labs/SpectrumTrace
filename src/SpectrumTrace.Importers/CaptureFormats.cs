namespace SpectrumTrace.Importers;

/// <summary>
/// The way in to everything that reads captures. A new format needs a line here and a signature in the detector. None
/// of these objects keeps any state, so threads can share them.
/// </summary>
public static class CaptureFormats {
    private const string NoRealFiles = "Everything: there were no real files to check it with.";

    /// <summary>Every format that can be read.</summary>
    public static IReadOnlyList<CaptureFormat> All { get; } = CreateFormats();

    public static IReadOnlyList<ICaptureImporter> Importers { get; } = [.. All.Select(f => f.Importer).Distinct()];

    public static IFormatDetector Detector { get; } = new FormatDetector();

    public static IArchiveReader Archives { get; } = new ZipArchiveReader();

    /// <summary>The format with a code that <see cref="Detector"/> returned, or null when there is none.</summary>
    public static CaptureFormat? Find(string? code) => All.FirstOrDefault(f => f.Code == code);

    private static CaptureFormat[] CreateFormats() {
        const FormatSupport Experimental = FormatSupport.Experimental;
        WigleCsvImporter wigleCsv = new();
        KmlImporter kml = new();
        PacketImporter packets = new();
        return
        [
            new("wigle_csv", "WiGLE CSV", wigleCsv),
            new("wigle_sqlite", "WiGLE database", new WigleDatabaseImporter()),
            new("wardrive_go_csv", "Wardrive Go CSV", wigleCsv),
            new("wardrive_go_sqlite", "Wardrive Go database", new WardriveGoDatabaseImporter()),
            new("wardrive_go_aircraft", "Wardrive Go aircraft JSON", new AircraftImporter()),
            new("kismet_db", "Kismet database", new KismetImporter()),
            new("kismet_netxml", "Kismet netxml", new KismetXmlImporter(), Experimental,
                "Files that Kismet itself wrote, and positions. Only airodump-ng's files were checked, and they had none.", true),
            new("kismet_csv", "Kismet CSV", new KismetCsvImporter(), Experimental,
                "Files that Kismet itself wrote, and positions. Only airodump-ng's files were checked, and they had none.", true),
            new("airodump_log", "airodump-ng log", new AirodumpLogImporter(), Untested: "Positions: the files that were checked had none.", NeedsTimeZone: true),
            new("airodump_summary", "airodump-ng CSV", new AirodumpSummaryImporter(), NeedsTimeZone: true),
            new("pcap", "Packet capture (pcap)", packets, Untested: "Positions, and files with a PPI header."),
            new("pcapng", "Packet capture (pcapng)", packets, Experimental,
                "Positions, and files that a capturing program wrote. Only converted pcap files were checked."),
            new("kml", "KML", kml, Untested: "WiGLE's site surveys, and files from programs other than WiGLE."),
            new("kmz", "KMZ", kml, Experimental, "The archive around the KML: there were no real files to check it with."),
            new("gpx", "GPX track", new GpxImporter()),
            new("nmea", "NMEA log", new NmeaImporter(), Experimental, NoRealFiles),
            new("vistumbler_csv", "Vistumbler detailed CSV", new VistumblerImporter(), Experimental, NoRealFiles),
        ];
    }
}
