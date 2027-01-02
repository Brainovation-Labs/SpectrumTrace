using System.Text.Json;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// Turns what Kismet knows about radios other than Wi-Fi and Bluetooth into typed details. Several parts had other names in
/// older versions, and their fields had the same names after the first word.
/// </summary>
internal static class KismetRadioReader {
    /// <summary>What Kismet writes for a network number or short address that it hasn't seen.</summary>
    private const int NotSeen = 65535;

    private const double KilopascalsPerBar = 100;
    private const double KilopascalsPerPsi = 6.894757;

    public static KismetCellularDetails? ReadCellular(JsonElement device) => device.Group("cellular.device") is not { } cell ? null : new() {
        CountryCode = cell.TextOrNull("cellular.cell.mcc"),
        NetworkCode = cell.TextOrNull("cellular.cell.mnc"),
        Operator = cell.TextOrNull("cellular.cell.operator"),
        AreaCode = cell.Positive("cellular.cell.tac"),
        CellId = NonZero(cell.Count("cellular.cell.cellid")),
        PhysicalCellId = cell.SmallCount("cellular.cell.pci"),
        IsFullyIdentified = cell.Text("cellular.cell.identity_level") == "full",
        Technology = cell.TextOrNull("cellular.cell.rat"),
        ChannelNumber = cell.Positive("cellular.cell.arfcn"),
        Band = cell.Positive("cellular.cell.band"),
        BandwidthMhz = cell.Positive("cellular.cell.bandwidth"),
        Duplex = cell.TextOrNull("cellular.cell.duplex"),
        Signal = cell.Signal("cellular.cell.rsrp"),
        WeakestSignal = cell.Signal("cellular.cell.min_rsrp"),
        StrongestSignal = cell.Signal("cellular.cell.max_rsrp"),
        TotalPower = cell.Signal("cellular.cell.rssi"),
        Quality = cell.Number("cellular.cell.rsrq") is { } quality and >= short.MinValue and <= short.MaxValue and not 0 ? (int)quality : null,
        SignalToNoise = cell.Number("cellular.cell.sinr") is { } ratio and >= short.MinValue and <= short.MaxValue ? (int)ratio : null,
        WasServing = cell.Flag("cellular.cell.seen_serving") ?? false,
        ObservationCount = cell.Count("cellular.cell.observation_count"),
    };

    public static KismetSensorDetails? ReadSensor(JsonElement device) =>
        device.Group("sensor.device") is { } sensor ? ReadSensor(sensor, "sensor.device.")
        : device.Group("rtl433.device") is { } older ? ReadSensor(older, "rtl433.device.")
        : null;

    public static KismetAircraftDetails? ReadAircraft(JsonElement device) =>
        device.Group("adsb.device") is { } aircraft ? ReadAircraft(aircraft, "adsb.device.")
        : device.Group("rtladsb.device") is { } older ? ReadAircraft(older, "rtladsb.device.")
        : null;

    public static KismetShipDetails? ReadShip(JsonElement device) => device.Group("ais.device") is not { } ship ? null : new() {
        Mmsi = NonZero(ship.Count("ais.device.mmsi")),
        Country = ship.TextOrNull("ais.device.country"),
        StationClass = ship.TextOrNull("ais.device.class"),
        Name = ship.TextOrNull("ais.device.name"),
        Callsign = ship.TextOrNull("ais.device.callsign"),
        Imo = NonZero(ship.Count("ais.device.imo")),
        ShipType = ship.TextOrNull("ais.device.ship_type_str"),
        Status = ship.TextOrNull("ais.device.nav_status_str"),
        Destination = ship.TextOrNull("ais.device.destination"),
        Arrival = ship.TextOrNull("ais.device.eta"),
        LengthMeters = Sum(ship, "ais.device.dim_bow", "ais.device.dim_stern"),
        WidthMeters = Sum(ship, "ais.device.dim_port", "ais.device.dim_starboard"),
        DraughtMeters = ship.NonZero("ais.device.draught"),
        SpeedKnots = ship.Number("ais.device.sog"),
        Course = ship.Number("ais.device.cog"),
        Heading = ship.Number("ais.device.heading"),
    };

