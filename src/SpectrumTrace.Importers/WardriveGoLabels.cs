namespace SpectrumTrace.Importers;

/// <summary>
/// When Wardrive Go recognizes a device that has no name of its own, it writes the brand where the name belongs. These
/// are the brands seen in real backups. A backup says which devices it applies to; a CSV file leaves it to us.
/// </summary>
internal static class WardriveGoLabels {
    private static readonly HashSet<string> Brands = new(StringComparer.Ordinal) {
        "Alarm.com", "Amcrest", "Arlo", "Axon", "Blink", "DJI", "Dahua", "Dexcom", "Ezviz", "Flock", "GN hearing aid",
        "Globalstar", "GoPro", "Hanwha", "Hikvision", "Lorex", "MeshCore", "Meshtastic", "Meta", "Motorola Solutions",
        "Nest", "Netradyne", "Oticon", "PRO-VISION", "Reolink", "Ring", "Samsara", "Samsung SmartTag", "Sierra Wireless",
        "SimpliSafe", "Tile", "Verkada", "Vivint", "Vivotek", "WardriveESP", "WatchGuard", "WiFi Pineapple",
        "Widex/Signia", "Wyze",
    };

    public static bool Contains(string name) => Brands.Contains(name);
}
