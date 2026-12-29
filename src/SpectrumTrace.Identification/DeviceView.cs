using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Identification;

/// <summary>A device as conditions see it: its own values, and what follows from them. Each is worked out when first asked for.</summary>
internal sealed class DeviceView(DeviceFacts device, VendorDirectory vendors) {
    private static readonly RadioTypeCode Wifi = BuiltInCatalog.Wifi.Code;
    private static readonly RadioTypeCode Bluetooth = BuiltInCatalog.Bluetooth.Code;

    private readonly Dictionary<string, IReadOnlyList<string>> _values = [];
    private readonly MacAddress? _address = AddressOf(device);

    public IReadOnlyList<string> ValuesOf(string subject) {
        if (!_values.TryGetValue(subject, out IReadOnlyList<string>? values)) {
            _values.Add(subject, values = Find(subject));
        }

        return values;
    }

    private IReadOnlyList<string> Find(string subject) => subject switch {
        DerivedSubject.Identifier => [device.Identifier],
        DerivedSubject.Oui => _address is { IsLocallyAdministered: false } address ? [address.Oui] : [],
        DerivedSubject.Organization => _address is { } address && vendors.OrganizationOf(address) is { } name ? [name] : [],
        DerivedSubject.IsLocallyAdministered => _address is { } address ? [address.IsLocallyAdministered ? "true" : "false"] : [],
        DerivedSubject.CompanyIdOwner => _address is { } address && vendors.CompanyIdOwnerOf(address) is { } owner ? [owner] : [],
        DerivedSubject.ManufacturerName => [.. Behind(subject).Select(vendors.CompanyOf).OfType<string>()],
        DerivedSubject.ServiceName => [.. Behind(subject).Select(vendors.ServiceOf).OfType<string>()],
        DerivedSubject.AppearanceName => [.. Behind(subject).SelectMany(vendors.AppearanceOf)],
        DerivedSubject.ClassName => [.. Behind(subject).SelectMany(vendors.ClassOf)],
        DerivedSubject.ReportedMaker or DerivedSubject.ReportedCategory => [.. Behind(subject)],
        _ => [.. device.Values[subject]],
    };

    private IEnumerable<string> Behind(string subject) => DerivedSubject.SourcesOf(subject).SelectMany(key => device.Values[key]);

    /// <summary>Only these radios have IEEE addresses. Other sources invent keys that merely look like one.</summary>
    private static MacAddress? AddressOf(DeviceFacts device) =>
        (device.RadioType == Wifi || device.RadioType.IsDescendantOf(Wifi)
            || device.RadioType == Bluetooth || device.RadioType.IsDescendantOf(Bluetooth))
        && MacAddress.TryParse(device.Identifier, out MacAddress address)
            ? address
            : null;
}