    public static KismetDroneDetails? ReadDrone(JsonElement device) => device.Group("uav.device") is not { } drone ? null : new() {
        Manufacturer = drone.TextOrNull("uav.manufacturer"),
        Model = drone.TextOrNull("uav.model"),
        SerialNumber = drone.TextOrNull("uav.serialnumber"),
        RemoteId = drone.Group("uav.remoteid") is { } remote ? ReadRemoteId(remote) : null,
        LastTelemetry = drone.Group("uav.last_telemetry") is { } telemetry ? ReadTelemetry(telemetry) : null,
        Home = ReadPosition(drone, "uav.telemetry.home_location"),
        Operator = ReadPosition(drone, "uav.telemetry.app_location"),
    };

    public static KismetIeee802154Details? ReadIeee802154(JsonElement device) => device.Group("802154.device") is not { } radio ? null : new() {
        PanId = Seen(radio, "802154.device.pan_id"),
        ExtendedPanId = radio.TextOrNull("802154.device.ext_pan_id"),
        ShortAddress = Seen(radio, "802154.device.short_addr"),
        IeeeAddress = KismetJson.Address(radio.Text("802154.device.ieee_addr")),
        NetworkType = radio.TextOrNull("802154.device.network_type"),
        NetworkName = radio.TextOrNull("802154.device.network_name"),
        Role = radio.TextOrNull("802154.device.role"),
        StackProfile = radio.Positive("802154.device.stack_profile"),
        GreenPowerId = NonZero(radio.Count("802154.device.gpd_srcid")),
    };

    public static KismetMeterDetails? ReadMeter(JsonElement device) =>
        device.Group("meter.device") is { } meter ? ReadMeter(meter, "meter.device.")
        : device.Group("rtlamr.device") is { } older ? ReadMeter(older, "rtlamr.device.")
        : null;

    public static KismetAntDetails? ReadAnt(JsonElement device) => device.Group("ant.device") is not { } ant ? null : new() {
        IsAntPlus = ant.Flag("ant.device.ant_plus") ?? false,
        DeviceNumber = ant.SmallCount("ant.device.device_number"),
        DeviceType = ant.SmallCount("ant.device.device_type"),
        DeviceTypeName = ant.TextOrNull("ant.device.device_type_name"),
        TransmissionType = ant.SmallCount("ant.device.trans_type"),
        Manufacturer = ant.TextOrNull("ant.device.manufacturer"),
        Model = ant.Positive("ant.device.model"),
        SerialNumber = NonZero(ant.Count("ant.device.serial")),
        SoftwareVersion = ant.TextOrNull("ant.device.sw_version"),
        BatteryStatus = ant.TextOrNull("ant.device.battery_status"),
        HeartRate = ant.Positive("ant.device.heart_rate"),
    };

    public static KismetZWaveDetails? ReadZWave(JsonElement device) => device.Group("zwave.device") is { } radio
        ? new(radio.Count("zwave.device.home_id"), radio.SmallCount("zwave.device.device_id"))
        : null;

    public static KismetMeshDetails? ReadMesh(JsonElement device) =>
        device.Group("meshtastic.node") is { } meshtastic ? new() {
            NodeId = meshtastic.TextOrNull("meshtastic.node.nodeid"),
            Name = meshtastic.TextOrNull("meshtastic.node.longname"),
            ShortName = meshtastic.TextOrNull("meshtastic.node.shortname"),
            Role = meshtastic.SmallCount("meshtastic.node.role"),
            HardwareModel = meshtastic.Positive("meshtastic.node.manuf"),
            Battery = meshtastic.Positive("meshtastic.node.telem.battery"),
            BatteryVoltage = meshtastic.NonZero("meshtastic.node.telem.voltage"),
            Uptime = meshtastic.Positive("meshtastic.node.telem.uptime") is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        }
        : device.Group("meshcore.node") is { } meshCore ? new() {
            PublicKey = meshCore.TextOrNull("meshcore.node.pubkey"),
            Name = meshCore.TextOrNull("meshcore.node.name"),
            Role = meshCore.SmallCount("meshcore.node.type"),
            Position = PositionAt(meshCore.Number("meshcore.node.lat"), meshCore.Number("meshcore.node.lon"), null),
        }
        : null;

