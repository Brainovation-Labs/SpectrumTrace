using System.Buffers.Binary;
using System.Globalization;

namespace SpectrumTrace.Importers;

/// <summary>A packet as it was captured, with everything the file says around it.</summary>
/// <param name="LinkType">Which header the data starts with.</param>
internal readonly record struct CapturedPacket(int LinkType, SourceTime Time, ReadOnlyMemory<byte> Data, PacketPosition? Position = null);

/// <summary>Where the receiver was.</summary>
internal readonly record struct PacketPosition(double? Latitude, double? Longitude, double? Altitude) {
    /// <summary>Position numbers are stored as positive ones, with an offset. Anything above this is invalid.</summary>
    private const uint Maximum = 3_600_000_000;

    private const long Offset = 1_800_000_000;

    public static double? Degrees(uint value) => value > Maximum ? null : (value - Offset) / 1e7;

    public static double? Meters(uint value) => value > Maximum ? null : (value - Offset) / 1e4;
}

/// <summary>Takes the packets out of one kind of file.</summary>
internal interface IPacketSource {
    /// <param name="notes">Counts what couldn't be read.</param>
    IEnumerable<CapturedPacket> Read(Stream content, Dictionary<string, long> notes);
}

/// <summary>Shared by the readers of binary files, which may break off anywhere when a computer was switched off.</summary>
internal static class BinaryStreamExtensions {
    /// <summary>More than any program captures of one packet, or puts in one block.</summary>
    public const uint MaximumLength = 1 << 24;

    /// <returns>Null at the end of the file. When only part of the bytes was there, that is noted.</returns>
    public static byte[]? TryRead(this Stream content, int length, Dictionary<string, long> notes, bool isInside = true) {
        byte[] bytes = new byte[length];
        int read = content.ReadAtLeast(bytes, length, throwOnEndOfStream: false);
        if (read == length) {
            return bytes;
        }

        if (read > 0 || isInside) {
            notes.Count("cut_off_end");
        }

        return null;
    }
}

/// <summary>The classic format of tcpdump, which airodump-ng writes too.</summary>
internal sealed class PcapSource : IPacketSource {
    private const uint Microseconds = 0xA1B2C3D4;
    private const uint Nanoseconds = 0xA1B23C4D;

    public static bool Recognizes(ReadOnlySpan<byte> start) => start.Length >= 24
        && (IsLittleEndian(start) || BinaryPrimitives.ReadUInt32BigEndian(start) is Microseconds or Nanoseconds);

    public static bool IsLittleEndian(ReadOnlySpan<byte> start) => BinaryPrimitives.ReadUInt32LittleEndian(start) is Microseconds or Nanoseconds;

    public IEnumerable<CapturedPacket> Read(Stream content, Dictionary<string, long> notes) {
        if (content.TryRead(24, notes) is not { } header) {
            yield break;
        }

        bool isLittle = IsLittleEndian(header);
        int perMillisecond = UInt(header, 0) == Nanoseconds ? 1_000_000 : 1_000;
        int linkType = (int)(UInt(header, 20) & 0xFFFF);
        while (content.TryRead(16, notes, isInside: false) is { } packet) {
            uint length = UInt(packet, 8);
            if (length > BinaryStreamExtensions.MaximumLength) {
                throw new InvalidDataException("A packet is impossibly long.");
            }

            if (content.TryRead((int)length, notes) is not { } data) {
                yield break;
            }

            yield return new CapturedPacket(linkType, SourceTime.FromUnixMilliseconds((UInt(packet, 0) * 1000L) + (UInt(packet, 4) / perMillisecond)), data);
        }

        uint UInt(byte[] bytes, int at) =>
            isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));
    }
}

/// <summary>
/// The newer format of Wireshark, made of blocks. Kismet adds the position of the receiver to its packets.
/// </summary>
internal sealed class PcapNgSource : IPacketSource {
    private const uint SectionHeader = 0x0A0D0D0A;
    private const uint InterfaceDescription = 1;
    private const uint ObsoletePacket = 2;
    private const uint SimplePacket = 3;
    private const uint EnhancedPacket = 6;
    private const uint ByteOrderMagic = 0x1A2B3C4D;

