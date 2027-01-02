using System.Text.Json;
using SpectrumTrace.Domain.Values;
using SpectrumTrace.Importers.Kismet;

namespace SpectrumTrace.Importers.Tests;

public sealed class KismetRadioReaderTests {
    [Fact]
    public void A_cell_tower_has_its_codes_and_signal() {
        KismetCellularDetails? cell = Read("""
            {"cellular.device":{"cellular.cell.mcc":"001","cellular.cell.mnc":"01","cellular.cell.operator":"Acme","cellular.cell.tac":12,
             "cellular.cell.cellid":68719476735,"cellular.cell.pci":7,"cellular.cell.identity_level":"full","cellular.cell.rat":"NR",
             "cellular.cell.arfcn":1300,"cellular.cell.band":3,"cellular.cell.bandwidth":20,"cellular.cell.duplex":"FDD","cellular.cell.rsrp":-101,
             "cellular.cell.min_rsrp":-120,"cellular.cell.max_rsrp":-90,"cellular.cell.rssi":0,"cellular.cell.rsrq":-11,"cellular.cell.sinr":4,
             "cellular.cell.seen_serving":1,"cellular.cell.observation_count":9}}
            """).Cellular;

        Assert.Equal(
            new KismetCellularDetails {
                CountryCode = "001", NetworkCode = "01", Operator = "Acme", AreaCode = 12, CellId = 68719476735, PhysicalCellId = 7,
                IsFullyIdentified = true, Technology = "NR", ChannelNumber = 1300, Band = 3, BandwidthMhz = 20, Duplex = "FDD", Signal = Level(-101),
                WeakestSignal = Level(-120), StrongestSignal = Level(-90), Quality = -11, SignalToNoise = 4, WasServing = true, ObservationCount = 9,
            },
            cell);
    }

    [Fact]
    public void A_sensor_has_its_measurements_from_all_groups() {
        KismetSensorDetails? sensor = Read("""
            {"sensor.device":{"sensor.device.common":{"sensor.device.model":"Acme-7","sensor.device.id":"12","sensor.device.subchannel":"B","sensor.device.battery":"1"},
             "sensor.device.thermometer":{"sensor.device.temperature":0},
             "sensor.device.moisturesensor":{"sensor.device.moisture":53},
             "sensor.device.weatherstation":{"sensor.device.wind_dir":180,"sensor.device.wind_speed":2.5,"sensor.device.wind_gust":5,"sensor.device.rain":7,"sensor.device.uv_index":1,"sensor.device.lux":900},
             "sensor.device.tpms":{"sensor.device.tpms.pressure_kpa":0,"sensor.device.tpms.pressure_bar":2.2,"sensor.device.tpms.temperature":20,"sensor.device.tpms.flags":"4d"},
             "sensor.device.lightningsensor":{"sensor.device.lightning_strike_count":3,"sensor.device.lightning_storm_distance":8,"sensor.device.lightning_storm_active":1},
             "sensor.device.aqi":{"sensor.device.pm2_5":4,"sensor.device.pm10":6},
             "sensor.device.switch":{"sensor.device.switch.1":"OPEN","sensor.device.switch.2":"","sensor.device.switch.3":"CLOSED"}}}
            """).Sensor;

        Assert.NotNull(sensor);
        Assert.Equal(("Acme-7", "12", "B", "1"), (sensor.Model, sensor.Id, sensor.Subchannel, sensor.Battery));
        Assert.Equal((0, 53), (sensor.TemperatureCelsius, sensor.Humidity));
        Assert.Equal(new KismetWeather(180, 2.5, 5, 7, 1, 900), sensor.Weather);
        Assert.Equal(new KismetTire(sensor.Tire?.PressureKilopascals, 20, "4d", null, null), sensor.Tire);
        Assert.Equal(220, sensor.Tire?.PressureKilopascals ?? 0, 3);
        Assert.Equal(new KismetLightning(3, 8, true), sensor.Lightning);
        Assert.Equal(new KismetAirQuality(4, 6), sensor.AirQuality);
        Assert.Equal(["OPEN", "CLOSED"], sensor.Switches);
    }