    public static KismetInputDeviceDetails? ReadInputDevice(JsonElement device) => device.Group("nrfmousejack.device") is not { } input ? null : new() {
        Kind = input.TextOrNull("nrfmousejack.device.kind"),
        Receiver = input.TextOrNull("nrfmousejack.device.receiver"),
        MouseReports = input.Count("nrfmousejack.device.mouse_reports"),
        EncryptedKeyReports = input.Count("nrfmousejack.device.encrypted_keys"),
        UnencryptedKeyReports = input.Count("nrfmousejack.device.plaintext_keys"),
    };

    private static KismetSensorDetails ReadSensor(JsonElement sensor, string name) {
        // Each kind of measurement is in a group of its own. Only the sensors that have it have the group.
        JsonElement common = Part("common") ?? default;
        JsonElement thermometer = Part("thermometer") ?? default;
        return new KismetSensorDetails {
            Model = common.TextOrNull($"{name}model"),
            Id = TextOrNumber(common, $"{name}id"),
            Subchannel = TextOrNumber(common, $"{name}subchannel") ?? TextOrNumber(common, $"{name}rtlchannel"),
            Battery = TextOrNumber(common, $"{name}battery"),
            TemperatureCelsius = thermometer.Number($"{name}temperature"),
            Humidity = thermometer.NonZero($"{name}humidity") ?? (Part("moisturesensor") ?? default).NonZero($"{name}moisture"),
            Weather = Part("weatherstation") is not { } weather ? null : new(
                weather.Number($"{name}wind_dir"), weather.Number($"{name}wind_speed") ?? weather.Number($"{name}weatherstation.wind_speed"),
                weather.Number($"{name}wind_gust"), weather.Number($"{name}rain"), weather.Number($"{name}uv_index"), weather.Number($"{name}lux")),
            Tire = Part("tpms") is not { } tire ? null : new(
                ReadPressure(tire, $"{name}tpms."), tire.Number($"{name}tpms.temperature"), tire.TextOrNull($"{name}tpms.flags"),
                tire.TextOrNull($"{name}tpms.state"), tire.TextOrNull($"{name}tpms.code")),
            Lightning = Part("lightningsensor") is not { } lightning ? null : new(
                lightning.SmallCount($"{name}lightning_strike_count"), lightning.Number($"{name}lightning_storm_distance"),
                lightning.Flag($"{name}lightning_storm_active")),
            AirQuality = Part("aqi") is not { } air ? null : new(air.Number($"{name}pm2_5"), air.Number($"{name}pm10")),
            Switches = Part("switch") is not { } switches ? [] :
                [.. Enumerable.Range(1, 5).Select(i => switches.Text($"{name}switch.{i}")).Where(state => state.Length > 0)],
        };

        JsonElement? Part(string part) => sensor.Group(name + part);
    }

    private static double? ReadPressure(JsonElement tire, string name) =>
        tire.NonZero($"{name}pressure_kpa")
        ?? (tire.NonZero($"{name}pressure_bar") * KilopascalsPerBar)
        ?? (tire.NonZero($"{name}pressure_psi") * KilopascalsPerPsi);

    private static KismetAircraftDetails ReadAircraft(JsonElement aircraft, string name) {
        JsonElement listed = aircraft.Group($"{name}icao_record") ?? default;
        return new KismetAircraftDetails {
            Icao = aircraft.TextOrNull($"{name}icao"),
            Callsign = aircraft.Text($"{name}callsign").Trim() is { Length: > 0 } callsign ? callsign : null,
            Registration = Known("regid"),
            Model = Known("model"),
            ModelType = Known("type"),
            Owner = Known("owner"),
        };

        string? Known(string key) => listed.Text($"adsb.icao.{key}").Trim() is { Length: > 0 } and not "Unknown" and { } text ? text : null;
    }

