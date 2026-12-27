using System.Globalization;
using System.Text;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>
/// Reads the Wi-Fi frames of a packet capture. Every frame that names its sender becomes a record. What people sent is
/// never looked at: only the headers, and the names of networks.
/// </summary>
internal sealed class PacketImporter : ICaptureImporter {
    public string ParserKey => "packets";

    public ICaptureReader Open(string path, ImportOptions options) {
        byte[] start = new byte[24];
        int length = ReadGuard.Run(() => {
            using Stream content = SourceFile.Open(path);
            return content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        });
        IPacketSource source = PcapNgSource.Recognizes(start.AsSpan(0, length)) ? new PcapNgSource()
            : PcapSource.Recognizes(start.AsSpan(0, length)) ? new PcapSource()
            : throw new ImportFormatException("The file isn't a packet capture.");
        return new Reader(SourceFile.Open(path), source);
    }

    private sealed class Reader(Stream content, IPacketSource source) : ICaptureReader {
        private readonly Dictionary<string, long> _notes = [];

        public IReadOnlyDictionary<string, long> Notes => _notes;

        public IReadOnlyDictionary<string, string> DescribeSession(string session) => new Dictionary<string, string>();

        public IEnumerable<SourceRecord> Read() => ReadFrames().Guarded();

        public void Dispose() => content.Dispose();

        private IEnumerable<SourceRecord> ReadFrames() {
            long number = 0;
            foreach (CapturedPacket packet in source.Read(content, _notes)) {
                number++;
                if (LinkLayer.Find(packet.LinkType) is not { } layer) {
                    _notes.Count("unsupported_packets");
                } else if (layer.Read(packet.Data.Span, out Reception reception) is not { } start || reception.IsDamaged) {
                    _notes.Count("damaged_frames");
                } else {
                    int end = packet.Data.Length - (reception.HasChecksum ? 4 : 0);
                    FrameSender sender = WifiFrame.Read(end < start ? default : packet.Data.Span[start..end], out WifiFrame? frame);
                    if (frame is null) {
                        _notes.Count(sender switch {
                            FrameSender.Unnamed => "frames_without_sender",
                            FrameSender.Damaged => "damaged_frames",
                            _ => "unsupported_packets",
                        });
                    } else {
                        yield return Describe(number, packet, reception, frame);
                    }
                }
            }
        }

        private static SourceRecord Describe(long number, CapturedPacket packet, Reception reception, WifiFrame frame) {
            List<SourceField> fields = [];
            if (frame.NetworkName is { } name) {
                if (frame.Kind == "probe_request") {
                    fields.AddText("probed_ssid", name); // Without a name it asks for any network.
                } else {
                    fields.AddName(name, true);
                }
            }

            fields.AddText("frame", frame.Kind);
            fields.AddText("associated_bssid", frame.AccessPoint?.ToString() ?? string.Empty);
            fields.AddText("noise", reception.Noise?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            PacketPosition? position = reception.Position ?? packet.Position;
            int? frequency = reception.FrequencyMhz is > 0 ? reception.FrequencyMhz : null;
            return new SourceRecord {
                Key = $"P{number}",
                RadioType = "WIFI",
                Identifier = frame.Sender.ToString(),
                Latitude = position?.Latitude,
                Longitude = position?.Longitude,
                AltitudeMeters = position?.Altitude,
                Signal = reception.Signal,
                FrequencyMhz = frequency,
                Channel = frequency is { } value ? WifiChannel.FromFrequency(value) : frame.Channel,
                Fields = fields,
            }.At(packet.Time);
        }
    }
}

/// <summary>What a frame says about who sent it.</summary>
internal enum FrameSender {
    Known,

    /// <summary>It names only the device it answers. The signal belongs to somebody else.</summary>
    Unnamed,

    /// <summary>It was cut short, or its sender has an address that no radio can have.</summary>
    Damaged,

