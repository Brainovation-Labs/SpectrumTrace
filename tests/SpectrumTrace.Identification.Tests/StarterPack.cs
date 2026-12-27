using System.Text.Json;

namespace SpectrumTrace.Identification.Tests;

/// <summary>Rule packs that several tests use.</summary>
internal static class StarterPack {
    /// <summary>
    /// Somebody's own pack that uses a starter category, but calls it something else and takes one network out of it.
    /// </summary>
    public const string Neighbor =
        """
        {
          "code": "own", "name": "Own", "version": 1,
          "categories": [{ "code": "hotspot", "name": "Another name", "lane": "other" }],
          "rules": [
            { "key": "lobby", "category": "hotspot", "label": "Lobby network",
              "when": [{ "subject": "wifi.ssid", "op": "eq", "value": "Lobby" }] },
            { "key": "kim", "category": "hotspot", "label": "Kim's tablet, not a phone", "exclusion": true, "excludes": "hotspot",
              "when": [{ "subject": "wifi.ssid", "op": "eq", "value": "Kim's iPhone" }] }
          ]
        }
        """;

    /// <summary>The makers that the rules about Wardrive Go's verdicts know by their full names.</summary>
    public static IEnumerable<string> ReportedMakers(RulePack pack) => pack.Rules.SelectMany(r => r.When)
        .Where(c => c is { Subject: DerivedSubject.ReportedMaker, Negate: false, Op: ConditionOperator.Eq or ConditionOperator.In })
        .SelectMany<RuleCondition, JsonElement>(c => c.Value is { ValueKind: JsonValueKind.Array } list ? [.. list.EnumerateArray()] : [c.Value!.Value])
        .Select(v => v.GetString()!);
}