    private static KismetMeterDetails ReadMeter(JsonElement meter, string name) => new() {
        Id = NonZero(meter.Count($"{name}meter_id")),
        Type = meter.TextOrNull($"{name}meter_type"),
        TypeCode = meter.SmallCount($"{name}meter_type_code"),
        Consumption = meter.NonZero($"{name}consumption"),
        Models = [.. meter.Properties($"{name}model_vec").Select(model => model.Name)],
    };

    private static KismetRemoteId ReadRemoteId(JsonElement remote) => new() {
        SerialNumber = remote.TextOrNull("uav.remoteid.serial_number"),
        RegistrationId = remote.TextOrNull("uav.remoteid.registration_id"),
        FlightId = remote.TextOrNull("uav.remoteid.utm_id"),
        SessionId = remote.TextOrNull("uav.remoteid.session_id"),
        OperatorId = remote.TextOrNull("uav.remoteid.operator_id"),
        Description = remote.TextOrNull("uav.remoteid.self_id"),
        Transport = remote.TextOrNull("uav.remoteid.transport"),
        AircraftType = remote.Positive("uav.remoteid.ua_type"),
    };

    private static KismetDroneTelemetry ReadTelemetry(JsonElement telemetry) => new() {
        Time = telemetry.Time("uav.telemetry.timestamp"),
        Position = ReadPosition(telemetry, "uav.telemetry.location"),
        Height = telemetry.Number("uav.telemetry.height"),
        SpeedNorth = telemetry.Number("uav.telemetry.v_north"),
        SpeedEast = telemetry.Number("uav.telemetry.v_east"),
        SpeedUp = telemetry.Number("uav.telemetry.v_up"),
        Yaw = telemetry.Number("uav.telemetry.yaw"),
        Pitch = telemetry.Number("uav.telemetry.pitch"),
        Roll = telemetry.Number("uav.telemetry.roll"),
        AreMotorsOn = telemetry.Flag("uav.telemetry.motor_on"),
        IsAirborne = telemetry.Flag("uav.telemetry.airborne"),
    };

    /// <summary>Kismet writes the longitude first. Its fix says how good the position is, and only 3 comes with an altitude.</summary>
    private static KismetPosition? ReadPosition(JsonElement parent, string key) {
        if (parent.Group(key) is not { } location || location.Items("kismet.common.location.geopoint").ToList() is not [{ } longitude, { } latitude]
            || longitude.ValueKind != JsonValueKind.Number || latitude.ValueKind != JsonValueKind.Number) {
            return null;
        }

        double? altitude = location.Number("kismet.common.location.fix") >= 3 ? location.Number("kismet.common.location.alt") : null;
        return PositionAt(latitude.GetDouble(), longitude.GetDouble(), altitude);
    }

    private static KismetPosition? PositionAt(double? latitude, double? longitude, double? altitude) =>
        new KismetRowPosition(latitude, longitude, altitude).Typed;

    private static int? Seen(JsonElement radio, string key) => radio.SmallCount(key) is { } value and not NotSeen ? value : null;

    private static long? NonZero(long? value) => value is 0 ? null : value;

    /// <summary>Both are 0 when the ship didn't say.</summary>
    private static int? Sum(JsonElement ship, string first, string second) =>
        ship.SmallCount(first) + ship.SmallCount(second) is > 0 and { } sum ? sum : null;

    /// <summary>Versions differ in whether they write these as texts.</summary>
    private static string? TextOrNumber(JsonElement parent, string key) => parent.Child(key) switch {
        { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
        { } other => other.Text() is { Length: > 0 } text ? text : null,
        null => null,
    };
}
