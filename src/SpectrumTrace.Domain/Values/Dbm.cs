namespace SpectrumTrace.Domain.Values;

/// <summary>A received signal strength in dBm, limited to the range a radio can plausibly report.</summary>
public readonly record struct Dbm {
    /// <summary>Low enough for 5G and LTE reference signals, which are reported well below Wi-Fi levels.</summary>
    public const int Minimum = -160;

    public const int Maximum = 20;

    private Dbm(int value) => Value = value;

    public int Value { get; }

    public static bool TryCreate(int value, out Dbm result) {
        bool valid = value is >= Minimum and <= Maximum;
        result = valid ? new Dbm(value) : default;
        return valid;
    }

    /// <summary>
    /// The mean power of several readings. dBm is logarithmic, so the readings are averaged in milliwatts;
    /// averaging the dBm numbers directly would come out too low.
    /// </summary>
    public static double MeanDbm(IReadOnlyCollection<Dbm> readings) {
        ArgumentNullException.ThrowIfNull(readings);
        if (readings.Count == 0) {
            throw new ArgumentException("At least one reading is required.", nameof(readings));
        }

        return 10 * Math.Log10(readings.Average(r => Math.Pow(10, r.Value / 10.0)));
    }

    public override string ToString() => $"{Value} dBm";
}
