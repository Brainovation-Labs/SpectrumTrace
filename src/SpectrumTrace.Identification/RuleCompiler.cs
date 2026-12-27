using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification;

/// <summary>Turns rules into something that can be run, and says what is wrong with those that can't be.</summary>
public sealed class RuleCompiler(RadioCatalog catalog) {
    private readonly Dictionary<string, AttributeDefinition> _attributes =
        catalog.Types.SelectMany(t => catalog.EffectiveAttributes(t.Code)).DistinctBy(a => a.Key).ToDictionary(a => a.Key);

    public Result<CompiledRule> Compile(long id, Rule rule) {
        ArgumentNullException.ThrowIfNull(rule);
        RadioTypeCode? scope = null;
        if (rule.RadioType is not null) {
            scope = RadioTypeCode.TryParse(rule.RadioType);
            if (scope is null || catalog.Find(scope) is null) {
                return new Error($"there is no radio type '{rule.RadioType}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(rule.Key) || string.IsNullOrWhiteSpace(rule.Label)) {
            return new Error("a rule needs a key and a label.");
        }

        if (rule.Confidence is not (>= 0 and <= 1)) {
            return new Error("the confidence must be between 0 and 1.");
        }

        if (rule.Excludes is not null && !rule.Exclusion) {
            return new Error("only an exclusion can exclude a category.");
        }

        if (rule.When.Count == 0) {
            return new Error("a rule needs at least one condition.");
        }

        List<CompiledCondition> conditions = [];
        foreach (RuleCondition condition in rule.When) {
            Result<CompiledCondition> compiled = Compile(condition);
            if (!compiled.IsSuccess) {
                return compiled.Error;
            }

            conditions.Add(compiled.Value);
        }

        return new CompiledRule(id, rule, scope, conditions);
    }

    private static bool IsNumeric(AttributeDefinition? attribute) =>
        attribute?.DataType is AttributeDataType.Integer or AttributeDataType.Real or AttributeDataType.Instant;

    private static bool IsText(AttributeDefinition? attribute) => attribute?.DataType is null or AttributeDataType.String;

    private static string? Text(JsonElement? value) => value?.ValueKind switch {
        JsonValueKind.String => value.Value.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.Value.GetRawText(),
        _ => null,
    };

    private Result<CompiledCondition> Compile(RuleCondition condition) {
        AttributeDefinition? attribute = null;
        if (!DerivedSubject.All.Contains(condition.Subject) && !_attributes.TryGetValue(condition.Subject, out attribute)) {
            return new Error($"there is nothing called '{condition.Subject}' to test.");
        }

        Result<Func<string, bool>> test = condition.Op switch {
            ConditionOperator.Empty or ConditionOperator.NotEmpty => condition.Value is null or { ValueKind: JsonValueKind.Null }
                ? (Func<string, bool>)(value => value.Length > 0)
                : new Error($"'{condition.Subject}' is tested for being empty, so it takes no value."),
            ConditionOperator.Eq => OneOf(attribute, condition.Subject, [condition.Value]),
            ConditionOperator.In => condition.Value is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0
                ? OneOf(attribute, condition.Subject, list.EnumerateArray().Select(v => (JsonElement?)v))
                : new Error($"'{condition.Subject}' needs a list of values."),
            ConditionOperator.Range => Between(attribute, condition),
            _ => TextTest(attribute, condition),
        };

        return test.IsSuccess
            ? new CompiledCondition(condition.Subject, attribute, test.Value, condition.Negate ^ (condition.Op == ConditionOperator.Empty))
            : test.Error;
    }

    /// <summary>Compares in the canonical spelling, so that a short UUID finds its long form.</summary>
    private static Result<Func<string, bool>> OneOf(AttributeDefinition? attribute, string subject, IEnumerable<JsonElement?> values) {
        HashSet<string> wanted = new(IsText(attribute) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (JsonElement? value in values) {
            string? text = Text(value);
            if (text is not null && attribute is not null) {
                text = AttributeValue.TryParse(attribute, text, out AttributeValue canonical) ? canonical.Text : null;
            }

            if (text is null) {
                return new Error($"{(value is null ? "a missing value" : value.Value.GetRawText())} can't be compared with '{subject}'.");
            }

            wanted.Add(text);
        }

        return (Func<string, bool>)wanted.Contains;
    }

    private static Result<Func<string, bool>> Between(AttributeDefinition? attribute, RuleCondition condition) {
        if (!IsNumeric(attribute)) {
            return new Error($"'{condition.Subject}' isn't a number, so it has no range.");
        }

        if (condition.Value is not { ValueKind: JsonValueKind.Array } range || range.GetArrayLength() != 2
            || range.EnumerateArray().Any(v => v.ValueKind is not (JsonValueKind.Number or JsonValueKind.Null))) {
            return new Error($"the range of '{condition.Subject}' needs two numbers, of which one may be null.");
        }

        double minimum = range[0].ValueKind == JsonValueKind.Null ? double.NegativeInfinity : range[0].GetDouble();
        double maximum = range[1].ValueKind == JsonValueKind.Null ? double.PositiveInfinity : range[1].GetDouble();
        return (Func<string, bool>)(value =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && number >= minimum && number <= maximum);
    }

    private static Result<Func<string, bool>> TextTest(AttributeDefinition? attribute, RuleCondition condition) {
        if (condition.Value is not { ValueKind: JsonValueKind.String } value || value.GetString() is not { Length: > 0 } text) {
            return new Error($"'{condition.Subject}' needs a text to look for.");
        }

        if (IsNumeric(attribute)) {
            return new Error($"'{condition.Subject}' is a number, so it can't be searched as text.");
        }

        if (condition.Op == ConditionOperator.Regex) {
            try {
                // Names are chosen by strangers and patterns come from files. This engine takes linear time whatever
                // the two are, so neither can make an import hang.
                return (Func<string, bool>)new Regex(text, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant).IsMatch;
            } catch (Exception e) when (e is ArgumentException or NotSupportedException) {
                return new Error($"the pattern for '{condition.Subject}' can't be used. {e.Message}");
            }
        }

        return condition.Op == ConditionOperator.Prefix
            ? (Func<string, bool>)(candidate => candidate.StartsWith(text, StringComparison.OrdinalIgnoreCase))
            : (Func<string, bool>)(candidate => candidate.Contains(text, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record CompiledCondition(string Subject, AttributeDefinition? Attribute, Func<string, bool> Test, bool Negate) {
    public bool Holds(IReadOnlyList<string> values) => values.Any(Test) != Negate;
}

public sealed record CompiledRule(long Id, Rule Rule, RadioTypeCode? Scope, IReadOnlyList<CompiledCondition> Conditions) {
    public bool Covers(RadioTypeCode type) => Scope is null || type == Scope || type.IsDescendantOf(Scope);
}