    [Fact]
    public void Sensors_aircraft_and_meters_of_older_versions_are_read_the_same_way() {
        KismetDeviceDetails details = Read("""
            {"rtl433.device":{"rtl433.device.common":{"rtl433.device.model":"Acme-7","rtl433.device.id":12,"rtl433.device.rtlchannel":"B"},
             "rtl433.device.thermometer":{"rtl433.device.temperature":1.5,"rtl433.device.humidity":40},
             "rtl433.device.weatherstation":{"rtl433.device.weatherstation.wind_speed":3},
             "rtl433.device.tpms":{"rtl433.device.tpms.pressure_kpa":210}},
             "rtladsb.device":{"rtladsb.device.icao":"a1b2c3","rtladsb.device.icao_record":{"adsb.icao.regid":"N1"}},
             "rtlamr.device":{"rtlamr.device.meter_id":77,"rtlamr.device.consumption":12}}
            """);

        Assert.Equal(("Acme-7", "12", "B"), (details.Sensor?.Model, details.Sensor?.Id, details.Sensor?.Subchannel));
        Assert.Equal((1.5, 40, 3, 210), (details.Sensor?.TemperatureCelsius, details.Sensor?.Humidity, details.Sensor?.Weather?.WindSpeed, details.Sensor?.Tire?.PressureKilopascals));
        Assert.Equal(("a1b2c3", "N1"), (details.Aircraft?.Icao, details.Aircraft?.Registration));
        Assert.Equal((77, 12), (details.Meter?.Id, details.Meter?.Consumption));
    }

    [Fact]
    public void An_aircraft_has_what_Kismets_list_says_about_it() {
        KismetAircraftDetails? aircraft = Read("""
            {"adsb.device":{"adsb.device.icao":"A1B2C3","adsb.device.callsign":"TEST1 ","adsb.device.icao_record":{"adsb.icao.regid":"N1","adsb.icao.type":"T7",
             "adsb.icao.model":"Glider","adsb.icao.owner":"Unknown"}}}
            """).Aircraft;

        Assert.Equal(new KismetAircraftDetails { Icao = "A1B2C3", Callsign = "TEST1", Registration = "N1", Model = "Glider", ModelType = "T7" }, aircraft);
    }

    [Fact]
    public void A_ship_has_its_numbers_and_size() {
        KismetShipDetails? ship = Read("""
            {"ais.device":{"ais.device.mmsi":211000000,"ais.device.country":"Germany","ais.device.class":"Class A","ais.device.name":"TEST","ais.device.callsign":"DA1",
             "ais.device.imo":0,"ais.device.ship_type_str":"Cargo","ais.device.nav_status_str":"Moored","ais.device.destination":"HAMBURG","ais.device.eta":"03-01 12:00",
             "ais.device.dim_bow":100,"ais.device.dim_stern":20,"ais.device.dim_port":0,"ais.device.dim_starboard":0,"ais.device.draught":5.5,
             "ais.device.sog":0,"ais.device.cog":90,"ais.device.heading":91}}
            """).Ship;

        Assert.Equal(
            new KismetShipDetails {
                Mmsi = 211000000, Country = "Germany", StationClass = "Class A", Name = "TEST", Callsign = "DA1", ShipType = "Cargo", Status = "Moored",
                Destination = "HAMBURG", Arrival = "03-01 12:00", LengthMeters = 120, DraughtMeters = 5.5, SpeedKnots = 0, Course = 90, Heading = 91,
            },
            ship);
    }

