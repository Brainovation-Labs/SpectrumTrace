using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Tests;

public sealed class MapTests {
    [Theory]
    [InlineData(39.95, -105.05)]
    [InlineData(-33.9, 151.2)]
    [InlineData(84.9, 179.99)]
    [InlineData(-84.9, -179.99)]
    public void A_tile_contains_the_places_that_belong_to_it(double latitude, double longitude) {
        for (int zoom = 0; zoom <= 22; zoom++) {
            GeoBounds bounds = MapTile.Containing(latitude, longitude, zoom).Bounds;

            Assert.InRange(longitude, bounds.West, bounds.East);
            Assert.InRange(latitude, bounds.South, bounds.North);
        }
    }

    [Fact]
    public void Neighboring_tiles_share_an_edge() {
        MapTile tile = MapTile.Containing(39.95, -105.05, 14);

        Assert.Equal(tile.Bounds.East, (tile with { X = tile.X + 1 }).Bounds.West);
        Assert.Equal(tile.Bounds.South, (tile with { Y = tile.Y + 1 }).Bounds.North);
    }

    /// <summary>A map reports what its window shows, which can be more than the world.</summary>
    [Fact]
    public void A_box_is_cut_to_the_world_and_never_turned_inside_out() {
        Assert.Equal(new GeoBounds(-180, -90, 180, 90), new GeoBounds(-400, -100, 400, 100));

        GeoBounds beyond = new(200, 95, 300, 99);
        Assert.Equal((180, 90, 180, 90), (beyond.West, beyond.South, beyond.East, beyond.North));

        GeoBounds reversed = new(10, 20, 5, 15);
        Assert.Equal((10, 20, 10, 20), (reversed.West, reversed.South, reversed.East, reversed.North));
    }

    [Fact]
    public void A_box_can_grow_to_include_another() =>
        Assert.Equal(new GeoBounds(-10, -5, 20, 30), new GeoBounds(-10, 0, 5, 30).Including(new GeoBounds(0, -5, 20, 10)));

    [Fact]
    public void Only_a_period_without_both_ends_is_unlimited() {
        Instant now = Instant.From(DateTimeOffset.UnixEpoch.AddYears(50));

        Assert.True(default(Period).IsUnlimited);
        Assert.False(new Period(now, null).IsUnlimited);
        Assert.False(new Period(null, now).IsUnlimited);
    }
}
