using System.Buffers.Binary;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

public sealed class PacketTests : IDisposable {
    private const int Plain = 105;
    private const int Radiotap = 127;
    private const int Ppi = 192;

    private static readonly byte[] Everyone = [255, 255, 255, 255, 255, 255];
    private static readonly byte[] AccessPoint = [2, 0, 0, 0, 0, 0x0A];
    private static readonly byte[] Client = [2, 0, 0, 0, 0, 0x0B];

    private static readonly byte[] Beacon =
        [0x80, 0, 0, 0, .. Everyone, .. AccessPoint, .. AccessPoint, 0, 0, .. new byte[12], 0, 4, .. "Home"u8, 3, 1, 6];

    private static readonly byte[] Probe = [0x40, 0, 0, 0, .. Everyone, .. Client, .. Everyone, 0, 0, 0, 4, .. "Work"u8];

    private static readonly byte[] ToAccessPoint = [0x08, 1, 0, 0, .. AccessPoint, .. Client, .. Everyone, 0, 0];

    private static readonly byte[] Acknowledgement = [0xD4, 0, 0, 0, .. AccessPoint];

    /// <summary>Flags, rate, channel, signal and noise. The channel has to start at an even place.</summary>
    private static readonly byte[] RadiotapHeader = [0, 0, 16, 0, 0b0110_1110, 0, 0, 0, 0, 2, 0x85, 0x09, 0, 0, 0xC3, 0xA1];

    private readonly TestFolder _folder = new();

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Frames_are_credited_to_the_radio_that_sent_them(bool isLittle, bool isNano) {
        (string format, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) =
            TestFolder.Read(_folder.Bytes(Pcap(Plain, isLittle, isNano, Beacon, Probe, ToAccessPoint, Acknowledgement)));

        Assert.Equal("pcap", format);
        Assert.Equal(["P1", "P2", "P3"], records.Select(r => r.Key));
        Assert.Equal(["02:00:00:00:00:0a", "02:00:00:00:00:0b", "02:00:00:00:00:0b"], records.Select(r => r.Identifier));
        Assert.All(records, r => Assert.Equal(new Instant(1_770_000_000_123), r.ObservedAt));
        Assert.Equal((6, null), (records[0].Channel, records[0].Signal));
        Assert.Contains(new SourceField("name", "Home"), records[0].Fields);
        Assert.Contains(new SourceField("frame", "beacon"), records[0].Fields);
        Assert.Contains(new SourceField("probed_ssid", "Work"), records[1].Fields);
        Assert.Contains(new SourceField("associated_bssid", "02:00:00:00:00:0a"), records[2].Fields);
        Assert.Equal(new Dictionary<string, long> { ["frames_without_sender"] = 1 }, notes);
    }

    [Fact]
    public void The_radiotap_header_gives_signal_and_channel() {
        byte[] damaged = [.. RadiotapHeader];
        damaged[8] = 0x40;
        byte[] tooLong = [.. RadiotapHeader];
        tooLong[2] = 255;

        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Bytes(
            Pcap(Radiotap, true, false, [.. RadiotapHeader, .. Beacon], [.. damaged, .. Beacon], [.. tooLong, .. Beacon])));

