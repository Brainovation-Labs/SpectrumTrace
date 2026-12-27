using System.Text.Json;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Importers;

/// <summary>
/// What Kismet's device list says about radios other than Wi-Fi and Bluetooth. Kismet makes up a hardware address for
/// most of them, so what really identifies the device has to be taken from its details.
/// </summary>
internal static class KismetRadioDetails {
    /// <summary>What Kismet writes for a network number or short address that it hasn't seen.</summary>
    private const string NotSeen = "65535";

    /// <summary>
    /// The values worth having, by the part of the details they are in. The last part of a name becomes that of the field.
    /// </summary>
    private static readonly Dictionary<string, string[]> Wanted = new() {
        ["adsb.device"] = ["adsb.device.icao", "adsb.device.callsign"],
        ["rtladsb.device"] = ["rtladsb.device.icao", "rtladsb.device.callsign", "rtladsb.device.regid"],
        ["802154.device"] =
        [
            "802154.device.pan_id", "802154.device.ext_pan_id", "802154.device.short_addr", "802154.device.ieee_addr",
            "802154.device.network_type", "802154.device.network_name", "802154.device.role", "802154.device.stack_profile",
        ],
        ["sensor.device"] =
        [
            "sensor.device.model", "sensor.device.id", "sensor.device.subchannel", "sensor.device.battery",
            "sensor.device.temperature", "sensor.device.moisture", "sensor.device.tpms.pressure_kpa",
        ],
        ["rtl433.device"] =
        [
            "rtl433.device.model", "rtl433.device.id", "rtl433.device.rtlchannel", "rtl433.device.battery",
            "rtl433.device.temperature", "rtl433.device.humidity", "rtl433.device.tpms.pressure_kpa",
        ],
        ["cellular.device"] =
        [
            "cellular.cell.mcc", "cellular.cell.mnc", "cellular.cell.tac", "cellular.cell.cellid", "cellular.cell.pci",
            "cellular.cell.arfcn", "cellular.cell.operator", "cellular.cell.rat",
        ],
        ["uav.device"] =
        [
            "uav.manufacturer", "uav.model", "uav.serialnumber", "uav.remoteid.registration_id", "uav.remoteid.operator_id",
            "uav.remoteid.ua_type",
        ],
    };

    /// <summary>These are 0 when the sensor didn't send them.</summary>
    private static readonly HashSet<string> ZeroMeansMissing =
        ["moisture", "humidity", "pressure_kpa", "stack_profile", "ua_type"];

    /// <summary>Adds the details of <paramref name="device"/> to <paramref name="fields"/>.</summary>
    /// <returns>Null for the identifier when Kismet knows only a part of it.</returns>
    public static (string? Identifier, string? Technology) Read(JsonElement device, List<SourceField> fields, string address) {
        if (device.ValueKind != JsonValueKind.Object) {
            return (address, null);
        }

        foreach ((string name, string[] wanted) in Wanted) {
            if (!device.TryGetProperty(name, out JsonElement details)) {
                continue;
            }

            Dictionary<string, string> values = [];
            Collect(details, wanted, values, 0);

            // A drone that announces itself by Wi-Fi or Bluetooth has the details of both, some under the same names.
            string prefix = name == "uav.device" ? "uav_" : string.Empty;
            foreach (string key in wanted.Select(LastPart).Where(values.ContainsKey)) {
                fields.AddText(prefix + key, values[key]);
            }

            switch (name) {
                case "adsb.device" or "rtladsb.device":
                    return (Identify(BuiltInCatalog.Aircraft, Value("icao")) ?? address, null);
                case "cellular.device":
                    string cell = $"{Value("mcc")}-{Value("mnc")}-{Value("tac")}-{Value("cellid")}";
                    return (Identify(BuiltInCatalog.Cellular, cell), Value("rat"));
                case "uav.device" when device.TryGetProperty("kismet.device.base.phyname", out JsonElement phy) && phy.ValueEquals("UAV"):
                    return (Identify(BuiltInCatalog.Drone, Value("serialnumber")) ?? address, null);
            }

            string? Value(string key) => values.GetValueOrDefault(key);
        }

        return (address, null);
    }

    private static string? Identify(RadioType type, string? identifier) =>
        type.TryIdentify(identifier, out DeviceIdentity? identity) ? identity?.Identifier : null;

    private static string LastPart(string name) => name[(name.LastIndexOf('.') + 1)..];

    /// <summary>Kismet puts the values of a sensor or a drone into groups, one level below the device.</summary>
    private static void Collect(JsonElement parent, string[] wanted, Dictionary<string, string> values, int depth) {
        if (parent.ValueKind != JsonValueKind.Object || depth > 1) {
            return;
        }

        foreach (JsonProperty property in parent.EnumerateObject()) {
            string key = LastPart(property.Name);
            if (property.Value.ValueKind == JsonValueKind.Object) {
                Collect(property.Value, wanted, values, depth + 1);
            } else if (wanted.Contains(property.Name) && property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number) {
                string text = property.Value.ToString().Replace("\0", null, StringComparison.Ordinal).Trim();
                bool isMissing = text.Length == 0 || (key is "pan_id" or "short_addr" && text == NotSeen)
                    || (ZeroMeansMissing.Contains(key) && SourceText.Real(text) == 0);
                if (!isMissing) {
                    values.TryAdd(key, text);
                }
            }
        }
    }
}
