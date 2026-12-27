using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>One packet with a position, reduced to what an observation needs.</summary>
internal readonly record struct Packet(
    long RowId, Instant At, string Phy, string Address, string DataSource, double Latitude, double Longitude,
    double? Altitude, int? Signal, int? FrequencyMhz, int? Channel, PositionSubject PositionOf);

/// <summary>
/// Consecutive packets of one device from one receiver that become a single observation: the first packet's time,
/// the mean position, and both the strongest and the mean signal.
/// </summary>
internal sealed class PacketGroup(Packet first) {
    /// <summary>
    /// A group also ends after this long. Without the limit, a device heard again an hour later would be placed
    /// halfway between two spots where it never was.
    /// </summary>
    private const long MaximumSpanMilliseconds = 10_000;

    private readonly List<Packet> _packets = [first];

    public int Count => _packets.Count;

    public long FirstRowId => first.RowId;

    public bool Accepts(Packet packet) =>
        Math.Abs(packet.At.UnixMilliseconds - first.At.UnixMilliseconds) <= MaximumSpanMilliseconds
        && Math.Abs(packet.Longitude - first.Longitude) < 180; // Positions on both sides of the date line have no useful mean.

    public void Add(Packet packet) => _packets.Add(packet);

    public SourceRecord ToRecord(int reduction) {
        List<Dbm> signals = [];
        foreach (Packet packet in _packets) {
            if (packet.Signal is { } raw && Dbm.TryCreate(raw, out Dbm signal)) {
                signals.Add(signal);
            }
        }

        double[] altitudes = [.. _packets.Where(p => p.Altitude is not null).Select(p => p.Altitude!.Value)];
        return new SourceRecord {
            Key = $"G{reduction}:{first.RowId}",
            Kind = ObservationKind.Windowed,
            RadioType = first.Phy,
            Identifier = first.Address,
            Session = first.DataSource,
            ObservedAt = first.At,
            WindowEnd = _packets.Max(p => p.At),
            Latitude = _packets.Average(p => p.Latitude),
            Longitude = _packets.Average(p => p.Longitude),
            AltitudeMeters = altitudes.Length == 0 ? null : altitudes.Average(),
            Signal = signals.Count == 0 ? null : signals.Max(s => s.Value),
            SignalMean = signals.Count == 0 ? null : Dbm.MeanDbm(signals),
            FrequencyMhz = first.FrequencyMhz,
            Channel = first.Channel,
            PositionOf = first.PositionOf,
            PacketCount = _packets.Count,
        };
    }
}
