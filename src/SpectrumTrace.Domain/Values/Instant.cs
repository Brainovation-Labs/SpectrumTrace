namespace SpectrumTrace.Domain.Values;

/// <summary>A point in time with millisecond precision, always UTC.</summary>
public readonly record struct Instant(long UnixMilliseconds) : IComparable<Instant> {
    private const long MillisecondsPerDay = 86_400_000;

    /// <summary>Days since 1970-01-01 UTC, rounded down so that times before 1970 land on the right day.</summary>
    public long Day => (long)Math.Floor((decimal)UnixMilliseconds / MillisecondsPerDay);

    public static Instant From(DateTimeOffset value) => new(value.ToUnixTimeMilliseconds());

    public DateTimeOffset ToDateTimeOffset() => DateTimeOffset.FromUnixTimeMilliseconds(UnixMilliseconds);

    public int CompareTo(Instant other) => UnixMilliseconds.CompareTo(other.UnixMilliseconds);

    public static bool operator <(Instant left, Instant right) => left.CompareTo(right) < 0;

    public static bool operator >(Instant left, Instant right) => left.CompareTo(right) > 0;

    public static bool operator <=(Instant left, Instant right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Instant left, Instant right) => left.CompareTo(right) >= 0;

    public override string ToString() => ToDateTimeOffset().ToString("O");
}