    private const int OptionTimeResolution = 9;
    private const int OptionTimeOffset = 14;
    private const int OptionCustomBinary = 2989;
    private const uint KismetNumber = 55922;

    public static bool Recognizes(ReadOnlySpan<byte> start) => start.Length >= 12
        && BinaryPrimitives.ReadUInt32LittleEndian(start) == SectionHeader
        && (BinaryPrimitives.ReadUInt32LittleEndian(start[8..]) == ByteOrderMagic || BinaryPrimitives.ReadUInt32BigEndian(start[8..]) == ByteOrderMagic);

    public IEnumerable<CapturedPacket> Read(Stream content, Dictionary<string, long> notes) {
        List<Interface> interfaces = [];
        ByteOrder order = new(true);
        while (content.TryRead(8, notes, isInside: false) is { } header) {
            byte[] start = [];
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) == SectionHeader) {
                // A section has its own byte order, which has to be known before its length can be read.
                if (content.TryRead(4, notes) is not { } magic) {
                    yield break;
                }

                start = magic;
                order = new ByteOrder(BinaryPrimitives.ReadUInt32LittleEndian(magic) == ByteOrderMagic);
                if (order.UInt(magic, 0) != ByteOrderMagic) {
                    throw new InvalidDataException("A section of the file has no valid start.");
                }

                interfaces.Clear();
            }

            uint type = order.UInt(header, 0);
            uint length = order.UInt(header, 4);
            if (length < 12 + start.Length || length % 4 != 0 || length > BinaryStreamExtensions.MaximumLength) {
                throw new InvalidDataException("A block has an impossible length.");
            }

            // The length is repeated after the block's contents.
            if (content.TryRead((int)length - 8 - start.Length, notes) is not { } rest) {
                yield break;
            }

