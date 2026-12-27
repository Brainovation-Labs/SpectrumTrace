using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>Aircraft that broadcast who and where they are (ADS-B). Their positions are their own, not the receiver's.</summary>
public sealed partial class AircraftRadio : RadioType {
    internal AircraftRadio() : base("aircraft", "Aircraft", "#4B5FC7") {
        SourceNames = ["AIRCRAFT", "ADSB", "RTLADSB"];
        Flight = Add("flight", "Flight or call sign", AttributeDataType.String, AttributeScope.Observation, history: true, searchable: true);
        Registration = Add("registration", "Registration", AttributeDataType.String, searchable: true);
        Model = Add("model", "Model", AttributeDataType.String);
        Owner = Add("owner", "Registered owner", AttributeDataType.String, searchable: true);
        Squawk = Add("squawk", "Squawk", AttributeDataType.String, AttributeScope.Observation);
    }

    public AttributeDefinition Flight { get; }

    public AttributeDefinition Registration { get; }

    public AttributeDefinition Model { get; }

    public AttributeDefinition Owner { get; }

    /// <summary>The four octal digits that air traffic control assigned.</summary>
    public AttributeDefinition Squawk { get; }

    /// <summary>
    /// Takes the six hexadecimal digits of the ICAO's address. With "~" in front they are another kind of number, which a
    /// ground station made up.
    /// </summary>
    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) {
        string address = identifier.Trim().ToLowerInvariant();
        bool isValid = Address().IsMatch(address);
        identity = isValid && address != "000000" ? new DeviceIdentity(address[0] == '~' ? "aircraft_other" : "icao_address", address) : null;
        return isValid;
    }

    [GeneratedRegex("^~?[0-9a-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
