namespace SpectrumTrace.Domain.Values;

public static class WifiChannel {
    /// <summary>The channel centred on a frequency, or null when none is.</summary>
    public static int? FromFrequency(int megahertz) => megahertz switch {
        2484 => 14,
        >= 2412 and <= 2472 when (megahertz - 2407) % 5 == 0 => (megahertz - 2407) / 5,
        >= 5955 and <= 7115 when (megahertz - 5950) % 5 == 0 => (megahertz - 5950) / 5,
        >= 5160 and <= 5895 when megahertz % 5 == 0 => (megahertz - 5000) / 5,
        _ => null,
    };
}
