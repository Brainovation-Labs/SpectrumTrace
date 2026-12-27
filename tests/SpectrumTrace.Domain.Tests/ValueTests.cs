using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Tests;

public class ValueTests {
    [Theory]
    [InlineData("00:1A:2b:3C:4d:5E")]
    [InlineData("00-1a-2b-3c-4d-5e")]
    [InlineData("001a.2b3c.4d5e")]
    [InlineData("001A2B3C4D5E")]
    [InlineData("  00:1a:2b:3c:4d:5e ")]
    public void MacAddress_common_formats_share_one_canonical_form(string text) {
        Assert.True(MacAddress.TryParse(text, out MacAddress mac));
        Assert.Equal("00:1a:2b:3c:4d:5e", mac.ToString());
        Assert.Equal("001A2B", mac.Oui);
        Assert.Equal(("001A2B3", "001A2B3C4"), (mac.Prefix(7), mac.Prefix(9)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00:1a:2b:3c:4d")]
    [InlineData("00:1a:2b:3c:4d:5g")]
    [InlineData("00:1a-2b:3c:4d:5e")]
    [InlineData("00 1a 2b 3c 4d 5e")]
    [InlineData("001a:2b3c:4d5e")]
    [InlineData("00:1a:2b:3c:4d:5e:6f")]
    public void MacAddress_malformed_text_is_refused(string? text) => Assert.False(MacAddress.TryParse(text, out _));

    [Theory]
    [InlineData("00:1a:2b:3c:4d:5e", false, false)]
    [InlineData("02:1a:2b:3c:4d:5e", true, false)]
    [InlineData("da:a1:19:00:00:01", true, false)]
    [InlineData("01:00:5e:00:00:fb", false, true)]
    [InlineData("ff:ff:ff:ff:ff:ff", true, true)]
    public void MacAddress_reads_the_flag_bits(string text, bool locallyAdministered, bool multicast) {
        Assert.True(MacAddress.TryParse(text, out MacAddress mac));
        Assert.Equal(locallyAdministered, mac.IsLocallyAdministered);
        Assert.Equal(multicast, mac.IsMulticast);
    }

    [Theory]
    [InlineData(-161, false)]
    [InlineData(-160, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public void Dbm_is_limited_to_plausible_readings(int value, bool valid) => Assert.Equal(valid, Dbm.TryCreate(value, out _));

    [Fact]
    public void Dbm_mean_is_taken_in_milliwatts() {
        Dbm.TryCreate(-40, out Dbm strong);
        Dbm.TryCreate(-80, out Dbm weak);

        // Half the power of -40 dBm is about -43 dBm. Averaging the dBm numbers would give -60.
        Assert.Equal(-43.01, Dbm.MeanDbm([strong, weak]), 2);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90.1, 10)]
    [InlineData(10, -180.1)]
    [InlineData(double.NaN, 10)]
    [InlineData(10, double.PositiveInfinity)]
    public void GeoPoint_refuses_impossible_positions_and_no_fix(double latitude, double longitude) =>
        Assert.Null(GeoPoint.TryCreate(latitude, longitude));

    [Theory]
    [InlineData(0, 10)]
    [InlineData(51.5, 0)]
    [InlineData(-90, 180)]
    public void GeoPoint_accepts_the_equator_meridian_and_poles(double latitude, double longitude) =>
        Assert.NotNull(GeoPoint.TryCreate(latitude, longitude));

    [Theory]
    [InlineData("48.8584, 2.2945", 48.8584, 2.2945)]
    [InlineData(" -33.8568,151.2153 ", -33.8568, 151.2153)]
    public void GeoPoint_reads_what_map_apps_copy(string text, double latitude, double longitude) =>
        Assert.Equal(GeoPoint.TryCreate(latitude, longitude), GeoPoint.TryParse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("48.8584")]
    [InlineData("48.8584 2.2945")]
    [InlineData("48,8584, 2,2945")]
    [InlineData("north, west")]
    [InlineData("91, 2")]
    [InlineData("0, 0")]
    public void GeoPoint_refuses_text_that_is_no_position(string? text) => Assert.Null(GeoPoint.TryParse(text));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(86_399_999, 0)]
    [InlineData(86_400_000, 1)]
    [InlineData(-1, -1)]
    public void Instant_day_rounds_down(long milliseconds, long day) => Assert.Equal(day, new Instant(milliseconds).Day);
}
