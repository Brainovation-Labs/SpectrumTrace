namespace SpectrumTrace.Domain.Values;

/// <summary>A Web Mercator tile, used as the cell of the map's aggregate grid.</summary>
public readonly record struct MapTile(int Zoom, int X, int Y) {
    /// <summary>The latitude where the square Web Mercator world ends. Points beyond it go to the edge row.</summary>
    private const double LatitudeLimit = 85.05112878;

    public GeoBounds Bounds => new(LongitudeOf(X), LatitudeOf(Y + 1), LongitudeOf(X + 1), LatitudeOf(Y));

    public static MapTile Containing(double latitude, double longitude, int zoom) {
        int size = 1 << zoom;
        double radians = Math.Clamp(latitude, -LatitudeLimit, LatitudeLimit) * Math.PI / 180;
        double x = (longitude + 180) / 360 * size;
        double y = (1 - (Math.Asinh(Math.Tan(radians)) / Math.PI)) / 2 * size;
        return new MapTile(zoom, Math.Clamp((int)x, 0, size - 1), Math.Clamp((int)y, 0, size - 1));
    }

    private double LongitudeOf(int x) => ((double)x / (1 << Zoom) * 360) - 180;

    private double LatitudeOf(int y) => Math.Atan(Math.Sinh(Math.PI * (1 - (2 * (double)y / (1 << Zoom))))) * 180 / Math.PI;
}
