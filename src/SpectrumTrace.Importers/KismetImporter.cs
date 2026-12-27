using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads a Kismet capture. Every packet with a position becomes (part of) an observation. After those comes one
/// summary per device, because only the device list has names and security, and some radios (Bluetooth among them)
/// appear nowhere else.
/// </summary>
internal sealed class KismetImporter : ICaptureImporter {
    public string ParserKey => "kismet_db";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(new CaptureDatabase(path), options.KismetReduction);

    private sealed class Reader(CaptureDatabase database, int reduction) : ICaptureReader {
        private const string DeviceListSession = "devices";
        private const string Bluetooth = "Bluetooth";
        private const string Wifi = "IEEE802.11";

        private readonly Dictionary<string, long> _notes = [];
        private readonly HashSet<(string Phy, string Address)> _located = [];
        private readonly bool _separatesPositions = database.HasColumn("devices", "reported_avg_lat");

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IEnumerable<SourceRecord> Read() => ReadPackets().Concat(ReadDevices());

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => database
            .Query("SELECT uuid, typestring, name, interface FROM datasources")
            .Where(row => row.Text(0) == session)
            .Select(row => new Dictionary<string, string> {
                ["type"] = row.Text(1),
                ["name"] = row.Text(2),
                ["interface"] = row.Text(3),
            })
            .FirstOrDefault() ?? [];

        public void Dispose() => database.Dispose();

        private static int? NonZero(double? value) => value is null or 0 ? null : (int)Math.Round(value.Value);

        private static int? ChannelOf(string radio, int? megahertz) =>
            megahertz is { } value ? BuiltInCatalog.Catalog.FromSource(radio).ChannelAt(value) : null;

        /// <summary>Kismet measures in kilohertz.</summary>
        private static int? Megahertz(double? kilohertz) => NonZero(kilohertz / 1000);

        /// <summary>
        /// Versions from 2022 to 2025 stored the position that an aircraft or a drone reports as if the receiver had been
        /// there, but only once they knew it. Later ones have columns of their own for it.
        /// </summary>
        private PositionSubject PositionOf(string phy) =>
            !_separatesPositions && BuiltInCatalog.Catalog.FromSource(phy) is AircraftRadio or DroneRadio
                ? PositionSubject.Unknown
                : PositionSubject.Receiver;

        private IEnumerable<SourceRecord> ReadPackets() {
            Dictionary<(string Phy, string Address, string DataSource), PacketGroup> open = [];
            foreach (Packet packet in ReadLocatedPackets()) {
                _located.Add((packet.Phy, packet.Address));
                if (reduction == 1) {
                    yield return Single(packet);
                    continue;
                }

                (string, string, string) key = (packet.Phy, packet.Address, packet.DataSource);
                if (open.TryGetValue(key, out PacketGroup? group) && !group.Accepts(packet)) {
                    yield return group.ToRecord(reduction);
                    group = null;
                }

                if (group is null) {
                    open[key] = group = new PacketGroup(packet);
                } else {
                    group.Add(packet);
                }

                if (group.Count == reduction) {
                    yield return group.ToRecord(reduction);
                    open.Remove(key);
                }
            }

            foreach (PacketGroup group in open.Values.OrderBy(g => g.FirstRowId)) {
                yield return group.ToRecord(reduction);
            }

            _notes["packets_without_position"] =
                database.Scalar("SELECT count(*) FROM packets WHERE error = 0 AND lat = 0 AND lon = 0");
            if (database.HasTables("data") && database.Scalar("SELECT count(*) FROM data") is > 0 and long messages) {
                _notes["messages_not_read"] = messages;
            }

            _notes["damaged_packets"] = database.Scalar("SELECT count(*) FROM packets WHERE error <> 0");
        }

        private static SourceRecord Single(Packet packet) => new() {
            Key = $"P{packet.RowId}",
            RadioType = packet.Phy,
            Identifier = packet.Address,
            Session = packet.DataSource,
            ObservedAt = packet.At,
            Latitude = packet.Latitude,
            Longitude = packet.Longitude,
            AltitudeMeters = packet.Altitude,
            Signal = packet.Signal,
            FrequencyMhz = packet.FrequencyMhz,
            Channel = packet.Channel,
            PositionOf = packet.PositionOf,
        };

