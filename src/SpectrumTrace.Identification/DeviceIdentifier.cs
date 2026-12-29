using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Identification;

/// <summary>
/// Says what a device is, in one call and without a database. This is the way in for most programs. One that stores its
/// rules, or judges many devices at a time, can use <see cref="RuleCompiler"/> and <see cref="RuleSet"/> directly.
/// </summary>
/// <remarks>It never changes once it exists, so several threads can share one.</remarks>
public sealed class DeviceIdentifier {
    private readonly RadioCatalog _catalog;

    private readonly Dictionary<RadioTypeCode, Dictionary<string, AttributeDefinition>> _attributes;

    /// <summary>What each rule says about a device. The position is the rule's id.</summary>
    private readonly (Rule Rule, RuleCategory Category)[] _known;

    private readonly RuleSet _rules;

    /// <param name="catalog">The radio types and attributes that rules and devices can have.</param>
    /// <param name="packs">
    /// Read with the same catalog. Between equally good rules, those of an earlier pack come first. Packs share categories
    /// by code, and the earliest one to bring a category decides on its name, lane and color.
    /// </param>
    /// <param name="registries">See <see cref="RegistryFile"/>. Rules that need a missing list find nothing.</param>
    /// <exception cref="ArgumentException">A rule doesn't fit the catalog.</exception>
    public DeviceIdentifier(RadioCatalog catalog, IEnumerable<RulePack> packs, IEnumerable<Registry> registries) {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _attributes = catalog.Types.ToDictionary(t => t.Code, t => catalog.EffectiveAttributes(t.Code).ToDictionary(a => a.Key));
        RulePack[] ordered = [.. packs];
        Dictionary<string, RuleCategory> categories =
            ordered.SelectMany(p => p.Categories).DistinctBy(c => c.Code).ToDictionary(c => c.Code);
        _known = [.. ordered.SelectMany(p => p.Rules).Select(r => (r, categories[r.Category]))];

        RuleCompiler compiler = new(catalog);
        _rules = new RuleSet(_known.Select((known, id) => Compile(id, known.Rule)), VendorDirectory.From(registries));

        CompiledRule Compile(int id, Rule rule) {
            Result<CompiledRule> compiled = compiler.Compile(id, rule);
            return compiled.IsSuccess
                ? compiled.Value
                : throw new ArgumentException($"Rule '{rule.Key}': {compiled.Error.Message}", nameof(packs));
        }
    }

    /// <summary>Uses the built-in catalog and the rules that come with this library.</summary>
    /// <param name="registries">Many of these rules need the IEEE's list MA-L. MA-M, MA-S and IAB can add makers.</param>
    public static DeviceIdentifier WithStarterRules(params IEnumerable<Registry> registries) => new(
        BuiltInCatalog.Catalog, [RulePackFile.Parse(RulePackFile.ReadStarter(), BuiltInCatalog.Catalog).Value!], registries);

    /// <param name="radioType">A type from the catalog, such as <c>wifi</c> or <c>bluetooth.ble</c>.</param>
    /// <param name="address">In any common notation. If it is missing or can't be one, only the values count.</param>
    /// <param name="values">What is known by attribute key, such as <c>wifi.ssid</c>. A key can appear more than once.</param>
    /// <returns>Everything the device was recognized as, the headline first. Empty when no rule applies.</returns>
    /// <exception cref="ArgumentException">The catalog doesn't have this radio type, or the type not this attribute.</exception>
    public IReadOnlyList<DeviceMatch> Identify(string radioType, string? address, IEnumerable<KeyValuePair<string, string>>? values = null) {
        if (RadioTypeCode.TryParse(radioType) is not { } type
            || _catalog.Find(type) is not { } radio) {
            throw new ArgumentException($"There is no radio type '{radioType}'.", nameof(radioType));
        }

        Dictionary<string, AttributeDefinition> attributes = _attributes[type];

        // A placeholder such as 00:00:00:00:00:00 must not count as an address: its block has a registered owner.
        string identifier = radio.TryIdentify(address, out DeviceIdentity? identity) && identity is not null
            ? identity.Identifier
            : string.Empty;
        DeviceFacts facts = new(0, type, identifier, (values ?? []).ToLookup(v => v.Key, v => AttributeValue.Normalize(Find(v.Key), v.Value)));
        return [.. _rules.Classify(facts).Hits.Select(h => new DeviceMatch(_known[h.RuleId].Rule, _known[h.RuleId].Category, h.Basis))];

        AttributeDefinition Find(string key) => attributes.GetValueOrDefault(key)
            ?? throw new ArgumentException($"The radio type '{radioType}' has no attribute '{key}'.", nameof(values));
    }
}
