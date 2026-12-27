namespace SpectrumTrace.Domain.Values;

/// <summary>A box on the map, edges included. It doesn't reach across the 180th meridian.</summary>
public readonly record struct GeoBounds {
    /// <summary>Takes whatever a map reports and cuts it to the world, since maps show space beyond its edges.</summary>
    public GeoBounds(double west, double south, double east, double north) {
        West = Math.Clamp(west, -180, 180);
        South = Math.Clamp(south, -90, 90);
        East = Math.Clamp(east, West, 180);
        North = Math.Clamp(north, South, 90);
    }

    public double West { get; }

    public double South { get; }

    public double East { get; }

    public double North { get; }

    public GeoBounds Including(GeoBounds other) => new(
        Math.Min(West, other.West), Math.Min(South, other.South), Math.Max(East, other.East), Math.Max(North, other.North));
}