        private IEnumerable<Packet> ReadLocatedPackets() {
            const string sql =
                """
                SELECT rowid, ts_sec, ts_usec, phyname, sourcemac, datasource, lat, lon, alt, signal, frequency
                FROM packets WHERE error = 0 AND (lat <> 0 OR lon <> 0)
                ORDER BY rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string phy = row.Text(3);
                int? megahertz = Megahertz(row.Real(10));
                yield return new Packet(
                    row.GetInt64(0), new Instant((row.Integer(1) * 1000) + (row.Integer(2) / 1000)), phy, row.Text(4),
                    row.Text(5), row.GetDouble(6), row.GetDouble(7), row.Real(8), NonZero(row.Real(9)), megahertz,
                    ChannelOf(phy, megahertz), PositionOf(phy));
            }
        }

        private IEnumerable<SourceRecord> ReadDevices() {
            const string sql =
                """
                SELECT rowid, first_time, last_time, phyname, devmac, type, strongest_signal, avg_lat, avg_lon, device
                FROM devices ORDER BY rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string phy = row.Text(3);
                string address = row.Text(4);
                string type = row.Text(5);
                DeviceDetails details = ReadDetails(row.Text(9), address);
                List<SourceField> fields = [new("type", type), .. details.Fields.Where(f => f.Name != "name" || f.Value != address)];
                if (phy is not (Wifi or Bluetooth)) {
                    fields.Add(new SourceField("phy", phy));
                }

                // Kismet averages a device's position over the whole capture. That is worth having only when there is
                // nothing better.
                bool useAverage = !_located.Contains((phy, address));
                yield return new SourceRecord {
                    Key = $"D{row.GetInt64(0)}",
                    Kind = ObservationKind.SourceSummary,
                    RadioType = $"{phy}/{details.Technology ?? type}",
                    Identifier = details.Identifier,
                    PositionOf = PositionOf(phy),
                    Session = DeviceListSession,
                    ObservedAt = new Instant(row.Integer(1) * 1000),
                    WindowEnd = new Instant(row.Integer(2) * 1000),
                    Latitude = useAverage ? row.Real(7) : null,
                    Longitude = useAverage ? row.Real(8) : null,
                    Signal = NonZero(row.Real(6)),
                    FrequencyMhz = details.FrequencyMhz,
                    Channel = ChannelOf($"{phy}/{type}", details.FrequencyMhz),
                    PacketCount = details.PacketCount,
                    Fields = fields,
                };
            }
        }

        private DeviceDetails ReadDetails(string json, string address) {
            try {
                using JsonDocument document = JsonDocument.Parse(json);
                return DeviceDetails.From(document.RootElement, address);
            } catch (JsonException) {
                _notes["unreadable_device_details"] = _notes.GetValueOrDefault("unreadable_device_details") + 1;
                return new DeviceDetails(address, null, [], null, null);
            }
        }

        private sealed record DeviceDetails(
            string? Identifier, string? Technology, IReadOnlyList<SourceField> Fields, int? FrequencyMhz, int? PacketCount) {
            public static DeviceDetails From(JsonElement device, string address) {
                List<SourceField> fields = [];
                AddText(fields, "name", device, "kismet.device.base.name");
                AddText(fields, "manuf", device, "kismet.device.base.manuf");

                if (Child(device, "dot11.device") is { } wifi) {
                    foreach (JsonElement network in Items(wifi, "dot11.device.advertised_ssid_map")) {
                        fields.Add(new SourceField("ssid", Text(network, "dot11.advertisedssid.ssid")));
                        AddText(fields, "crypt", network, "dot11.advertisedssid.crypt_string");
                        if (Number(network, "dot11.advertisedssid.cloaked") == 1) {
                            fields.Add(new SourceField("cloaked", "true"));
                        }
                    }

                    foreach (JsonElement probe in Items(wifi, "dot11.device.probed_ssid_map")) {
                        AddText(fields, "probed_ssid", probe, "dot11.probedssid.ssid");
                    }
                }

                if (Child(device, "bluetooth.device") is { } bluetooth) {
                    foreach (JsonElement service in Items(bluetooth, "bluetooth.device.service_uuid_vec")) {
                        fields.Add(new SourceField("service_uuid", service.ToString()));
                    }

                    if (Number(bluetooth, "bluetooth.device.txpower") is { } power and not 0) {
                        fields.Add(new SourceField("txpower", power.ToString(CultureInfo.InvariantCulture)));
                    }
                }

                (string? identifier, string? technology) = KismetRadioDetails.Read(device, fields, address);
                return new DeviceDetails(
                    identifier,
                    technology,
                    fields,
                    Megahertz(Number(device, "kismet.device.base.frequency")),
                    NonZero(Number(device, "kismet.device.base.packets.total")));
            }

            private static void AddText(List<SourceField> fields, string name, JsonElement parent, string key) {
                string text = Text(parent, key);
                if (text.Length > 0 && text != "Unknown") {
                    fields.Add(new SourceField(name, text));
                }
            }

            private static JsonElement? Child(JsonElement parent, string key) =>
                parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out JsonElement child) ? child : null;

            private static string Text(JsonElement parent, string key) =>
                Child(parent, key) is { ValueKind: JsonValueKind.String } child
                    ? child.GetString()!.Replace("\0", null, StringComparison.Ordinal)
                    : string.Empty;

            private static double? Number(JsonElement parent, string key) =>
                Child(parent, key) is { ValueKind: JsonValueKind.Number } child ? child.GetDouble() : null;

            /// <summary>Newer versions of Kismet write these collections as arrays, older ones as objects.</summary>
            private static IEnumerable<JsonElement> Items(JsonElement parent, string key) => Child(parent, key) switch {
                { ValueKind: JsonValueKind.Array } array => array.EnumerateArray(),
                { ValueKind: JsonValueKind.Object } map => map.EnumerateObject().Select(p => p.Value),
                _ => [],
            };
        }
    }
}
