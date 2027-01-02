using System.Globalization;
using System.Text.Json;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers.Kismet;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads a Kismet capture. Every packet that names its sender becomes (part of) an observation. After those comes one
/// summary per device, because only the device list has names and security, and some radios (Bluetooth among them)
/// appear nowhere else.
/// </summary>
internal sealed class KismetImporter : ICaptureImporter {
    public string ParserKey => "kismet_db";

    public ICaptureReader Open(string path, ImportOptions options) => new Reader(KismetLog.Open(path), options.KismetReduction);

    private sealed class Reader(KismetLog log, int reduction) : ICaptureReader {
        private const string DeviceListSession = "devices";
        private const string Bluetooth = "Bluetooth";

        private readonly Dictionary<string, long> _notes = [];
        private readonly Dictionary<KismetAddress, string> _addresses = [];
        private readonly Dictionary<(string Phy, int Megahertz), int?> _channels = [];
        private readonly HashSet<(string Phy, string Address)> _located = [];
        private readonly HashSet<string> _unreadable = [];

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> Details {
            get {
                Dictionary<string, string> details = new() {
                    ["sightings"] = log.Database.Scalar("SELECT count(*) FROM packets").ToString(CultureInfo.InvariantCulture),
                };
                if (log.Info is not { KismetVersion: null, LayoutVersion: null }) {
                    details["kismet_version"] = log.Info.KismetVersion ?? string.Empty;
                    details["format_version"] = log.Info.LayoutVersion?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                }

                // Kismet names its file after the local time at which it started, so this shows what the clock was set to.
                if (log.Database.HasTables("messages") && log.Database.Scalar("SELECT min(ts_sec) FROM messages") is > 0 and long first) {
                    details["first_message"] = first.ToString(CultureInfo.InvariantCulture);
                }

                return details;
            }
        }

        public IEnumerable<SourceRecord> Read() => ReadPackets().Concat(ReadDevices()).Concat(CountTheRest());

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => log.DataSources
            .Where(source => source.Uuid == session)
            .Select(source => new Dictionary<string, string> {
                ["type"] = source.Type,
                ["name"] = source.Name,
                ["interface"] = source.Interface,
            })
            .FirstOrDefault() ?? [];

        public IEnumerable<SourceRecord> ReadDevices() {
            foreach (KismetDeviceRow row in log.Rows.Devices) {
                DeviceDetails details = ReadDetails(log.Rows.DeviceJson(row.RowId), row.Address);
                List<SourceField> fields = [new("type", row.Type), .. details.Fields.Where(f => f.Name != "name" || f.Value != row.Address)];
                if (row.Phy is not (KismetRows.Wifi or Bluetooth)) {
                    fields.Add(new SourceField("phy", row.Phy));
                }

                // Kismet averages a device's position over the whole capture. That is worth having only when there is
                // nothing better.
                bool useAverage = !_located.Contains((row.Phy, Normalize(row.Address)));
                yield return new SourceRecord {
                    Key = $"D{row.RowId}",
                    Kind = ObservationKind.SourceSummary,
                    RadioType = $"{row.Phy}/{details.Technology ?? row.Type}",
                    Identifier = details.Identifier,
                    PositionOf = log.PositionOf(row.Phy),
                    Session = DeviceListSession,
                    WindowEnd = Time(row.LastSeconds).At,
                    Latitude = useAverage ? row.Heard.Average.Latitude : null,
                    Longitude = useAverage ? row.Heard.Average.Longitude : null,
                    Signal = NonZero(row.StrongestSignal),
                    FrequencyMhz = details.FrequencyMhz,
                    Channel = ChannelOf($"{row.Phy}/{row.Type}", details.FrequencyMhz),
                    IsChannelDerived = details.FrequencyMhz is not null,
                    PacketCount = details.PacketCount,
                    Fields = fields,
                }.At(Time(row.FirstSeconds));
            }
        }

        public void Dispose() => log.Dispose();

        /// <summary>Adds no records, only notes.</summary>
        private IEnumerable<SourceRecord> CountTheRest() {
            log.Database.CountUnreadTables(_notes, "KISMET", "packets", "devices", "datasources", "data");
            yield break;
        }

        private static int? NonZero(double? value) => value is null or 0 ? null : (int)Math.Round(value.Value);

        private static string Normalize(string address) => MacAddress.TryParse(address, out MacAddress mac) ? mac.ToString() : address;

        private static SourceTime Time(long? seconds, long? microseconds = null) => seconds is { } value
            ? SourceTime.FromUnixMilliseconds((value * 1000) + ((microseconds ?? 0) / 1000))
            : new SourceTime(null, null, TimeIssue.Missing);

        /// <summary>Kismet measures in kilohertz.</summary>
        private static int? Megahertz(double? kilohertz) => NonZero(kilohertz / 1000);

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

