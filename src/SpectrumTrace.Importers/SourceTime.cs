using System.Globalization;
using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers;

/// <summary>When something was observed, or why that can't be said. All readers of local times judge them here.</summary>
/// <param name="Wall">The time on the clock, when the text states no offset.</param>
internal readonly partial record struct SourceTime(
    Instant? At, string? Written, TimeIssue? Issue = null, ClockShift? Shift = null, DateTime? Wall = null) {
    /// <summary>1990-01-01, which is before every program whose files we read.</summary>
    private const long Earliest = 631_152_000_000;

    /// <summary>The last moment that .NET's calendar can show.</summary>
    private const long Latest = 253_402_300_799_999;

    /// <summary>Longer than any change of the clocks, and shorter than the time between two of them.</summary>
    private static readonly TimeSpan BeforeGap = TimeSpan.FromHours(3);

    public static SourceTime FromUnixMilliseconds(long value, string? written = null) {
        string text = written ?? value.ToString(CultureInfo.InvariantCulture);
        return value < Earliest ? new(null, text, TimeIssue.Placeholder)
            : value > Latest ? new(null, text, TimeIssue.Unreadable)
            : new(new Instant(value), text);
    }

    /// <summary>Reads times like <c>2026-06-27T01:05:33-0600</c> and <c>2026-06-27 01:05:33</c>, and nothing looser.</summary>
    /// <param name="zone">Where the clock was, for a text without an offset.</param>
    public static SourceTime FromIso(string? text, TimeZoneInfo? zone) {
        if (string.IsNullOrWhiteSpace(text)) {
            return new(null, text, TimeIssue.Missing);
        }

        // Nearly every time in a large file has this form, which needs no closer look.
        if (DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime plain)) {
            return FromLocal(plain, zone, text);
        }

        Match match = Iso().Match(text.Trim());
        if (!match.Success) {
            return new(null, text, TimeIssue.Unreadable);
        }

        string wall = match.Groups["wall"].Value.Replace('T', ' ');
        if (wall.StartsWith("1900-01-00", StringComparison.Ordinal) || wall.StartsWith("0000-", StringComparison.Ordinal)) {
            return new(null, text, TimeIssue.Placeholder);
        }

        if (!DateTime.TryParseExact(wall, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time)) {
            return new(null, text, TimeIssue.Unreadable);
        }

        // Cut off, because rounding could move a time into the next second.
        time = time.AddMilliseconds(int.Parse(match.Groups["fraction"].Value.PadRight(3, '0')[..3], CultureInfo.InvariantCulture));
        if (!match.Groups["zone"].Success) {
            return FromLocal(time, zone, text);
        }

        TimeSpan offset = TimeSpan.Zero;
        if (match.Groups["hours"].Success) {
            int hours = int.Parse(match.Groups["hours"].Value, CultureInfo.InvariantCulture);
            int minutes = match.Groups["minutes"].Success ? int.Parse(match.Groups["minutes"].Value, CultureInfo.InvariantCulture) : 0;
            if (hours > 14 || minutes > 59) {
                return new(null, text, TimeIssue.Unreadable);
            }

            offset = new TimeSpan(hours, minutes, 0) * (match.Groups["sign"].Value == "-" ? -1 : 1);
        }

        return FromUnixMilliseconds((time - DateTime.UnixEpoch - offset).Ticks / TimeSpan.TicksPerMillisecond, text);
    }

    /// <summary>Reads the form of C's <c>ctime</c>, such as <c>Fri May 22 04:00:58 2026</c>, which is local time.</summary>
    public static SourceTime FromCtime(string? text, TimeZoneInfo? zone) =>
        string.IsNullOrWhiteSpace(text) ? new(null, text, TimeIssue.Missing)
        : DateTime.TryParseExact(
            text.Trim(), ["ddd MMM d HH:mm:ss yyyy", "ddd MMM dd HH:mm:ss yyyy"], CultureInfo.InvariantCulture,
            DateTimeStyles.AllowInnerWhite, out DateTime time) ? FromLocal(time, zone, text)
        : new(null, text, TimeIssue.Unreadable);

    private static SourceTime FromLocal(DateTime wall, TimeZoneInfo? zone, string text) {
        if (wall < new DateTime(1990, 1, 1)) {
            return new(null, text, TimeIssue.Placeholder, Wall: wall);
        }

        if (zone is null) {
            return new(null, text, TimeIssue.TimeZoneUnknown, Wall: wall);
        }

        (TimeSpan offset, ClockShift? shift) =
            zone.IsAmbiguousTime(wall) ? (zone.GetAmbiguousTimeOffsets(wall).Max(), ClockShift.Repeated) // The larger offset came first.
            : zone.IsInvalidTime(wall) ? (zone.GetUtcOffset(wall - BeforeGap), ClockShift.Skipped)
            : (zone.GetUtcOffset(wall), (ClockShift?)null);
        return FromUnixMilliseconds((wall - DateTime.UnixEpoch - offset).Ticks / TimeSpan.TicksPerMillisecond, text) with { Shift = shift, Wall = wall };
    }

    [GeneratedRegex(@"^(?<wall>\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2})(?:\.(?<fraction>\d{1,9}))?(?<zone>Z|(?<sign>[+-])(?<hours>\d{2})(?::?(?<minutes>\d{2}))?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Iso();
}

internal static class SourceTimeExtensions {
    public static SourceRecord At(this SourceRecord record, SourceTime time) => record with {
        ObservedAt = time.At,
        WrittenTime = time.Written,
        TimeIssue = time.Issue,
        LacksOffset = time.Wall is not null,
        ClockShift = time.Shift,
    };
}
