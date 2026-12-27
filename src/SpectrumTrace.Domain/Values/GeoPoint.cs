using System.Globalization;

namespace SpectrumTrace.Domain.Values;

/// <summary>
/// A WGS 84 position. This is a class rather than a struct because a struct's default value would be (0, 0),
/// which is exactly the "no fix" position this type exists to refuse.
/// </summary>
public sealed record GeoPoint {
    private GeoPoint(double latitude, double longitude) {
        Latitude = latitude;
        Longitude = longitude;
    }

    public double Latitude { get; }

    public double Longitude { get; }

    /// <summary>Returns null for out-of-range, non-finite and (0, 0) positions.</summary>
    public static GeoPoint? TryCreate(double latitude, double longitude) {
        // The range patterns are false for NaN, so non-finite values are refused here too.
        bool inRange = latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
        bool noFix = latitude == 0 && longitude == 0;
        return inRange && !noFix ? new GeoPoint(latitude, longitude) : null;
    }

    /// <summary>Reads "latitude, longitude" in decimal degrees, the way map apps copy a position.</summary>
    public static GeoPoint? TryParse(string? text) {
        string[] parts = (text ?? string.Empty).Split(',');
        return parts.Length == 2 && TryParseDegrees(parts[0], out double latitude) && TryParseDegrees(parts[1], out double longitude)
            ? TryCreate(latitude, longitude)
            : null;
    }

    private static bool TryParseDegrees(string text, out double degrees) => double.TryParse(
        text, NumberStyles.Float & ~NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out degrees);
}
