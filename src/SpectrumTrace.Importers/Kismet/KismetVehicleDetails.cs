using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>What Kismet knows about an aircraft. Where it was is in <see cref="KismetDevice.Reported"/>.</summary>
public sealed record KismetAircraftDetails {
    /// <summary>The number that identifies the aircraft worldwide, as six hexadecimal digits.</summary>
    public string? Icao { get; init; }

    public string? Callsign { get; init; }

    /// <summary>This and the following come from a list that Kismet has, and not from the aircraft.</summary>
    public string? Registration { get; init; }

    public string? Model { get; init; }

    public string? ModelType { get; init; }

    public string? Owner { get; init; }
}

/// <summary>What Kismet knows about a ship, or about a station on the coast or a buoy. Where it was is in <see cref="KismetDevice.Reported"/>.</summary>
/// <remarks>Kismet writes 0 also when the ship didn't say how fast or where to it moves.</remarks>
public sealed record KismetShipDetails {
    /// <summary>The number that identifies the station worldwide (MMSI).</summary>
    public long? Mmsi { get; init; }

    public string? Country { get; init; }

    /// <summary>What kind of station it is, in Kismet's words.</summary>
    public string? StationClass { get; init; }

    public string? Name { get; init; }

    public string? Callsign { get; init; }

    /// <summary>The number that a ship keeps for life, unlike its name or flag.</summary>
    public long? Imo { get; init; }

    public string? ShipType { get; init; }

    public string? Status { get; init; }

    public string? Destination { get; init; }

    /// <summary>When it expects to arrive, as month, day and time in UTC. The ship doesn't send the year.</summary>
    public string? Arrival { get; init; }

    public int? LengthMeters { get; init; }

    public int? WidthMeters { get; init; }

    public double? DraughtMeters { get; init; }

    public double? SpeedKnots { get; init; }

    /// <summary>In which direction it moves, in degrees.</summary>
    public double? Course { get; init; }

    /// <summary>Where its bow points, in degrees.</summary>
    public double? Heading { get; init; }
}

/// <summary>
/// What Kismet knows about a drone. A device that announces a drone by Wi-Fi or Bluetooth has this besides the details of
/// that radio.
/// </summary>
public sealed record KismetDroneDetails {
    public string? Manufacturer { get; init; }

    public string? Model { get; init; }

    public string? SerialNumber { get; init; }

    public KismetRemoteId? RemoteId { get; init; }

    public KismetDroneTelemetry? LastTelemetry { get; init; }

    /// <summary>Where it took off.</summary>
    public KismetPosition? Home { get; init; }

    /// <summary>Where the person who flies it is.</summary>
    public KismetPosition? Operator { get; init; }
}

/// <summary>What the drone broadcasts about itself because the law asks for it (Remote ID).</summary>
public sealed record KismetRemoteId {
    public string? SerialNumber { get; init; }

    /// <summary>The number under which an authority registered the drone.</summary>
    public string? RegistrationId { get; init; }

    /// <summary>A number for this flight that an air traffic system gave out.</summary>
    public string? FlightId { get; init; }

    public string? SessionId { get; init; }

    public string? OperatorId { get; init; }

    /// <summary>A free text about the flight.</summary>
    public string? Description { get; init; }

    /// <summary>How it was broadcast, in Kismet's words.</summary>
    public string? Transport { get; init; }

    /// <summary>The kind of aircraft, as a number of the standard for Remote ID.</summary>
    public int? AircraftType { get; init; }
}

/// <summary>
/// How the drone flew when it was last heard. Speeds are in meters per second if they come from Remote ID. Drones of DJI
/// have a broadcast of their own, from which Kismet copies the numbers without naming a unit.
/// </summary>
public sealed record KismetDroneTelemetry {
    public Instant? Time { get; init; }

    public KismetPosition? Position { get; init; }

    public double? Height { get; init; }

    public double? SpeedNorth { get; init; }

    public double? SpeedEast { get; init; }

    public double? SpeedUp { get; init; }

    public double? Yaw { get; init; }

    public double? Pitch { get; init; }

    public double? Roll { get; init; }

    public bool? AreMotorsOn { get; init; }

    public bool? IsAirborne { get; init; }
}
