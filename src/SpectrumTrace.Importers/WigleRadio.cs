using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <param name="IsDerived">Whether the channel was worked out from the frequency.</param>
internal readonly record struct WifiTuning(int? Megahertz, int? Channel, bool IsDerived);

/// <summary>What WiGLE's CSV files and databases have in common: one column means different things per radio.</summary>
internal static class WigleRadio {
    public static bool IsWifi(string type) => type is "WIFI" or "W";

    public static bool IsCellular(string type) =>
        type is "GSM" or "WCDMA" or "CDMA" or "LTE" or "NR" or "G" or "D" or "C" or "L" or "N";

    /// <summary>Cells are identified as <c>mcc-mnc-area-cell</c> everywhere else in the program.</summary>
    public static string Identifier(string type, string address) =>
        IsCellular(type) && FieldTransforms.SplitCellKey(address) is { } key
            ? $"{key.Mcc}-{key.Mnc}-{key.Area}-{key.Cell}"
            : address;

    /// <summary>Only Wi-Fi puts megahertz in the frequency column. For other radios it is a field of its own.</summary>
    public static WifiTuning Tuning(string type, int? frequency, int? channel) {
        if (!IsWifi(type)) {
            return default;
        }

        int? megahertz = frequency > 0 ? frequency : null;
        return channel > 0 ? new WifiTuning(megahertz, channel, false)
            : megahertz is { } value && WifiChannel.FromFrequency(value) is { } derived ? new WifiTuning(megahertz, derived, true)
            : new WifiTuning(megahertz, null, false);
    }
}