            ReadOnlyMemory<byte> body = rest.AsMemory(0, rest.Length - 4);
            if (type == InterfaceDescription) {
                interfaces.Add(Interface.Read(body.Span, order));
            } else if (type == ObsoletePacket) {
                notes.Count("unsupported_packets");
            } else if (type == SimplePacket) {
                if (interfaces.Count == 0 || body.Length < 4) {
                    throw new InvalidDataException("A packet belongs to no interface.");
                }

                int captured = (int)Math.Min(order.UInt(body.Span, 0), (uint)body.Length - 4);
                yield return new CapturedPacket(interfaces[0].LinkType, new SourceTime(null, null, TimeIssue.Missing), body.Slice(4, captured));
            } else if (type == EnhancedPacket) {
                yield return ReadPacket(body, interfaces, order);
            }
        }
    }

    private static CapturedPacket ReadPacket(ReadOnlyMemory<byte> body, List<Interface> interfaces, ByteOrder order) {
        if (body.Length < 20) {
            throw new InvalidDataException("A packet is too short.");
        }

        uint number = order.UInt(body.Span, 0);
        uint captured = order.UInt(body.Span, 12);
        if (number >= interfaces.Count || captured > body.Length - 20) {
            throw new InvalidDataException("A packet belongs to no interface or is longer than its block.");
        }

        Interface source = interfaces[(int)number];
        ulong time = ((ulong)order.UInt(body.Span, 4) << 32) | order.UInt(body.Span, 8);
        PacketPosition? position = null;
        int options = 20 + (((int)captured + 3) & ~3);
        if (options < body.Length) {
            foreach ((int code, Range value) in Options(body.Span[options..], order)) {
                if (code == OptionCustomBinary) {
                    position ??= KismetPosition(body.Span[options..][value], order);
                }
            }
        }

        return new CapturedPacket(source.LinkType, source.Time(time), body.Slice(20, (int)captured), position);
    }

    private static List<(int Code, Range Value)> Options(ReadOnlySpan<byte> bytes, ByteOrder order) {
        List<(int, Range)> options = [];
        int at = 0;
        while (at + 4 <= bytes.Length) {
            int code = order.UShort(bytes, at);
            int length = order.UShort(bytes, at + 2);
            at += 4;
            if (code == 0 || at + length > bytes.Length) {
                break;
            }

            options.Add((code, at..(at + length)));
            at += (length + 3) & ~3;
        }

        return options;
    }

    /// <summary>
    /// Kismet's own option: its number, then a header with a bit for each field that follows. The longitude comes first.
    /// </summary>
    private static PacketPosition? KismetPosition(ReadOnlySpan<byte> value, ByteOrder order) {
        const int FirstField = 1; // Longitude, latitude and altitude have the bits 1, 2 and 3.
        if (value.Length < 12 || order.UInt(value, 0) != KismetNumber || value[4] != 0x47 || value[5] != 1) {
            return null;
        }

        uint present = order.UInt(value, 8);
        if ((present & 1) != 0) {
            return null; // No field with this bit is described, so the others can't be found.
        }

        uint?[] values = new uint?[3];
        int at = 12;
        for (int i = 0; i < values.Length; i++) {
            if ((present & (1u << (FirstField + i))) == 0) {
                continue;
            }

            if (at + 4 > value.Length) {
                return null;
            }

            values[i] = order.UInt(value, at);
            at += 4;
        }

        return values is [{ } longitude, { } latitude, var altitude]
            ? new PacketPosition(PacketPosition.Degrees(latitude), PacketPosition.Degrees(longitude), altitude is { } z ? PacketPosition.Meters(z) : null)
            : null;
    }

    private readonly record struct ByteOrder(bool IsLittle) {
        public uint UInt(ReadOnlySpan<byte> bytes, int at) =>
            IsLittle ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]) : BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);

        public ushort UShort(ReadOnlySpan<byte> bytes, int at) =>
            IsLittle ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]) : BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);

        public long Long(ReadOnlySpan<byte> bytes) =>
            IsLittle ? BinaryPrimitives.ReadInt64LittleEndian(bytes) : BinaryPrimitives.ReadInt64BigEndian(bytes);
    }

    /// <param name="Resolution">Time units per second.</param>
    /// <param name="Offset">Seconds to add to every time.</param>
    private sealed record Interface(int LinkType, UInt128 Resolution, long Offset) {
        public static Interface Read(ReadOnlySpan<byte> body, ByteOrder order) {
            if (body.Length < 8) {
                throw new InvalidDataException("An interface is described incompletely.");
            }

            UInt128 resolution = 1_000_000;
            long offset = 0;
            foreach ((int code, Range range) in Options(body[8..], order)) {
                ReadOnlySpan<byte> value = body[8..][range];
                if (code == OptionTimeResolution && value.Length >= 1) {
                    // A power of 2 if the highest bit is set, otherwise of 10. Nothing sensible is finer than 64 bits.
                    int exponent = value[0] & 0x7F;
                    if (exponent > ((value[0] & 0x80) != 0 ? 64 : 19)) {
                        throw new InvalidDataException("The times of an interface have an impossible unit.");
                    }

                    resolution = 1;
                    for (int i = 0; i < exponent; i++) {
                        resolution *= (value[0] & 0x80) != 0 ? 2u : 10u;
                    }
                } else if (code == OptionTimeOffset && value.Length >= 8) {
                    offset = order.Long(value);
                }
            }

            return new Interface(order.UShort(body, 0), resolution, offset);
        }

        public SourceTime Time(ulong units) {
            Int128 milliseconds = (Int128)((UInt128)units * 1000 / Resolution) + ((Int128)Offset * 1000);
            return milliseconds > long.MaxValue || milliseconds < long.MinValue
                ? new SourceTime(null, units.ToString(CultureInfo.InvariantCulture), TimeIssue.Unreadable)
                : SourceTime.FromUnixMilliseconds((long)milliseconds);
        }
    }
}
