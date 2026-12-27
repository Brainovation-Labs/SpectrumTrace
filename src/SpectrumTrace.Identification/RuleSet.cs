using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Identification;

/// <summary>What is known about a device.</summary>
/// <param name="Values">The device's values by attribute key, in their canonical spelling.</param>
public sealed record DeviceFacts(long Id, RadioTypeCode RadioType, string Identifier, ILookup<string, string> Values);

/// <param name="RuleIds">Every rule that applies, the headline first.</param>
public sealed record DeviceClassification(long DeviceId, IReadOnlyList<long> RuleIds);

/// <summary>
/// All rules in force at one moment. The idea of telling notable devices apart by combining address blocks, Bluetooth
/// numbers and names follows wardrive-go by RocketGod (https://github.com/RocketGod-git/wardrive-go). This is an
/// independent implementation that uses neither its code nor its lists; see THIRD-PARTY-NOTICES.md.
/// </summary>
public sealed class RuleSet {
    private static readonly RadioTypeCode Wifi = RadioTypeCode.Parse("wifi");
    private static readonly RadioTypeCode Bluetooth = RadioTypeCode.Parse("bluetooth");

    private readonly VendorDirectory _vendors;
    private readonly CompiledRule[] _exclusions;
    private readonly CompiledRule[] _rules;

    public RuleSet(IEnumerable<CompiledRule> rules, VendorDirectory vendors) {
        _vendors = vendors;
        CompiledRule[] ordered =
            [.. rules.OrderBy(r => r.Rule.Priority).ThenByDescending(r => r.Rule.Confidence).ThenBy(r => r.Id)];
        _exclusions = [.. ordered.Where(r => r.Rule.Exclusion)];
        _rules = [.. ordered.Where(r => !r.Rule.Exclusion)];
        Subjects = [.. ordered.SelectMany(r => r.Conditions).Select(c => c.Subject).Distinct()];
        AttributeKeys =
        [
            .. ordered.SelectMany(r => r.Conditions)
                .SelectMany(c => c.Attribute is null ? DerivedSubject.SourcesOf(c.Subject) : [c.Subject]).Distinct(),
        ];
    }

    /// <summary>The attributes the rules need to see. Nothing else has to be collected about a device.</summary>
    public IReadOnlyList<string> AttributeKeys { get; }

    private IReadOnlyList<string> Subjects { get; }

    public DeviceClassification Classify(DeviceFacts device) {
        ArgumentNullException.ThrowIfNull(device);
        Dictionary<string, IReadOnlyList<string>> values = Subjects.ToDictionary(s => s, s => ValuesOf(s, device));

        HashSet<string> excluded = [];
        foreach (CompiledRule exclusion in _exclusions.Where(Applies)) {
            if (exclusion.Rule.Excludes is not { } category) {
                return new DeviceClassification(device.Id, []);
            }

            excluded.Add(category);
        }

        return new DeviceClassification(
            device.Id, [.. _rules.Where(r => !excluded.Contains(r.Rule.Category)).Where(Applies).Select(r => r.Id)]);

        bool Applies(CompiledRule rule) =>
            rule.Covers(device.RadioType) && rule.Conditions.All(c => c.Holds(values[c.Subject]));
    }

    private IReadOnlyList<string> ValuesOf(string subject, DeviceFacts device) => subject switch {
        DerivedSubject.Identifier => [device.Identifier],
        DerivedSubject.Oui => AddressOf(device) is { IsLocallyAdministered: false } address ? [address.Oui] : [],
        DerivedSubject.Organization => AddressOf(device) is { } address && _vendors.OrganizationOf(address) is { } name ? [name] : [],
        DerivedSubject.IsLocallyAdministered => AddressOf(device) is { } address ? [address.IsLocallyAdministered ? "true" : "false"] : [],
        DerivedSubject.ManufacturerName => [.. ValuesBehind(subject, device).Select(_vendors.CompanyOf).OfType<string>()],
        DerivedSubject.ReportedMaker or DerivedSubject.ReportedCategory => [.. ValuesBehind(subject, device)],
        _ => [.. device.Values[subject]],
    };

    private static IEnumerable<string> ValuesBehind(string subject, DeviceFacts device) =>
        DerivedSubject.SourcesOf(subject).SelectMany(key => device.Values[key]);

    /// <summary>Only these radios have IEEE addresses. Other sources invent keys that merely look like one.</summary>
    private static MacAddress? AddressOf(DeviceFacts device) =>
        (device.RadioType == Wifi || device.RadioType.IsDescendantOf(Wifi)
            || device.RadioType == Bluetooth || device.RadioType.IsDescendantOf(Bluetooth))
        && MacAddress.TryParse(device.Identifier, out MacAddress address)
            ? address
            : null;
}
