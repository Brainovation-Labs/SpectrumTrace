using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SpectrumTrace.Text;

namespace SpectrumTrace.Identification;

/// <summary>
/// Reads the address blocks and company IDs the IEEE publishes as CSV, and the company identifiers, service numbers and
/// kinds of device the Bluetooth SIG publishes as YAML.
/// </summary>
public static partial class RegistryFile {
    private static readonly Dictionary<string, (RegistryKind Kind, int Digits)> Blocks = new() {
        ["MA-L"] = (RegistryKind.IeeeMaL, 6),
        ["MA-M"] = (RegistryKind.IeeeMaM, 7),
        ["MA-S"] = (RegistryKind.IeeeMaS, 9),
        ["IAB"] = (RegistryKind.IeeeIab, 9),
        ["CID"] = (RegistryKind.IeeeCid, 6),
    };

    /// <summary>
    /// The Bluetooth SIG hands out numbers to companies and organizations from FFFF downwards. The lists of other things
    /// that have the same form as theirs have small numbers.
    /// </summary>
    private const int LowestAssignedService = 0x8000;

    /// <returns>Null when the text isn't one of these lists.</returns>
    public static Registry? Read(Stream content) {
        using StreamReader text = new(content, Encoding.UTF8);
        using CsvLines lines = new(text);
        while (lines.Next() is { } line) {
            if (line.StartsWith("company_identifiers:", StringComparison.Ordinal)) {
                return ReadCompanies(lines);
            }

            if (line.StartsWith("uuids:", StringComparison.Ordinal)) {
                return ReadServices(lines);
            }

            if (line.StartsWith("appearance_values:", StringComparison.Ordinal)) {
                return BluetoothTypeFile.ReadAppearances(lines);
            }

            if (line.StartsWith("cod_services:", StringComparison.Ordinal)) {
                return BluetoothTypeFile.ReadClasses(lines);
            }

            List<string> header = CsvText.Split(line, out _);
            if (header.Contains("Assignment") && header.Contains("Organization Name")) {
                return ReadBlocks(lines, header);
            }

            if (line.Length > 0 && line[0] != '#' && line != "---") {
                return null;
            }
        }

        return null;
    }

    private static Registry? ReadBlocks(CsvLines lines, List<string> header) {
        (int registry, int assignment, int organization) =
            (header.IndexOf("Registry"), header.IndexOf("Assignment"), header.IndexOf("Organization Name"));
        if (registry < 0) {
            return null;
        }

        (RegistryKind Kind, int Digits)? block = null;
        Dictionary<string, string> entries = [];

        // Addresses, which aren't used here, may span lines.
        while (lines.NextRow(header.Count, f => Blocks.ContainsKey(f[registry])) is { Fields: var fields }) {
            if (fields.Count != header.Count) {
                continue;
            }

            block ??= Blocks.TryGetValue(fields[registry], out (RegistryKind, int) known) ? known : null;
            if (block is not { } expected) {
                return null;
            }

            string prefix = fields[assignment].Trim().ToUpperInvariant();
            string name = fields[organization].Trim();
            if (prefix.Length == expected.Digits && prefix.All(char.IsAsciiHexDigit) && name.Length > 0) {
                Add(entries, prefix, name);
            }
        }

        return block is { } found && entries.Count > 0 ? new Registry(found.Kind, entries) : null;
    }

    /// <summary>Understands exactly the YAML this file is written in: pairs of a value and a name, one per line.</summary>
    private static Registry? ReadCompanies(CsvLines lines) {
        Dictionary<string, string> entries = [];
        string? id = null;
        while (lines.Next() is { } line) {
            if (CompanyValue().Match(line) is { Success: true } value) {
                id = int.Parse(value.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            } else if (id is not null && EntryName().Match(line) is { Success: true } name) {
                Add(entries, id, Unquote(name.Groups[1].Value));
                id = null;
            }
        }

        return entries.Count > 0 ? new Registry(RegistryKind.BtCompany, entries) : null;
    }

    /// <summary>
    /// The SIG publishes its numbers for services, characteristics, units and more in files of the same form. A single
    /// entry that is no service means that the file is one of the others.
    /// </summary>
    private static Registry? ReadServices(CsvLines lines) {
        Dictionary<string, string> entries = [];
        (string? number, string? name, string? id) = (null, null, null);
        while (lines.Next() is { } line) {
            if (ServiceNumber().Match(line) is { Success: true } next) {
                if (!AddEntry()) {
                    return null;
                }

                (number, name, id) = (next.Groups[1].Value.ToUpperInvariant(), null, null);
            } else if (EntryName().Match(line) is { Success: true } text) {
                name = Unquote(text.Groups[1].Value);
            } else if (EntryId().Match(line) is { Success: true } code) {
                id = code.Groups[1].Value;
            }
        }

        return AddEntry() && entries.Count > 0 ? new Registry(RegistryKind.BtService, entries) : null;

        bool AddEntry() {
            if (number is null) {
                return true;
            }

            bool isService = id is null
                ? int.Parse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture) >= LowestAssignedService
                : id.StartsWith("org.bluetooth.service.", StringComparison.Ordinal);
            if (isService && name is not null) {
                Add(entries, number, name);
            }

            return isService;
        }
    }

    /// <summary>A few numbers are listed for more than one organization.</summary>
    internal static void Add(Dictionary<string, string> entries, string key, string name) {
        if (!entries.TryAdd(key, name) && !entries[key].Split(" / ").Contains(name)) {
            entries[key] += $" / {name}";
        }
    }

    internal static string Unquote(string text) => text switch {
        ['\'', .. string inner, '\''] => inner.Replace("''", "'", StringComparison.Ordinal),
        ['"', .. string inner, '"'] => Escaped().Replace(inner, "$1"),
        _ => text,
    };

    [GeneratedRegex(@"^\s*-?\s*value:\s*0x([0-9A-Fa-f]{1,4})\s*$")]
    private static partial Regex CompanyValue();

    [GeneratedRegex(@"^\s*-?\s*name:\s*(\S.*?)\s*$")]
    private static partial Regex EntryName();

    [GeneratedRegex(@"^\s*-?\s*uuid:\s*0x([0-9A-Fa-f]{4})\s*$")]
    private static partial Regex ServiceNumber();

    [GeneratedRegex(@"^\s*-?\s*id:\s*(\S+)\s*$")]
    private static partial Regex EntryId();

    [GeneratedRegex(@"\\([""\\])")]
    private static partial Regex Escaped();
}
