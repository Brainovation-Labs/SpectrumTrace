using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Observations;

/// <summary>What identifies a device within a dataset: the kind of identifier and its canonical text.</summary>
/// <param name="Kind">The code of an identity kind in the catalog.</param>
public sealed partial record DeviceIdentity(string Kind, string Identifier) {
    private static readonly RadioTypeCode Wifi = RadioTypeCode.Parse("wifi");
    private static readonly RadioTypeCode Bluetooth = RadioTypeCode.Parse("bluetooth");
    private static readonly RadioTypeCode Classic = RadioTypeCode.Parse("bluetooth.classic");
    private static readonly RadioTypeCode Cellular = RadioTypeCode.Parse("cellular");

    /// <summary>The largest values of the field sizes phones use, which they report when a number isn't known.</summary>
    private static readonly HashSet<string> UnknownCellNumbers =
        ["65535", "16777215", "268435455", "2147483647", "68719476735", "9223372036854775807"];

    /// <summary>Works out a device's identity from its radio type and the identifier the source gave.</summary>
    /// <param name="identity">Null when the source has no lasting identifier for the device, which is not an error.</param>
    /// <returns>False when the identifier is malformed.</returns>
    public static bool TryResolve(RadioTypeCode type, string? identifier, out DeviceIdentity? identity) {
        ArgumentNullException.ThrowIfNull(type);
        identity = null;
        if (string.IsNullOrWhiteSpace(identifier)) {
            return true;
        }

        if (IsWithin(type, Cellular)) {
            Match cell = CellIdentifier().Match(identifier);
            if (cell.Success && !UnknownCellNumbers.Contains(cell.Groups["area"].Value)
                && !UnknownCellNumbers.Contains(cell.Groups["cell"].Value)) {
                identity = new DeviceIdentity("cell_global_id", identifier);
            }

            return cell.Success;
        }

        bool isWifi = IsWithin(type, Wifi);
        if (!isWifi && !IsWithin(type, Bluetooth)) {
            identity = new DeviceIdentity("source_key", identifier);
            return true;
        }

        if (!MacAddress.TryParse(identifier, out MacAddress mac)) {
            return false;
        }

        if (mac == default || mac.IsBroadcast) {
            return true;
        }

        // No supported source says whether a BLE address is public or random, so its kind stays unknown.
        string kind = isWifi ? (mac.IsLocallyAdministered ? "wifi_bssid_laa" : "wifi_bssid")
            : IsWithin(type, Classic) ? "bt_bd_addr"
            : "bt_address_unknown";
        identity = new DeviceIdentity(kind, mac.ToString());
        return true;
    }

    private static bool IsWithin(RadioTypeCode type, RadioTypeCode node) => type == node || type.IsDescendantOf(node);

    [GeneratedRegex(@"^\d{3}-\d{2,3}-(?<area>\d+)-(?<cell>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CellIdentifier();
}
