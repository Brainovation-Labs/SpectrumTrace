using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Tests;

public sealed class SourceTimeTests {
    private static readonly TimeZoneInfo Denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");

    [Theory]
    [InlineData("2026-06-27T01:05:33Z", "2026-06-27T01:05:33Z")]
    [InlineData("2026-06-27T01:05:33-0600", "2026-06-27T07:05:33Z")]
    [InlineData("2026-06-27 01:05:33+05:45", "2026-06-26T19:20:33Z")]
    [InlineData("2026-06-27T01:05:33.9999Z", "2026-06-27T01:05:33.999Z")] // Cut off, not rounded.
    public void A_time_that_states_its_offset_needs_no_zone(string text, string expected) =>
        Assert.Equal(Utc(expected), SourceTime.FromIso(text, null).At);

    [Theory]
    [InlineData("2026-06-27 01:05:33", "2026-06-27T07:05:33Z", null)]
    [InlineData("2026-01-27 01:05:33", "2026-01-27T08:05:33Z", null)]
    [InlineData("2026-11-01 01:30:00", "2026-11-01T07:30:00Z", ClockShift.Repeated)]
    [InlineData("2026-03-08 02:30:00", "2026-03-08T09:30:00Z", ClockShift.Skipped)]
    public void A_local_time_is_converted_and_says_when_it_was_doubtful(string text, string expected, ClockShift? shift) {
        SourceTime time = SourceTime.FromIso(text, Denver);

        Assert.Equal(Utc(expected), time.At);
        Assert.Equal(shift, time.Shift);
        Assert.Equal(text, time.Written);
    }

    [Theory]
    [InlineData(null, TimeIssue.Missing)]
    [InlineData(" ", TimeIssue.Missing)]
    [InlineData("1900-01-00 00:00:00", TimeIssue.Placeholder)]
    [InlineData("0000-00-00 00:00:00", TimeIssue.Placeholder)]
    [InlineData("1970-01-01T00:00:00Z", TimeIssue.Placeholder)]
    [InlineData("1970-01-01 00:00:00", TimeIssue.Placeholder)]
    [InlineData("2026-02-30T00:00:00Z", TimeIssue.Unreadable)]
    [InlineData("06/27/2026 01:05", TimeIssue.Unreadable)]
    [InlineData("2026-06-27T01:05:33+25:00", TimeIssue.Unreadable)]
    [InlineData("2026-06-27 01:05:33", TimeIssue.TimeZoneUnknown)]
    public void A_missing_time_has_a_reason(string? text, TimeIssue expected) {
        SourceTime time = SourceTime.FromIso(text, null);

        Assert.Null(time.At);
        Assert.Equal(expected, time.Issue);
        Assert.Equal(text, time.Written);
    }

    [Theory]
    [InlineData("Fri May 22 04:00:58 2026", "2026-05-22T10:00:58Z")]
    [InlineData("Wed Jun  3 19:22:02 2026", "2026-06-04T01:22:02Z")]
    public void The_form_of_ctime_is_read(string text, string expected) =>
        Assert.Equal(Utc(expected), SourceTime.FromCtime(text, Denver).At);

    [Fact]
    public void Numbers_that_are_no_real_times_are_refused() {
        Assert.Equal(TimeIssue.Placeholder, SourceTime.FromUnixMilliseconds(0).Issue);
        Assert.Equal(TimeIssue.Unreadable, SourceTime.FromUnixMilliseconds(long.MaxValue).Issue);
        Assert.Equal(new Instant(1_770_000_000_000), SourceTime.FromUnixMilliseconds(1_770_000_000_000).At);
    }

    private static Instant Utc(string text) =>
        new(DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds());
}
