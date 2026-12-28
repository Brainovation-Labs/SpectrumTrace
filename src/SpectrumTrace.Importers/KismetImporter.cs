using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.Data.Sqlite;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads a Kismet capture. Every packet that names its sender becomes (part of) an observation. After those comes one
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

        /// <summary>Only the beginning of a packet is read: the header of the receiver and that of the frame. Not what people sent.</summary>
        private const int HeaderBytes = 512;

        private readonly Dictionary<string, long> _notes = [];
        private readonly Dictionary<MacAddress, string> _addresses = [];
        private readonly Dictionary<(string Phy, int Megahertz), int?> _channels = [];
        private readonly Dictionary<string, PositionSubject> _subjects = [];
        private readonly HashSet<(string Phy, string Address)> _located = [];
        private readonly HashSet<string> _unreadable = [];
        private readonly bool _separatesPositions = database.HasColumn("devices", "reported_avg_lat");

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> Details {
            get {
                Dictionary<string, string> details = new() {
                    ["sightings"] = database.Scalar("SELECT count(*) FROM packets").ToString(CultureInfo.InvariantCulture),
                };
                if (database.HasTables("KISMET")) {
                    foreach (SqliteDataReader row in database.Query("SELECT kismet_version, db_version FROM KISMET LIMIT 1")) {
                        details["kismet_version"] = row.Text(0);
                        details["format_version"] = row.Integer(1)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                    }
                }

                // Kismet names its file after the local time at which it started, so this shows what the clock was set to.
                if (database.HasTables("messages") && database.Scalar("SELECT min(ts_sec) FROM messages") is > 0 and long first) {
                    details["first_message"] = first.ToString(CultureInfo.InvariantCulture);
                }

                return details;
            }
        }

        public IEnumerable<SourceRecord> Read() => ReadPackets().Concat(ReadDevices()).Concat(CountTheRest());

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => !database.HasTables("datasources") ? [] : database
            .Query("SELECT uuid, typestring, name, interface FROM datasources")
            .Where(row => row.Text(0) == session)
            .Select(row => new Dictionary<string, string> {
                ["type"] = row.Text(1),
                ["name"] = row.Text(2),
                ["interface"] = row.Text(3),
            })
            .FirstOrDefault() ?? [];

        public IEnumerable<SourceRecord> ReadDevices() {
            string sql =
                $"""
                SELECT d.rowid, d.first_time, d.last_time, d.phyname, d.devmac, d.type, d.strongest_signal,
                       {database.ColumnOrNull("devices", "d", "avg_lat")}, {database.ColumnOrNull("devices", "d", "avg_lon")},
                       d.device
                FROM devices d ORDER BY d.rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                string phy = row.Text(3);
                string address = row.Text(4);
                string type = row.Text(5);
                DeviceDetails details = ReadDetails(row.GetValue(9), address);
                List<SourceField> fields = [new("type", type), .. details.Fields.Where(f => f.Name != "name" || f.Value != address)];
                if (phy is not (Wifi or Bluetooth)) {
                    fields.Add(new SourceField("phy", phy));
                }

                // Kismet averages a device's position over the whole capture. That is worth having only when there is
                // nothing better.
                bool useAverage = !_located.Contains((phy, Normalize(address)));
                yield return new SourceRecord {
                    Key = $"D{row.GetInt64(0)}",
                    Kind = ObservationKind.SourceSummary,
                    RadioType = $"{phy}/{details.Technology ?? type}",
                    Identifier = details.Identifier,
                    PositionOf = PositionOf(phy),
                    Session = DeviceListSession,
                    WindowEnd = Time(row.Integer(2)).At,
                    Latitude = useAverage ? row.Real(7) : null,
                    Longitude = useAverage ? row.Real(8) : null,
                    Signal = NonZero(row.Real(6)),
                    FrequencyMhz = details.FrequencyMhz,
                    Channel = ChannelOf($"{phy}/{type}", details.FrequencyMhz),
                    IsChannelDerived = details.FrequencyMhz is not null,
                    PacketCount = details.PacketCount,
                    Fields = fields,
                }.At(Time(row.Integer(1)));
            }
        }

        public void Dispose() => database.Dispose();

        /// <summary>Adds no records, only notes.</summary>
        private IEnumerable<SourceRecord> CountTheRest() {
            database.CountUnreadTables(_notes, "KISMET", "packets", "devices", "datasources", "data");
            yield break;
        }

        private static int? NonZero(double? value) => value is null or 0 ? null : (int)Math.Round(value.Value);

        private static string Normalize(string address) => MacAddress.TryParse(address, out MacAddress mac) ? mac.ToString() : address;

        private static SourceTime Time(long? seconds, long? microseconds = null) => seconds is { } value
            ? SourceTime.FromUnixMilliseconds((value * 1000) + ((microseconds ?? 0) / 1000))
            : new SourceTime(null, null, TimeIssue.Missing);

        /// <summary>Kismet measures in kilohertz.</summary>
        private static int? Megahertz(double? kilohertz) => NonZero(kilohertz / 1000);

        /// <summary>
        /// Versions from 2022 to 2025 stored the position that an aircraft or a drone reports as if the receiver had been
        /// there, but only once they knew it. Later ones have columns of their own for it.
        /// </summary>
        private PositionSubject PositionOf(string phy) {
            if (!_subjects.TryGetValue(phy, out PositionSubject subject)) {
                _subjects[phy] = subject = !_separatesPositions && BuiltInCatalog.Catalog.FromSource(phy) is AircraftRadio or DroneRadio
                    ? PositionSubject.Unknown
                    : PositionSubject.Receiver;
            }

            return subject;
        }

        private int? ChannelOf(string radio, int? megahertz) {
            if (megahertz is not { } value) {
                return null;
            }

            if (!_channels.TryGetValue((radio, value), out int? channel)) {
                _channels[(radio, value)] = channel = BuiltInCatalog.Catalog.FromSource(radio).ChannelAt(value);
            }

            return channel;
        }

        private IEnumerable<SourceRecord> ReadPackets() {
            Dictionary<(string Phy, string Address, string DataSource), PacketGroup> open = [];
            _notes["packets_without_position"] = 0;
            _notes["damaged_packets"] = 0;
            foreach (Packet packet in ReadNamedPackets()) {
                if (packet.Latitude is null) {
                    _notes.Count("packets_without_position");
                } else {
                    _located.Add((packet.Phy, packet.Address));
                }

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

            if (database.HasTables("data") && database.Scalar("SELECT count(*) FROM data") is > 0 and long messages) {
                _notes["messages_not_read"] = messages;
            }
        }

        private static SourceRecord Single(Packet packet) => new SourceRecord {
            Key = $"P{packet.RowId}",
            RadioType = packet.Phy,
            Identifier = packet.Address,
            Session = packet.DataSource,
            Latitude = packet.Latitude,
            Longitude = packet.Longitude,
            AltitudeMeters = packet.Altitude,
            Signal = packet.Signal,
            FrequencyMhz = packet.FrequencyMhz,
            Channel = packet.Channel,
            IsChannelDerived = packet.Channel is not null,
            PositionOf = packet.PositionOf,
            Fields = packet.Fields,
        }.At(packet.Time);

        /// <summary>
        /// The packets that name their sender. Kismet's own column for it is wrong for a frame that an access point passes on,
        /// so for Wi-Fi the frame itself is asked.
        /// </summary>
        private IEnumerable<Packet> ReadNamedPackets() {
            // Several receivers write at once, so the rows are only roughly in the order of time.
            string sql =
                $"""
                SELECT rowid, ts_sec, ts_usec, phyname, sourcemac, datasource, lat, lon, alt, signal, frequency, error, dlt,
                       substr(packet, 1, {HeaderBytes})
                FROM packets ORDER BY ts_sec, rowid
                """;
            foreach (SqliteDataReader row in database.Query(sql)) {
                if (row.Integer(11) is not (null or 0)) {
                    _notes.Count("damaged_packets");
                    continue;
                }

                string phy = row.Text(3);
                IReadOnlyList<SourceField> fields = [];
                string? address = phy == Wifi
                    ? ReadSender(row.Whole(12) ?? 0, row.GetValue(13) as byte[] ?? [], out fields)
                    : ReadSender(row.Text(4));

                if (address is null) {
                    continue;
                }

                // Kismet writes 0 for a position that it doesn't have.
                double? latitude = row.Real(6);
                double? longitude = row.Real(7);
                bool isLocated = latitude is not null && longitude is not null && (latitude != 0 || longitude != 0);
                int? megahertz = Megahertz(row.Real(10));
                yield return new Packet(
                    row.GetInt64(0), Time(row.Integer(1), row.Integer(2)), phy, address, row.Text(5), isLocated ? latitude : null,
                    isLocated ? longitude : null, row.Real(8), NonZero(row.Real(9)), megahertz,
                    ChannelOf(phy, megahertz), PositionOf(phy), fields);
            }
        }

        private string? ReadSender(string address) {
            if (MacAddress.TryParse(address, out MacAddress sender) && sender == default) {
                _notes.Count("frames_without_sender");
                return null;
            }

            return address;
        }

        private string? ReadSender(int linkType, ReadOnlySpan<byte> packet, out IReadOnlyList<SourceField> fields) {
            fields = [];
            WifiHeader header = default;
            FrameSender sender = LinkLayer.Find(linkType) is not { } layer ? FrameSender.Unsupported
                : layer.Read(packet, out _) is not { } start ? FrameSender.Damaged
                : WifiHeader.Read(packet[start..], out header);
            if (sender != FrameSender.Known) {
                _notes.Count(sender switch {
                    FrameSender.Unnamed => "frames_without_sender",
                    FrameSender.Damaged => "damaged_packets",
                    _ => "unsupported_packets",
                });
                return null;
            }

            if (header.AccessPoint is { } accessPoint) {
                fields = [new SourceField("associated_bssid", Text(accessPoint))];
            }

            return Text(header.Sender);
        }

        /// <summary>A capture has millions of packets, but few devices.</summary>
        private string Text(MacAddress address) {
            if (!_addresses.TryGetValue(address, out string? text)) {
                _addresses[address] = text = address.ToString();
            }

            return text;
        }

        /// <param name="json">Kismet stores the text as bytes.</param>
        private DeviceDetails ReadDetails(object json, string address) {
            try {
                using JsonDocument document = json is byte[] bytes && Utf8.IsValid(bytes)
                    ? JsonDocument.Parse(bytes)
                    : JsonDocument.Parse(json is byte[] damaged ? Encoding.UTF8.GetString(damaged) : json as string ?? string.Empty);
                return DeviceDetails.From(document.RootElement, address);
            } catch (Exception e) when (e is JsonException or InvalidOperationException) { // The second is for text that isn't Unicode.
                _unreadable.Add(address);
                _notes["unreadable_device_details"] = _unreadable.Count;
                return new DeviceDetails(address, null, [], null, null);
            }
        }

        private sealed record DeviceDetails(
            string? Identifier, string? Technology, IReadOnlyList<SourceField> Fields, int? FrequencyMhz, int? PacketCount) {
            public static DeviceDetails From(JsonElement device, string address) {
                List<SourceField> fields = [];
                AddText(fields, "name", device, "kismet.device.base.name");
                AddText(fields, "manuf", device, "kismet.device.base.manuf");

                fields.AddText("common_name", Text(device, "kismet.device.base.commonname"));

                if (Child(device, "dot11.device") is { } wifi) {
                    if (Child(wifi, "dot11.device.last_beaconed_ssid_record") is { } last) {
                        fields.AddText("last_ssid", Text(last, "dot11.advertisedssid.ssid"));
                        fields.AddText("last_crypt", Text(last, "dot11.advertisedssid.crypt_string"));
                    }

                    foreach (JsonElement network in Items(wifi, "dot11.device.advertised_ssid_map")) {
                        fields.Add(new SourceField("ssid", Text(network, "dot11.advertisedssid.ssid")));
                        AddText(fields, "crypt", network, "dot11.advertisedssid.crypt_string");
                        if (Number(network, "dot11.advertisedssid.cloaked") == 1) {
                            fields.Add(new SourceField("cloaked", "true"));
                        }
                    }

                    foreach (JsonElement probe in Items(wifi, "dot11.device.probed_ssid_map")) {
                        fields.AddText("probed_ssid", Text(probe, "dot11.probedssid.ssid"));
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
