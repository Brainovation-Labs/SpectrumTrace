using System.Text.RegularExpressions;
using SpectrumTrace.Domain.Observations;
using static SpectrumTrace.Domain.Catalog.AttributeDataType;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// The radio beneath Zigbee, Thread and others. Used directly when a source heard such a radio, but not which of them it was.
/// </summary>
/// <remarks>
/// Devices have a lasting address of eight bytes, but mostly use a short one of two bytes. That one means something only
/// together with the number of its network (PAN), and a device can get another.
/// </remarks>
public partial class Ieee802154Radio : RadioType {
    internal Ieee802154Radio() : this("ieee802154", "IEEE 802.15.4", "#1F8A70") {
        Description = "The radio beneath Zigbee and Thread. Used directly when the source doesn't say which it was.";
        SourceNames = ["802.15.4"];
        PanId = Add("pan_id", "PAN ID", Integer, history: true, format: "hex4");
        ExtendedPanId = Add("ext_pan_id", "Extended PAN ID", HexBytes);
        ShortAddress = Add("short_addr", "Short address", Integer, history: true, format: "hex4");
        Role = Add("role", "Role in the network", AttributeDataType.String);
    }

    private protected Ieee802154Radio(string code, string displayName, string mapColor, Ieee802154Radio general)
        : this(code, displayName, mapColor) =>
        (PanId, ExtendedPanId, ShortAddress, Role) = (general.PanId, general.ExtendedPanId, general.ShortAddress, general.Role);

#pragma warning disable CS8618 // Both constructors that call this one set the properties.
    private Ieee802154Radio(string code, string displayName, string mapColor) : base(code, displayName, mapColor) =>
        IsExperimental = true;
#pragma warning restore CS8618

    public AttributeDefinition PanId { get; }

    public AttributeDefinition ExtendedPanId { get; }

    public AttributeDefinition ShortAddress { get; }

    /// <summary>For example coordinator or router.</summary>
    public AttributeDefinition Role { get; }

    /// <summary>Channels 11 to 26, those at 2.4 GHz.</summary>
    public override int? ChannelAt(int megahertz) =>
        megahertz is >= 2405 and <= 2480 && megahertz % 5 == 0 ? ((megahertz - 2405) / 5) + 11 : null;

    /// <summary>
    /// Takes eight bytes, or four: the network's number and the short address. The number FFFF stands for "any network",
    /// so nothing is identified by it.
    /// </summary>
    private protected override bool TryRead(string identifier, out DeviceIdentity? identity) {
        string hex = identifier.Trim().Replace(":", null, StringComparison.Ordinal).ToLowerInvariant();
        identity = hex.Length == 16
            ? hex is "0000000000000000" or "ffffffffffffffff" ? null : new DeviceIdentity("eui64", hex)
            : hex.StartsWith("ffff", StringComparison.Ordinal) || hex.EndsWith("ffff", StringComparison.Ordinal)
                ? null
                : new DeviceIdentity("ieee802154_short", hex);
        bool isValid = Address().IsMatch(identifier.Trim());
        identity = isValid ? identity : null;
        return isValid;
    }

    [GeneratedRegex("^(?:[0-9a-f]{2}(?::[0-9a-f]{2}){3}|[0-9a-f]{2}(?::[0-9a-f]{2}){7}|[0-9a-f]{8}|[0-9a-f]{16})$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}

/// <summary>Zigbee: lamps, switches, sensors and the like.</summary>
public sealed class ZigbeeRadio : Ieee802154Radio {
    internal ZigbeeRadio(Ieee802154Radio general) : base("ieee802154.zigbee", "Zigbee", "#27A583", general) {
        SourceNames =
        [
            "ZIGBEE", "802.15.4/Zigbee coordinator", "802.15.4/Zigbee router", "802.15.4/Zigbee device",
            "802.15.4/Zigbee Green Power device",
        ];
        StackProfile = Add("stack_profile", "Stack profile", Integer, description: "1 is Zigbee, 2 is Zigbee PRO.");
    }

    public AttributeDefinition StackProfile { get; }
}

/// <summary>Thread, which Matter devices often use.</summary>
public sealed class ThreadRadio : Ieee802154Radio {
    internal ThreadRadio(Ieee802154Radio general) : base("ieee802154.thread", "Thread", "#166B57", general) {
        SourceNames = ["THREAD", "802.15.4/Thread router", "802.15.4/Thread end device", "802.15.4/Thread device"];
        NetworkName = Add("network_name", "Network name", AttributeDataType.String, history: true, searchable: true);
    }

    public AttributeDefinition NetworkName { get; }
}
