using System.Text.Json;
using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification.Tests;

/// <summary>
/// Every starter rule has a device that it applies to and one that it only nearly applies to, in rule-fixtures.json. All
/// devices are made up. The organizations are names from the IEEE's list or resemble one.
/// </summary>
public sealed class RuleFixtureTests {
    private static readonly RulePack Pack = RulePackFile.Parse(RulePackFile.ReadStarter(), BuiltInCatalog.Catalog).Value!;

    private static readonly Dictionary<string, Fixture> Fixtures = JsonSerializer
        .Deserialize<Fixture[]>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "rule-fixtures.json")), JsonSerializerOptions.Web)!
        .ToDictionary(f => f.Rule);

    private static readonly CompiledRule[] Compiled =
        [.. Pack.Rules.Select((r, id) => new RuleCompiler(BuiltInCatalog.Catalog).Compile(id, r).Value!)];

    public static TheoryData<string> Rules => [.. Pack.Rules.Select(r => r.Key)];

    [Fact]
    public void Every_rule_has_a_fixture() => Assert.Equal(Pack.Rules.Select(r => r.Key).Order(), Fixtures.Keys.Order());

    [Theory]
    [MemberData(nameof(Rules))]
    public void The_rule_applies_and_shows_what_it_went_by(string key) {
        (DeviceClassification result, Rule rule) = Classify(key, Fixtures[key].Applies);

        RuleHit hit = Assert.Single(rule.Exclusion ? result.Exclusions : result.Hits, h => Pack.Rules[(int)h.RuleId] == rule);
        Assert.NotEmpty(hit.Basis);
        Assert.All(hit.Basis, b => Assert.NotEmpty(b.Values));
        if (rule.Exclusion) {
            Assert.NotEmpty(result.Excluded);
            Assert.DoesNotContain(result.RuleIds, id => Pack.Rules[(int)id].Category == rule.Excludes);
        } else {
            Assert.Equal(rule.Category, Pack.Rules[(int)result.RuleIds[0]].Category);
        }
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public void The_rule_leaves_a_near_miss_alone(string key) {
        (DeviceClassification result, Rule rule) = Classify(key, Fixtures[key].Misses);

        Assert.DoesNotContain(result.Hits.Concat(result.Exclusions).Concat(result.Excluded), h => Pack.Rules[(int)h.RuleId] == rule);
    }

    /// <summary>Gives the organization, if there is one, a block of its own.</summary>
    private static (DeviceClassification Result, Rule Rule) Classify(string key, Device device) {
        VendorDirectory vendors = new(
            device.Org is null ? [] : new Dictionary<string, string> { ["A00001"] = device.Org }, new Dictionary<string, string>());
        RuleSet rules = new(Compiled, vendors);
        RadioTypeCode type = RadioTypeCode.Parse(device.Type);
        Dictionary<string, AttributeDefinition> attributes = BuiltInCatalog.Catalog.EffectiveAttributes(type).ToDictionary(a => a.Key);
        ILookup<string, string> values = (device.Values ?? []).SelectMany(v => v.Value, (v, text) => (v.Key, Text: text))
            .ToLookup(v => v.Key, v => AttributeValue.Normalize(attributes[v.Key], v.Text));

        string address = device.Org is null ? "02:00:00:00:00:01" : "a0:00:01:00:00:01";
        return (rules.Classify(new DeviceFacts(1, type, address, values)), Pack.Rules.Single(r => r.Key == key));
    }

    private sealed record Fixture(string Rule, Device Applies, Device Misses);

    /// <param name="Org">Who registered the device's address. Without it, the address is randomized.</param>
    private sealed record Device(string Type, string? Org, Dictionary<string, string[]>? Values);
}
