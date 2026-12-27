namespace SpectrumTrace.Domain.Values;

/// <summary>A stretch of time. It includes its start but not its end, so that consecutive ones share nothing.</summary>
/// <param name="From">Null when it has no beginning.</param>
/// <param name="Until">Null when it has no end.</param>
public readonly record struct Period(Instant? From, Instant? Until) {
    public bool IsUnlimited => From is null && Until is null;
}
