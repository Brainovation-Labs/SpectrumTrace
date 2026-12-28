using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification;

/// <summary>What is known about a device.</summary>
/// <param name="Values">The device's values by attribute key, in their canonical spelling.</param>
public sealed record DeviceFacts(long Id, RadioTypeCode RadioType, string Identifier, ILookup<string, string> Values);

/// <summary>The values of one subject that made a condition hold.</summary>
/// <param name="Subject">As in <see cref="RuleCondition.Subject"/>.</param>
public sealed record MatchedValues(string Subject, IReadOnlyList<string> Values);

/// <summary>A rule that applies to a device.</summary>
/// <param name="Basis">What it found, by condition. Conditions that rule something out have no entry.</param>
public sealed record RuleHit(long RuleId, IReadOnlyList<MatchedValues> Basis);

/// <param name="Hits">Every rule that counts, the headline first.</param>
public sealed record DeviceClassification(long DeviceId, IReadOnlyList<RuleHit> Hits) {
    public IReadOnlyList<long> RuleIds => [.. Hits.Select(h => h.RuleId)];

    /// <summary>The exclusions that apply.</summary>
    public IReadOnlyList<RuleHit> Exclusions { get; init; } = [];

    /// <summary>Rules that would have counted if it weren't for the exclusions.</summary>
    public IReadOnlyList<RuleHit> Excluded { get; init; } = [];
}

/// <summary>
/// All rules in force at one moment. The idea of telling notable devices apart by combining address blocks, Bluetooth
/// numbers and names follows wardrive-go by RocketGod (https://github.com/RocketGod-git/wardrive-go). This is an
/// independent implementation that uses neither its code nor its lists; see THIRD-PARTY-NOTICES.md.
/// </summary>
/// <remarks>Threads can share it.</remarks>
public sealed class RuleSet {
    private readonly VendorDirectory _vendors;
    private readonly CompiledRule[] _rules;
    private readonly RuleIndex _index;

    public RuleSet(IEnumerable<CompiledRule> rules, VendorDirectory vendors) {
        _vendors = vendors;
        _rules = [.. rules.Order(RuleOrder.Instance)];
        _index = new RuleIndex(_rules);
        AttributeKeys =
        [
            .. _rules.SelectMany(r => r.When.Parts)
                .SelectMany(c => c.Attribute is null ? DerivedSubject.SourcesOf(c.Subject) : [c.Subject]).Distinct(),
        ];
    }

    /// <summary>The attributes the rules need to see. Nothing else has to be collected about a device.</summary>
    public IReadOnlyList<string> AttributeKeys { get; }

    public DeviceClassification Classify(DeviceFacts device) {
        ArgumentNullException.ThrowIfNull(device);
        DeviceView view = new(device, _vendors);
        List<CompiledRule> applying = [];
        foreach (int position in _index.Find(view)) {
            CompiledRule rule = _rules[position];
            if (rule.Covers(device.RadioType) && rule.When.Holds(view)) {
                applying.Add(rule);
            }
        }

        if (applying.Count == 0) {
            return new DeviceClassification(device.Id, []);
        }

        CompiledRule[] exclusions = [.. applying.Where(r => r.Rule.Exclusion)];
        ILookup<bool, CompiledRule> others = applying.Where(r => !r.Rule.Exclusion)
            .ToLookup(r => Array.Exists(exclusions, e => e.Rule.Excludes is null || e.Rule.Excludes == r.Rule.Category));
        return new DeviceClassification(device.Id, Hits(others[false])) {
            Exclusions = Hits(exclusions),
            Excluded = Hits(others[true]),
        };

        RuleHit[] Hits(IEnumerable<CompiledRule> found) => [.. found.Select(r => new RuleHit(r.Id, [.. r.When.Basis(view)]))];
    }
}
