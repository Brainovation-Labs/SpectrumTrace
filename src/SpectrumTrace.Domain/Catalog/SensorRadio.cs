using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// Simple devices that send readings on 433 MHz and similar frequencies: thermometers, weather stations, tire pressure
/// sensors, remote switches. They have no address of a common kind, so they are told apart by what their source says.
/// </summary>
public sealed class SensorRadio : RadioType {
    internal SensorRadio() : base("sensor", "Wireless sensor (433 MHz and similar)", "#8C6D1F") {
        IsExperimental = true;
        SourceNames = ["RFSENSOR", "RTL433"];
        Model = Add("model", "Model", AttributeDataType.String, searchable: true);
        SensorId = Add("sensor_id", "Sensor ID", AttributeDataType.String, searchable: true,
            description: "The number that the sensor sends. Another sensor can have the same.");
        SubChannel = Add("subchannel", "Channel set on the sensor", AttributeDataType.String);
        Battery = Add("battery", "Battery", AttributeDataType.String, AttributeScope.Observation);
        Temperature = Add("temperature_c", "Temperature", Real, AttributeScope.Observation, unit: "°C");
        Humidity = Add("humidity", "Humidity or moisture", Real, AttributeScope.Observation, unit: "%");
        Pressure = Add("pressure_kpa", "Tire pressure", Real, AttributeScope.Observation, unit: "kPa");
    }

    public AttributeDefinition Model { get; }

    public AttributeDefinition SensorId { get; }

    public AttributeDefinition SubChannel { get; }

    public AttributeDefinition Battery { get; }

    public AttributeDefinition Temperature { get; }

    public AttributeDefinition Humidity { get; }

    public AttributeDefinition Pressure { get; }
}