        SourceRecord record = Assert.Single(records);
        Assert.Equal((-61, 2437, 6), (record.Signal, record.FrequencyMhz, record.Channel));
        Assert.Contains(new SourceField("noise", "-95"), record.Fields);
        Assert.Equal(2, notes["damaged_frames"]);
    }

    [Fact]
    public void The_ppi_header_gives_the_position_too() {
        byte[] header = Convert.FromHexString("0000380069000000020014000000000000000000000000006c0900000000c9a632751400020014000e000000159fa57240122b5050a65c6b");

        SourceRecord record = Assert.Single(TestFolder.Read(_folder.Bytes(Pcap(Ppi, true, false, [.. header, .. Beacon]))).Records);

        Assert.Equal((-55, 2412), (record.Signal, record.FrequencyMhz));
        Assert.Equal(12.3456789, record.Latitude!.Value, 7);
        Assert.Equal(-45.5, record.Longitude!.Value, 7);
        Assert.Equal(123.4, record.AltitudeMeters!.Value, 4);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_pcapng_file_has_its_own_units_of_time_and_kismets_positions(bool isLittle) {
        // The interface counts in nanoseconds, from an hour later than usual.
        byte[] options = [.. Short(9, isLittle), .. Short(1, isLittle), 9, 0, 0, 0, .. Short(14, isLittle), .. Short(8, isLittle), .. Long(3600, isLittle)];
        byte[] position =
        [
            .. Int(55922, isLittle), 0x47, 1, .. Short(12, isLittle), .. Int(0xE, isLittle),
            .. Int(1_345_000_000, isLittle), .. Int(1_923_456_789, isLittle), .. Int(1_801_234_000, isLittle),
        ];
        ulong time = 1_769_996_400_123_456_789;
        byte[] packet = Pad([.. Int(0, isLittle), .. Int((uint)(time >> 32), isLittle), .. Int((uint)time, isLittle),
            .. Int((uint)Probe.Length, isLittle), .. Int((uint)Probe.Length, isLittle), .. Probe]);
        byte[] file =
        [
            .. Block(0x0A0D0D0A, isLittle, [.. Int(0x1A2B3C4D, isLittle), .. Short(1, isLittle), .. Short(0, isLittle), .. Long(-1, isLittle)]),
            .. Block(1, isLittle, [.. Short(Plain, isLittle), 0, 0, .. Int(0, isLittle), .. options]),
            .. Block(0x99, isLittle, [1, 2, 3, 4]),
            .. Block(6, isLittle, [.. packet, .. Short(2989, isLittle), .. Short(position.Length, isLittle), .. position, 0, 0, 0, 0]),
            .. Block(3, isLittle, Pad([.. Int((uint)Beacon.Length, isLittle), .. Beacon])),
        ];

        (string format, List<SourceRecord> records, _) = TestFolder.Read(_folder.Bytes(file));

        Assert.Equal("pcapng", format);
        Assert.Equal(new Instant(1_770_000_000_123), records[0].ObservedAt);
        Assert.Equal(12.3456789, records[0].Latitude!.Value, 7);
        Assert.Equal(-45.5, records[0].Longitude!.Value, 7);
        Assert.Equal(123.4, records[0].AltitudeMeters!.Value, 4);
        Assert.Equal(TimeIssue.Missing, records[1].TimeIssue); // Simple packets have no time.
        Assert.Contains(new SourceField("name", "Home"), records[1].Fields);
    }

    [Fact]
    public void A_file_that_breaks_off_keeps_what_was_complete() {
        byte[] whole = Pcap(Plain, true, false, Beacon, Probe);

        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Bytes(whole[..^3]));

        Assert.Single(records);
        Assert.Equal(1, notes["cut_off_end"]);
    }

    [Fact]
    public void Impossible_lengths_are_refused_and_other_networks_counted() {
        byte[] file = Pcap(Plain, true, false, Beacon);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(32), uint.MaxValue);
        Assert.Throws<ImportFormatException>(() => TestFolder.Read(_folder.Bytes(file)));

        (_, List<SourceRecord> records, IReadOnlyDictionary<string, long> notes) = TestFolder.Read(_folder.Bytes(Pcap(1, true, false, Beacon)));
        Assert.Empty(records);
        Assert.Equal(1, notes["unsupported_packets"]);
    }

    [Fact]
    public void Random_bytes_never_break_a_reader() {
        Random random = new(1);
        for (int i = 0; i < 2000; i++) {
            byte[] packet = [.. i % 2 == 0 ? RadiotapHeader : [], .. Beacon];
            for (int change = 0; change < 4; change++) {
                packet[random.Next(packet.Length)] = (byte)random.Next(256);
            }

            foreach (int linkType in new[] { Plain, Radiotap, Ppi }) {
                TestFolder.Read(_folder.Named("random", Pcap(linkType, true, false, packet[..random.Next(packet.Length)])));
            }
        }
    }

    public void Dispose() => _folder.Dispose();

    private static byte[] Pcap(int linkType, bool isLittle, bool isNano, params byte[][] packets) =>
    [
        .. Int(isNano ? 0xA1B23C4D : 0xA1B2C3D4, isLittle), .. Short(2, isLittle), .. Short(4, isLittle), .. new byte[8],
        .. Int(65535, isLittle), .. Int((uint)linkType, isLittle),
        .. packets.SelectMany(p => (byte[])
        [
            .. Int(1_770_000_000, isLittle), .. Int(isNano ? 123_999_999u : 123_999, isLittle),
            .. Int((uint)p.Length, isLittle), .. Int((uint)p.Length, isLittle), .. p,
        ]),
    ];

    private static byte[] Block(uint type, bool isLittle, byte[] body) {
        byte[] length = Int((uint)body.Length + 12, isLittle);
        return [.. Int(type, isLittle), .. length, .. body, .. length];
    }

    private static byte[] Pad(byte[] bytes) => [.. bytes, .. new byte[(4 - (bytes.Length % 4)) % 4]];

    private static byte[] Short(int value, bool isLittle) => Ordered(BitConverter.GetBytes((ushort)value), isLittle);

    private static byte[] Int(uint value, bool isLittle) => Ordered(BitConverter.GetBytes(value), isLittle);

    private static byte[] Long(long value, bool isLittle) => Ordered(BitConverter.GetBytes(value), isLittle);

    private static byte[] Ordered(byte[] bytes, bool isLittle) => BitConverter.IsLittleEndian == isLittle ? bytes : [.. bytes.Reverse()];
}
