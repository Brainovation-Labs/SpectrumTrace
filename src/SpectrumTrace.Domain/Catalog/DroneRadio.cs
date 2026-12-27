using SpectrumTrace.Domain.Observations;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>Drones that were heard by the radio signal that only they send. Their positions are their own.</summary>
/// <remarks>
/// Many drones announce themselves by Wi-Fi or Bluetooth instead (Remote ID). A source then reports a Wi-Fi or Bluetooth
/// device, and such a device keeps that type: its address identifies it, and its other frames look like any other's.
/// </remarks>
public sealed class DroneRadio : RadioType {
    /// <summary>What fits into a Remote ID message.</summary>
    private const int MaximumSerialLength = 20;

    internal DroneRadio() : base("drone", "Drone", "#B23A48") {
        IsExperimental = true;
        SourceNames = ["UAV", "DRONE"];
        Manufacturer = Add("manufacturer", "Manufacturer", AttributeDataType.String);
        Model = Add("model", "Model", AttributeDataType.String);
        SerialNumber = Add("serial_number", "Serial number", AttributeDataType.String, searchable: true);
        RegistrationId = Add("registration_id", "Registration", AttributeDataType.String, searchable: true);
        OperatorId = Add("operator_id", "Operator ID", AttributeDataType.String, searchable: true);
    }

    public AttributeDefinition Manufacturer { get; }

    public AttributeDefinition Model { get; }

    public AttributeDefinition SerialNumber { get; }

    /// <summary>What an aviation authority gave the drone.</summary>
    public AttributeDefinition RegistrationId { get; }

    /// <summary>What an aviation authority gave the person who flies it.</summary>
    public AttributeDefinition OperatorId { get; }

    /// <summary>Takes a serial number, or the address that a source uses in its place.</summary>
    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) {
        string serial = identifier.Trim();
        if (MacAddress.TryParse(serial, out MacAddress _)) {
            return base.TryRead(serial, out identity);
        }

        bool isValid = serial.Length <= MaximumSerialLength && serial.All(char.IsAsciiLetterOrDigit);
        identity = isValid ? new DeviceIdentity("drone_serial", serial.ToUpperInvariant()) : null;
        return isValid;
    }
}
