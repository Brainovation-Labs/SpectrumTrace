using System.Buffers.Binary;
using System.Globalization;

namespace SpectrumTrace.Importers;

/// <summary>
/// Makes sure that somebody said which time zone a file's local times are in, and that it isn't plainly wrong.
/// airodump-ng writes a packet capture beside its other files, and that one has UTC times.
/// </summary>
internal static class LocalClock {
    /// <summary>The two files' first times are never quite the same moment.</summary>
    private const int ToleranceSeconds = 60;

    /// <summary>Every offset in use since 1990 is a multiple of this.</summary>
    private const int StepSeconds = 15 * 60;

    private const int LongestOffsetSeconds = 15 * 60 * 60;

    /// <summary>The endings that airodump-ng and Kismet put after the name of a session. Longer ones come first.</summary>
    private static readonly string[] Suffixes = [".kismet.netxml", ".kismet.csv", ".log.csv", ".netxml", ".csv"];

    /// <param name="first">The file's earliest time as written.</param>
    /// <returns>What the packet capture shows, for <see cref="ICaptureReader.DescribeSession"/>.</returns>
    /// <exception cref="ImportFormatException">The time zone is missing or contradicts the packet capture.</exception>
    public static IReadOnlyDictionary<string, string> Check(string path, DateTime? first, TimeZoneInfo? zone) {
        TimeSpan? measured = first is { } wall && FirstPacket(path) is { } seconds ? Offset(wall, seconds) : null;
        if (zone is null) {
            throw new ImportFormatException("The file's times are local, and it doesn't say where. Choose the time zone that the capturing computer was set to."
                + (measured is { } hint ? $" The packet capture beside it shows that its clock was at {Describe(hint)}." : string.Empty));
        }

        if (measured is not { } offset) {
            return new Dictionary<string, string>();
        }

        bool agrees = zone.IsAmbiguousTime(first!.Value)
            ? zone.GetAmbiguousTimeOffsets(first.Value).Contains(offset)
            : zone.GetUtcOffset(first.Value) == offset;
        return agrees
            ? new Dictionary<string, string> { ["measured_offset"] = Describe(offset) }
            : throw new ImportFormatException(
                $"The time zone {zone.Id} can't be right. The packet capture beside the file shows that its clock was at {Describe(offset)}.");
    }

    private static TimeSpan? Offset(DateTime wall, long unixSeconds) {
        double difference = (wall - DateTime.UnixEpoch).TotalSeconds - unixSeconds;
        double offset = Math.Round(difference / StepSeconds) * StepSeconds;
        return Math.Abs(offset) <= LongestOffsetSeconds && Math.Abs(difference - offset) <= ToleranceSeconds ? TimeSpan.FromSeconds(offset) : null;
    }

    /// <summary>When the first packet of the capture beside a file was recorded, in UTC.</summary>
    private static long? FirstPacket(string path) {
        string name = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path;
        if (Suffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)) is not { } suffix) {
            return null;
        }

        string capture = name[..^suffix.Length] + ".cap";
        if (!File.Exists(capture)) {
            return null;
        }

        using FileStream file = File.OpenRead(capture);
        byte[] start = new byte[28];
        return file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !PcapSource.Recognizes(start) ? null
            : PcapSource.IsLittleEndian(start) ? BinaryPrimitives.ReadUInt32LittleEndian(start.AsSpan(24))
            : BinaryPrimitives.ReadUInt32BigEndian(start.AsSpan(24));
    }

    private static string Describe(TimeSpan offset) =>
        string.Create(CultureInfo.InvariantCulture, $"UTC{(offset < TimeSpan.Zero ? '-' : '+')}{offset:hh\\:mm}");
}