    [Fact]
    public void A_drone_has_its_Remote_ID_and_positions_besides_the_radio_that_announces_it() {
        KismetDeviceDetails details = Read("""
            {"dot11.device":{},"uav.device":{"uav.manufacturer":"Acme","uav.model":"M1","uav.serialnumber":"SER1",
             "uav.remoteid":{"uav.remoteid.serial_number":"SER1","uav.remoteid.registration_id":"REG1","uav.remoteid.utm_id":"U1","uav.remoteid.session_id":"S1",
              "uav.remoteid.operator_id":"OP1","uav.remoteid.self_id":"Survey","uav.remoteid.transport":"BLE","uav.remoteid.ua_type":2},
             "uav.last_telemetry":{"uav.telemetry.timestamp":1772366400.5,"uav.telemetry.location":{"kismet.common.location.geopoint":[20,10],"kismet.common.location.fix":3,"kismet.common.location.alt":120},
              "uav.telemetry.height":50,"uav.telemetry.v_north":1,"uav.telemetry.v_east":2,"uav.telemetry.v_up":-3,"uav.telemetry.yaw":4,"uav.telemetry.pitch":5,"uav.telemetry.roll":6,
              "uav.telemetry.motor_on":1,"uav.telemetry.airborne":0},
             "uav.telemetry.home_location":{"kismet.common.location.geopoint":[20.5,10.5],"kismet.common.location.fix":2,"kismet.common.location.alt":0},
             "uav.telemetry.app_location":{"kismet.common.location.geopoint":[0,0]}}}
            """);

        Assert.NotNull(details.Wifi);
        Assert.Equal(
            new KismetDroneDetails {
                Manufacturer = "Acme", Model = "M1", SerialNumber = "SER1", Home = Position(10.5, 20.5, null),
                RemoteId = new KismetRemoteId {
                    SerialNumber = "SER1", RegistrationId = "REG1", FlightId = "U1", SessionId = "S1", OperatorId = "OP1", Description = "Survey",
                    Transport = "BLE", AircraftType = 2,
                },
                LastTelemetry = new KismetDroneTelemetry {
                    Time = new Instant(1772366400000), Position = Position(10, 20, 120), Height = 50, SpeedNorth = 1, SpeedEast = 2, SpeedUp = -3,
                    Yaw = 4, Pitch = 5, Roll = 6, AreMotorsOn = true, IsAirborne = false,
                },
            },
            details.Drone);
    }

    [Theory]
    [InlineData("[20]")]
    [InlineData("[20,10,5]")]
    [InlineData("""["20","10"]""")]
    [InlineData("7")]
    public void A_position_that_is_not_two_numbers_is_missing(string point) => Assert.Null(
        Read("""{"uav.device":{"uav.telemetry.home_location":{"kismet.common.location.geopoint":POINT}}}""".Replace("POINT", point, StringComparison.Ordinal)).Drone?.Home);

    [Fact]
    public void An_IEEE_802_15_4_device_has_its_addresses_and_network() {
        KismetIeee802154Details? radio = Read("""
            {"802154.device":{"802154.device.pan_id":4660,"802154.device.ext_pan_id":"00:11","802154.device.short_addr":65535,"802154.device.ieee_addr":"02:00:00:00:00:00:00:0B",
             "802154.device.network_type":"Zigbee","802154.device.network_name":"","802154.device.role":"Router","802154.device.stack_profile":2,"802154.device.gpd_srcid":4294967295}}
            """).Ieee802154;

        Assert.True(KismetAddress.TryParse("02:00:00:00:00:00:00:0B", out KismetAddress address));
        Assert.Equal(
            new KismetIeee802154Details {
                PanId = 4660, ExtendedPanId = "00:11", IeeeAddress = address, NetworkType = "Zigbee", Role = "Router", StackProfile = 2, GreenPowerId = 4294967295,
            },
            radio);
    }

