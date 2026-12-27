using System.Collections.Frozen;

namespace SpectrumTrace.Importers;

/// <summary>
/// The named functions that field mappings refer to. Each takes the source text and the mapping's argument, and
/// returns the values it finds. An empty result means "nothing to record", which is not an error.
/// </summary>
public static class FieldTransforms {
    private static readonly char[] ListSeparators = [' ', ',', ';'];

    private static readonly FrozenDictionary<string, Func<string, string?, IEnumerable<string>>> Registry =
        new Dictionary<string, Func<string, string?, IEnumerable<string>>> {
            ["identity"] = (text, _) => [text],
            ["non_empty"] = (text, _) => text.Length == 0 ? [] : [text],
            ["list"] = (text, _) => text.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries),
            ["empty_is_true"] = (text, _) => text.Length == 0 ? ["true"] : [],
            ["wigle_capabilities"] = (text, _) => Tokens(text),
            ["auth_mode"] = (text, _) => [AuthMode(text)],
            ["wigle_cell_key"] = CellKeyPart,
        }.ToFrozenDictionary();

    public static IEnumerable<string> Names => Registry.Keys;

    public static IEnumerable<string> Apply(string name, string text, string? argument) =>
        Registry.TryGetValue(name, out Func<string, string?, IEnumerable<string>>? transform)
            ? transform(text, argument)
            : throw new InvalidOperationException($"There is no field transform named '{name}'.");

    /// <summary>Splits a WiGLE cell key, <c>operator_area_cell</c>, whose operator is the MCC followed by the MNC.</summary>
    public static (string Mcc, string Mnc, string Area, string Cell)? SplitCellKey(string text) {
        ArgumentNullException.ThrowIfNull(text);
        string[] parts = text.Split('_');
        return parts.Length == 3 && parts[0].Length is 5 or 6 && parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))
            ? (parts[0][..3], parts[0][3..], parts[1], parts[2])
            : null;
    }

    /// <summary><c>[WPA2-PSK-CCMP][ESS]</c> gives <c>WPA2-PSK-CCMP</c> and <c>ESS</c>.</summary>
    private static string[] Tokens(string text) =>
        text.Split(['[', ']'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// The strongest security a network offers. A WPA2/WPA3 transition network counts as WPA3. The order matters:
    /// "RSN" and "WPA2" describe nearly everything newer as well.
    /// </summary>
    private static string AuthMode(string text) {
        bool Has(string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

        return text.Length == 0 ? "unknown"
            : Has("EAP") ? "enterprise"
            : Has("SAE") || Has("WPA3") ? "wpa3"
            : Has("OWE") ? "owe"
            : Has("WPA2") || Has("RSN") ? "wpa2"
            : Has("WPA") ? "wpa"
            : Has("WEP") ? "wep"
            : Has("ESS") || Has("Open") || Has("None") ? "open"
            : "unknown";
    }

    private static string[] CellKeyPart(string text, string? part) {
        if (SplitCellKey(text) is not { } key) {
            return [];
        }

        return part switch {
            "mcc" => [key.Mcc],
            "mnc" => [key.Mnc],
            "area" => [key.Area],
            "cell" => [key.Cell],
            _ => throw new InvalidOperationException($"A cell key has no part '{part}'."),
        };
    }
}