            if (log.Database.HasTables("data") && log.Database.Scalar("SELECT count(*) FROM data") is > 0 and long messages) {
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

        /// <summary>The packets that name their sender.</summary>
        private IEnumerable<Packet> ReadNamedPackets() {
            foreach (KismetPacketRow row in log.Rows.PacketsInTimeOrder) {
                if (FindSender(row) is not { } address) {
                    continue;
                }

                IReadOnlyList<SourceField> fields = row.AccessPoint is { } accessPoint ? [new("associated_bssid", Text(accessPoint))] : [];
                // Kismet writes 0 for a position that it doesn't have.
                (double? latitude, double? longitude, double? altitude) = row.Receiver;
                bool isLocated = latitude is not null && longitude is not null && (latitude != 0 || longitude != 0);
                int? megahertz = Megahertz(row.Kilohertz);
                yield return new Packet(
                    row.RowId, Time(row.Seconds, row.Microseconds), row.Phy, address, row.DataSource, isLocated ? latitude : null,
                    isLocated ? longitude : null, altitude, NonZero(row.Signal), megahertz,
                    ChannelOf(row.Phy, megahertz), log.PositionOf(row.Phy), fields);
            }
        }

        /// <returns>Null for a packet that doesn't name it, which then is counted.</returns>
        private string? FindSender(KismetPacketRow row) {
            string? problem = row switch {
                { IsDamaged: true } or { Phy: KismetRows.Wifi, Sender: FrameSender.Damaged } => "damaged_packets",
                { Phy: KismetRows.Wifi, Sender: FrameSender.Unnamed } => "frames_without_sender",
                { Phy: KismetRows.Wifi, Sender: FrameSender.Unsupported } => "unsupported_packets",
                { Phy: not KismetRows.Wifi } when MacAddress.TryParse(row.Source, out MacAddress sender) && sender == default => "frames_without_sender",
                _ => null,
            };
            if (problem is not null) {
                _notes.Count(problem);
                return null;
            }

            return row is { Phy: KismetRows.Wifi, Device: { } device } ? Text(device.Address) : row.Source;
        }

        /// <summary>A capture has millions of packets, but few devices.</summary>
        private string Text(KismetAddress address) {
            if (!_addresses.TryGetValue(address, out string? text)) {
                _addresses[address] = text = address.ToString();
            }

            return text;
        }

        private DeviceDetails ReadDetails(object json, string address) {
            try {
                using JsonDocument document = KismetJson.Parse(json);
                return DeviceDetails.From(document.RootElement, address);
            } catch (Exception e) when (KismetJson.IsUnreadable(e)) {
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

                fields.AddText("common_name", device.Text("kismet.device.base.commonname"));

                if (device.Child("dot11.device") is { } wifi) {
                    if (wifi.Child("dot11.device.last_beaconed_ssid_record") is { } last) {
                        fields.AddText("last_ssid", last.Text("dot11.advertisedssid.ssid"));
                        fields.AddText("last_crypt", last.Text("dot11.advertisedssid.crypt_string"));
                    }

                    foreach (JsonElement network in wifi.Items("dot11.device.advertised_ssid_map")) {
                        fields.Add(new SourceField("ssid", network.Text("dot11.advertisedssid.ssid")));
                        AddText(fields, "crypt", network, "dot11.advertisedssid.crypt_string");
                        if (network.Number("dot11.advertisedssid.cloaked") == 1) {
                            fields.Add(new SourceField("cloaked", "true"));
                        }
                    }

                    foreach (JsonElement probe in wifi.Items("dot11.device.probed_ssid_map")) {
                        fields.AddText("probed_ssid", probe.Text("dot11.probedssid.ssid"));
                    }
                }

                if (device.Child("bluetooth.device") is { } bluetooth) {
                    foreach (JsonElement service in bluetooth.Items("bluetooth.device.service_uuid_vec")) {
                        fields.Add(new SourceField("service_uuid", service.ToString()));
                    }

                    if (bluetooth.Number("bluetooth.device.txpower") is { } power and not 0) {
                        fields.Add(new SourceField("txpower", power.ToString(CultureInfo.InvariantCulture)));
                    }
                }

                // What a sniffer of Bluetooth LE heard, which Kismet keeps apart from the devices that a scan found.
                if (device.Child("btle.device") is { } sniffed) {
                    foreach (JsonElement service in sniffed.Items("btle.device.service_uuid_vec")) {
                        fields.AddText("service_uuid", service.Text());
                    }

                    fields.AddText("manuf_company_id", sniffed.Text("btle.device.manuf_company_id"));
                    fields.AddText("appearance", sniffed.Number("btle.device.appearance")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                    fields.AddText("random_address_type", sniffed.Text("btle.device.random_address_type"));
                }

                (string? identifier, string? technology) = KismetRadioDetails.Read(device, fields, address);
                return new DeviceDetails(
                    identifier,
                    technology,
                    fields,
                    Megahertz(device.Number("kismet.device.base.frequency")),
                    NonZero(device.Number("kismet.device.base.packets.total")));
            }

            private static void AddText(List<SourceField> fields, string name, JsonElement parent, string key) {
                string text = parent.Text(key);
                if (text.Length > 0 && text != "Unknown") {
                    fields.Add(new SourceField(name, text));
                }
            }
        }
    }
}
