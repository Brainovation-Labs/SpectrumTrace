using System.Globalization;
using System.Text.RegularExpressions;
using SpectrumTrace.Text;

namespace SpectrumTrace.Identification;

/// <summary>
/// Reads the lists of what Bluetooth devices can say they are. Like <see cref="RegistryFile"/>, it understands exactly the
/// YAML these files are written in: one key and value per line.
/// </summary>
internal static partial class BluetoothTypeFile {
    /// <summary>The bits of a class of device that hold the major class.</summary>
    private const int Major = 0x1F00;

    /// <summary>Entries with these names say nothing about a device.</summary>
    private static readonly string[] Fillers = ["Uncategorized", "Undefined", "Unknown", "Reserved"];

    /// <summary>An appearance has ten bits for the category and six for the subcategory.</summary>
    public static Registry? ReadAppearances(CsvLines lines) {
        Dictionary<string, string> entries = [];
        (int? category, int? value) = (null, null);
        foreach ((string key, string text) in Pairs(lines)) {
            switch (key) {
                case "category":
                    value = category = Number(text) << 6;
                    break;
                case "value":
                    value = category | Number(text);
                    break;
                case "name" when value is { } number:
                    Add(entries, number.ToString(CultureInfo.InvariantCulture), text);
                    value = null;
                    break;
                default:
                    break;
            }
        }

        return entries.Count > 0 ? new Registry(RegistryKind.BtAppearance, entries) : null;
    }

    /// <summary>
    /// A class of device has a major class (bits 8 to 12), a minor one (bits 2 to 7) whose meaning depends on it, and a bit
    /// for each kind of service (from 13). Some major classes split the bits of the minor one between two lists.
    /// </summary>
    public static Registry? ReadClasses(CsvLines lines) {
        Dictionary<string, string> entries = [];
        (int major, int upperBits, int mask, int shift) = (0, 0, 0, 0);
        bool isSingleBit = false;
        (int Mask, int Value)? pattern = null;
        foreach ((string key, string text) in Pairs(lines)) {
            switch (key) {
                case "bit":
                    pattern = Number(text) is { } bit ? (1 << bit, 1 << bit) : null;
                    break;
                case "major":
                    major = (Number(text) ?? 0) << 8;
                    upperBits = 6;
                    pattern = (Major, major);
                    break;
                case "subsplit":
                    upperBits = Number(text) ?? 6;
                    break;
                case "minor":
                    (isSingleBit, shift) = (false, 8 - upperBits);
                    mask = ((1 << upperBits) - 1) << shift;
                    break;
                case "minor_bits":
                    isSingleBit = true;
                    break;
                case "subminor":
                    (isSingleBit, shift) = (false, 2);
                    mask = ((1 << (6 - upperBits)) - 1) << shift;
                    break;
                case "value":
                    pattern = Number(text) is not { } number ? null
                        : isSingleBit ? (Major | (1 << number), major | (1 << number))
                        : (Major | mask, major | (number << shift));
                    break;
                case "name" when pattern is { } found:
                    Add(entries, string.Create(CultureInfo.InvariantCulture, $"{found.Mask:X6}:{found.Value:X6}"), text);
                    pattern = null;
                    break;
                default:
                    break;
            }
        }

        return entries.Count > 0 ? new Registry(RegistryKind.BtClass, entries) : null;
    }

    private static void Add(Dictionary<string, string> entries, string key, string text) {
        string name = RegistryFile.Unquote(text);
        if (!Array.Exists(Fillers, f => name.StartsWith(f, StringComparison.Ordinal))) {
            RegistryFile.Add(entries, key, name);
        }
    }

    private static IEnumerable<(string Key, string Text)> Pairs(CsvLines lines) {
        while (lines.Next() is { } line) {
            if (Pair().Match(line) is { Success: true } pair) {
                yield return (pair.Groups[1].Value, pair.Groups[2].Value);
            }
        }
    }

    private static int? Number(string text) {
        bool isHex = text.StartsWith("0x", StringComparison.Ordinal);
        return int.TryParse(
            isHex ? text[2..] : text, isHex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            ? number
            : null;
    }

    [GeneratedRegex(@"^\s*(?:-\s*)?([a-z_]+):\s*(.*?)\s*$")]
    private static partial Regex Pair();
}
