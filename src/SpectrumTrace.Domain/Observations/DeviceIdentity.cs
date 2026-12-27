using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Observations;

/// <summary>What identifies a device within a dataset: the kind of identifier and its canonical text.</summary>
/// <param name="Kind">For example <c>wifi_bssid</c>. Each radio type has its own, see <see cref="RadioType.TryIdentify"/>.</param>
public sealed record DeviceIdentity(string Kind, string Identifier) {
    /// <summary>For radios with addresses of six bytes. The stand-ins 00:... and FF:... identify nothing.</summary>
    internal static bool TryFromMac(string identifier, Func<MacAddress, string> kind, out DeviceIdentity? identity) {
        bool isValid = MacAddress.TryParse(identifier, out MacAddress mac);
        identity = isValid && mac != default && !mac.IsBroadcast ? new DeviceIdentity(kind(mac), mac.ToString()) : null;
        return isValid;
    }
}