    Unsupported,
}

/// <summary>
/// The beginning of a Wi-Fi frame. Only its second address reliably names the radio that sent it. In a frame that an
/// access point passes on, the "source" is a machine behind it, which was never on the air.
/// </summary>
/// <param name="AccessPoint">The access point that a client sent it to, if it did.</param>
internal readonly record struct WifiHeader(int Type, int Subtype, MacAddress Sender, MacAddress? AccessPoint) {
    public const int Management = 0;
    public const int Control = 1;
    private const int Data = 2;
    private const int Extension = 3;

    private const int ReceiverAt = 4;
    private const int SenderAt = 10;
    private const int Needed = 16;

    public static FrameSender Read(ReadOnlySpan<byte> bytes, out WifiHeader header) {
        header = default;
        if (bytes.Length < 10 || (bytes[0] & 0b11) != 0) {
            return FrameSender.Damaged;
        }

        int type = (bytes[0] >> 2) & 0b11;
        int subtype = bytes[0] >> 4;
        if (type == Control && subtype is 12 or 13) { // "Clear to send" and "acknowledged".
            return FrameSender.Unnamed;
        }

        if (type == Extension || (type == Control && subtype is not (2 or 4 or 5 or 8 or 9 or 10 or 11 or 14 or 15))) {
            return FrameSender.Unsupported;
        }

        if (bytes.Length < Needed) {
            return FrameSender.Damaged;
        }

        Span<byte> sender = stackalloc byte[6];
        bytes.Slice(SenderAt, 6).CopyTo(sender);
        if (type == Control) {
            sender[0] &= 0xFE; // Newer devices use this bit to announce their bandwidth. It isn't part of the address.
        }

        if ((sender[0] & 1) != 0 || sender.IndexOfAnyExcept((byte)0) < 0) {
            return FrameSender.Damaged;
        }

        bool isToAccessPoint = type == Data && (bytes[1] & 0b11) == 0b01;
        header = new WifiHeader(
            type, subtype, MacAddress.FromBytes(sender), isToAccessPoint ? MacAddress.FromBytes(bytes.Slice(ReceiverAt, 6)) : null);
        return FrameSender.Known;
    }
}

/// <summary>The readable part of a Wi-Fi frame.</summary>
/// <param name="AccessPoint">The access point that a client sent it to, if it did.</param>
/// <param name="NetworkName">The network it announces or asks for. Empty when it is hidden, null when there is none.</param>
internal sealed record WifiFrame(string Kind, MacAddress Sender, MacAddress? AccessPoint, string? NetworkName, int? Channel) {
    private const int ManagementHeader = 24;

    private const int NameElement = 0;
    private const int ChannelElement = 3;

    private static readonly Dictionary<int, string> ManagementKinds = new() {
        [0] = "association_request",
        [1] = "association_response",
        [2] = "reassociation_request",
        [3] = "reassociation_response",
        [4] = "probe_request",
        [5] = "probe_response",
        [8] = "beacon",
        [10] = "disassociation",
        [11] = "authentication",
        [12] = "deauthentication",
        [13] = "action",
    };

    public static FrameSender Read(ReadOnlySpan<byte> bytes, out WifiFrame? frame) {
        frame = null;
        FrameSender sender = WifiHeader.Read(bytes, out WifiHeader header);
        if (sender != FrameSender.Known) {
            return sender;
        }

        bool isManagement = header.Type == WifiHeader.Management;
        (string? name, int? channel) = isManagement ? Elements(bytes, header.Subtype) : (null, null);
        string kind = isManagement ? ManagementKinds.GetValueOrDefault(header.Subtype, "management")
            : header.Type == WifiHeader.Control ? "control" : "data";
        frame = new WifiFrame(kind, header.Sender, header.AccessPoint, name, channel);
        return FrameSender.Known;
    }

    private static (string? Name, int? Channel) Elements(ReadOnlySpan<byte> bytes, int subtype) {
        int fixedLength = subtype switch { 4 => 0, 5 or 8 => 12, _ => -1 };
        int at = ManagementHeader + fixedLength + ((bytes[1] & 0x80) != 0 ? 4 : 0); // The bit announces one more field.
        string? name = null;
        int? channel = null;
        while (fixedLength >= 0 && at + 2 <= bytes.Length && at + 2 + bytes[at + 1] <= bytes.Length) {
            ReadOnlySpan<byte> value = bytes.Slice(at + 2, bytes[at + 1]);
            if (bytes[at] == NameElement) {
                name ??= Encoding.UTF8.GetString(value);
            } else if (bytes[at] == ChannelElement && value.Length == 1 && value[0] > 0 && subtype != 4) {
                channel ??= value[0];
            }

            at += 2 + value.Length;
        }

        return (name, channel);
    }
}
