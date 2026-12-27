using System.Buffers.Binary;

namespace SpectrumTrace.Importers;

/// <summary>What the receiver measured while it heard a packet.</summary>
internal readonly record struct Reception(
    int? Signal = null, int? Noise = null, int? FrequencyMhz = null, bool HasChecksum = false, bool IsDamaged = false, PacketPosition? Position = null);

/// <summary>Reads the header that a receiver puts before a Wi-Fi frame.</summary>
internal abstract class LinkLayer {
    private static readonly Dictionary<int, LinkLayer> Known = new() {
        [105] = new PlainLayer(),
        [127] = new RadiotapLayer(),
        [192] = new PpiLayer(),
    };

    /// <returns>Null when packets of this type aren't Wi-Fi frames, or their header isn't supported.</returns>
    public static LinkLayer? Find(int linkType) => Known.GetValueOrDefault(linkType);

    /// <returns>Where the frame begins, or null when the header is damaged.</returns>
    public abstract int? Read(ReadOnlySpan<byte> packet, out Reception reception);

    /// <summary>No header at all, which is how airodump-ng writes its captures.</summary>
    private sealed class PlainLayer : LinkLayer {
        public override int? Read(ReadOnlySpan<byte> packet, out Reception reception) {
            reception = default;
            return 0;
        }
    }

    /// <summary>
    /// The header that most systems use. A bit tells for each field whether it is there. The fields follow in the order
    /// of their bits, each at a multiple of its own size.
    /// </summary>
    private sealed class RadiotapLayer : LinkLayer {
        private const int Flags = 1;
        private const int Channel = 3;
        private const int Hopping = 4;
        private const int Signal = 5;
        private const int Noise = 6;
        private const int LastField = Noise;
        private const uint MoreFollows = 0x8000_0000;

        private const int ChecksumFlag = 0x10;
        private const int DamagedFlag = 0x40;

        private static readonly (int Size, int Alignment)[] Fields = [(8, 8), (1, 1), (1, 1), (4, 2), (0, 1), (1, 1), (1, 1)];

        public override int? Read(ReadOnlySpan<byte> packet, out Reception reception) {
            reception = default;
            if (packet.Length < 8 || packet[0] != 0) {
                return null;
            }

            int length = BinaryPrimitives.ReadUInt16LittleEndian(packet[2..]);
            if (length < 8 || length > packet.Length) {
                return null;
            }

            ReadOnlySpan<byte> header = packet[..length];
            uint present = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            int at = 8;
            for (uint more = present; (more & MoreFollows) != 0; at += 4) {
                if (at + 4 > length) {
                    return null;
                }

                more = BinaryPrimitives.ReadUInt32LittleEndian(header[at..]);
            }

            for (int field = 0; field <= LastField; field++) {
                if ((present & (1u << field)) == 0) {
                    continue;
                }

                if (field == Hopping) {
                    break; // Only radios of the 1990s have this field, and descriptions disagree about where it starts.
                }

                (int size, int alignment) = Fields[field];
                at = (at + alignment - 1) / alignment * alignment;
                if (at + size > length) {
                    return null;
                }

                reception = field switch {
                    Flags => reception with { HasChecksum = (header[at] & ChecksumFlag) != 0, IsDamaged = (header[at] & DamagedFlag) != 0 },
                    Channel => reception with { FrequencyMhz = BinaryPrimitives.ReadUInt16LittleEndian(header[at..]) },
                    Signal => reception with { Signal = (sbyte)header[at] },
                    Noise => reception with { Noise = (sbyte)header[at] },
                    _ => reception,
                };
                at += size;
            }

            return length;
        }
    }

    /// <summary>The header of older versions of Kismet. It holds a list of fields, and one of them can be the position.</summary>
    private sealed class PpiLayer : LinkLayer {
        private const int CommonField = 2;
        private const int CommonLength = 20;
        private const int GpsField = 30002;

        public override int? Read(ReadOnlySpan<byte> packet, out Reception reception) {
            reception = default;
            if (packet.Length < 8 || packet[0] != 0) {
                return null;
            }

            int length = BinaryPrimitives.ReadUInt16LittleEndian(packet[2..]);
            if (length < 8 || length > packet.Length || Find(BinaryPrimitives.ReadInt32LittleEndian(packet[4..])) is not { } inner || inner is PpiLayer) {
                return null;
            }

            bool isAligned = (packet[1] & 1) != 0;
            PacketPosition? position = null;
            Reception common = default;
            int at = 8;
            while (at + 4 <= length) {
                int type = BinaryPrimitives.ReadUInt16LittleEndian(packet[at..]);
                int size = BinaryPrimitives.ReadUInt16LittleEndian(packet[(at + 2)..]);
                at += 4;
                if (at + size > length) {
                    return null;
                }

                ReadOnlySpan<byte> field = packet.Slice(at, size);
                if (type == CommonField && size >= CommonLength) {
                    common = ReadCommon(field);
                } else if (type == GpsField) {
                    position = ReadPosition(field);
                }

                at += isAligned ? (size + 3) & ~3 : size;
            }

            if (inner.Read(packet[length..], out Reception own) is not { } start) {
                return null;
            }

            reception = common with {
                Signal = common.Signal ?? own.Signal,
                Noise = common.Noise ?? own.Noise,
                FrequencyMhz = common.FrequencyMhz ?? own.FrequencyMhz,
                HasChecksum = common.HasChecksum || own.HasChecksum,
                IsDamaged = common.IsDamaged || own.IsDamaged,
                Position = position,
            };
            return length + start;
        }

        private static Reception ReadCommon(ReadOnlySpan<byte> field) {
            int frequency = BinaryPrimitives.ReadUInt16LittleEndian(field[12..]);
            return new Reception((sbyte)field[18], (sbyte)field[19], frequency > 0 ? frequency : null);
        }

        private static PacketPosition? ReadPosition(ReadOnlySpan<byte> field) {
            if (field.Length < 8) {
                return null;
            }

            uint present = BinaryPrimitives.ReadUInt32LittleEndian(field[4..]);
            uint?[] values = new uint?[4]; // Flags, latitude, longitude, altitude.
            int at = 8;
            for (int i = 0; i < values.Length; i++) {
                if ((present & (1u << i)) == 0) {
                    continue;
                }

                if (at + 4 > field.Length) {
                    return null;
                }

                values[i] = BinaryPrimitives.ReadUInt32LittleEndian(field[at..]);
                at += 4;
            }

            return values is [_, { } latitude, { } longitude, var altitude]
                ? new PacketPosition(PacketPosition.Degrees(latitude), PacketPosition.Degrees(longitude), altitude is { } z ? PacketPosition.Meters(z) : null)
                : null;
        }
    }
}