    [Fact]
    public void The_remaining_radios_have_their_identity_and_main_readings() {
        KismetDeviceDetails details = Read("""
            {"meter.device":{"meter.device.meter_id":77,"meter.device.meter_type":"Gas","meter.device.meter_type_code":2,"meter.device.consumption":0,"meter.device.model_vec":{"SCM":null}},
             "ant.device":{"ant.device.ant_plus":1,"ant.device.device_number":5,"ant.device.device_type":120,"ant.device.device_type_name":"Heart rate","ant.device.trans_type":1,
              "ant.device.manufacturer":"Acme","ant.device.model":3,"ant.device.serial":0,"ant.device.sw_version":"1.2","ant.device.battery_status":"Good","ant.device.heart_rate":61},
             "zwave.device":{"zwave.device.home_id":4026531841,"zwave.device.device_id":4},
             "meshtastic.node":{"meshtastic.node.nodeid":"!0000000A","meshtastic.node.longname":"Test node","meshtastic.node.shortname":"TN","meshtastic.node.role":2,"meshtastic.node.manuf":9,
              "meshtastic.node.telem.battery":101,"meshtastic.node.telem.voltage":4.1,"meshtastic.node.telem.uptime":60},
             "nrfmousejack.device":{"nrfmousejack.device.kind":"Mouse","nrfmousejack.device.receiver":"AA:BB:CC:DD","nrfmousejack.device.mouse_reports":8,
              "nrfmousejack.device.encrypted_keys":0,"nrfmousejack.device.plaintext_keys":1}}
            """);

        Assert.Equal((77, "Gas", 2, null), (details.Meter?.Id, details.Meter?.Type, details.Meter?.TypeCode, details.Meter?.Consumption));
        Assert.Equal(["SCM"], details.Meter?.Models);
        Assert.Equal(
            new KismetAntDetails {
                IsAntPlus = true, DeviceNumber = 5, DeviceType = 120, DeviceTypeName = "Heart rate", TransmissionType = 1, Manufacturer = "Acme", Model = 3,
                SoftwareVersion = "1.2", BatteryStatus = "Good", HeartRate = 61,
            },
            details.Ant);
        Assert.Equal(new KismetZWaveDetails(4026531841, 4), details.ZWave);
        Assert.Equal(
            new KismetMeshDetails {
                NodeId = "!0000000A", Name = "Test node", ShortName = "TN", Role = 2, HardwareModel = 9, Battery = 101, BatteryVoltage = 4.1,
                Uptime = TimeSpan.FromMinutes(1),
            },
            details.Mesh);
        Assert.Equal(
            new KismetInputDeviceDetails { Kind = "Mouse", Receiver = "AA:BB:CC:DD", MouseReports = 8, EncryptedKeyReports = 0, UnencryptedKeyReports = 1 },
            details.InputDevice);
    }

    [Fact]
    public void A_MeshCore_radio_says_where_it_is() => Assert.Equal(
        new KismetMeshDetails { PublicKey = "AAAA", Name = "Test node", Role = 1, Position = Position(10, 20, null) },
        Read("""{"meshcore.node":{"meshcore.node.pubkey":"AAAA","meshcore.node.name":"Test node","meshcore.node.type":1,"meshcore.node.lat":10,"meshcore.node.lon":20}}""").Mesh);

    [Fact]
    public void A_device_has_details_only_for_its_radio_and_wrong_types_are_missing_values() {
        KismetDeviceDetails nothing = Read("{}");
        KismetDeviceDetails odd = Read("""
            {"cellular.device":{"cellular.cell.mcc":1,"cellular.cell.rsrq":"x"},"sensor.device":{"sensor.device.common":7},"adsb.device":{"adsb.device.icao_record":null},
             "ais.device":{"ais.device.dim_bow":"x"},"uav.device":{"uav.last_telemetry":[]},"802154.device":{},"meter.device":{"meter.device.model_vec":0},"ant.device":[],
             "zwave.device":{},"meshcore.node":{},"nrfmousejack.device":{}}
            """);

        Assert.All(
            [nothing.Cellular, nothing.Sensor, nothing.Aircraft, nothing.Ship, nothing.Drone, nothing.Ieee802154, nothing.Meter, nothing.Ant, nothing.ZWave, nothing.Mesh, nothing.InputDevice],
            (object? part) => Assert.Null(part));
        Assert.Equal(new KismetCellularDetails(), odd.Cellular);
        Assert.Null(odd.Sensor?.Model);
        Assert.Equal((new KismetAircraftDetails(), new KismetShipDetails(), new KismetDroneDetails()), (odd.Aircraft, odd.Ship, odd.Drone));
        Assert.Null(odd.Ant);
    }

    private static KismetDeviceDetails Read(string json) {
        using JsonDocument document = JsonDocument.Parse(json);
        return KismetDetailsReader.Read(document.RootElement);
    }

    private static Dbm Level(int value) => Dbm.TryCreate(value, out Dbm level) ? level : default;

    private static KismetPosition Position(double latitude, double longitude, double? altitude) => new(GeoPoint.TryCreate(latitude, longitude)!, altitude);
}
