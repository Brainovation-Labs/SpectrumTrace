namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// What Kismet knows about a wireless sensor, such as a thermometer or a tire. Kismet writes 0 also for a measurement that
/// the sensor doesn't make. Where 0 makes no sense, it is null here. Elsewhere, 0 can mean either.
/// </summary>
public sealed record KismetSensorDetails {
    public string? Model { get; init; }

    /// <summary>Many sensors choose a new one when their battery is changed.</summary>
    public string? Id { get; init; }

    public string? Subchannel { get; init; }

    /// <summary>As the sensor reports it. Often <c>1</c> for a good one and <c>0</c> for a low one.</summary>
    public string? Battery { get; init; }

    public double? TemperatureCelsius { get; init; }

    /// <summary>The humidity of the air or the moisture of soil, in percent. Newer versions of Kismet write both to the same place.</summary>
    public double? Humidity { get; init; }

    public KismetWeather? Weather { get; init; }

    public KismetTire? Tire { get; init; }

    public KismetLightning? Lightning { get; init; }

    public KismetAirQuality? AirQuality { get; init; }

    /// <summary>The states of its switches, as the sensor calls them, such as <c>OPEN</c>.</summary>
    public IReadOnlyList<string> Switches { get; init; } = [];
}

/// <param name="WindDirection">In degrees.</param>
/// <param name="WindSpeed">In kilometers per hour.</param>
/// <param name="WindGust">In kilometers per hour.</param>
/// <param name="Rain">As the sensor counts it, mostly in millimeters since it was started.</param>
public sealed record KismetWeather(double? WindDirection, double? WindSpeed, double? WindGust, double? Rain, double? UvIndex, double? Lux);

/// <summary>What the sensor in a tire reports.</summary>
/// <param name="PressureKilopascals">Converted if the sensor uses another unit.</param>
/// <param name="Flags">As the sensor sends them. Their meaning depends on the model.</param>
public sealed record KismetTire(double? PressureKilopascals, double? TemperatureCelsius, string? Flags, string? State, string? Code);

/// <param name="StormDistance">Kismet doesn't say in which unit.</param>
public sealed record KismetLightning(int? StrikeCount, double? StormDistance, bool? IsStormActive);

/// <summary>Fine dust as the sensor estimates it, in micrograms per cubic meter.</summary>
public sealed record KismetAirQuality(double? Pm25, double? Pm10);
