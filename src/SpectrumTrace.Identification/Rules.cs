using System.Text.Json;

namespace SpectrumTrace.Identification;

/// <summary>What a category means to somebody looking at a map.</summary>
public enum CategoryLane {
    Surveillance,
    Tracking,
    Attack,
    Infrastructure,
    Consumer,
    Other,
}

public enum ConditionOperator {
    Eq,
    In,
    Prefix,
    Contains,
    Regex,
    Empty,
    NotEmpty,

    /// <summary>Between two numbers, both included. Either may be null, which leaves that side open.</summary>
    Range,
}

/// <summary>
/// One test of a device. When a subject has several values, one that passes is enough; negated, none may pass.
/// </summary>
/// <param name="Subject">The key of a catalog attribute, or one of <see cref="DerivedSubject"/>.</param>
/// <param name="Value">What to compare with, in the form the operator expects.</param>
public sealed record RuleCondition(string Subject, ConditionOperator Op, JsonElement? Value = null, bool Negate = false);

/// <summary>Says what a device is when all of its conditions hold. Alternatives are separate rules.</summary>
/// <param name="Key">Identifies the rule within its pack, so that a new version can replace it.</param>
/// <param name="RadioType">Limits the rule to a radio type and its subtypes.</param>
/// <param name="Priority">Among the rules that match a device, the lowest gives the headline.</param>
/// <param name="Exclusion">Takes a category away from the devices it matches, instead of adding one.</param>
/// <param name="Excludes">For exclusions, the category taken away; null means all of them.</param>
public sealed record Rule(
    string Key,
    string Category,
    string Label,
    IReadOnlyList<RuleCondition> When,
    string? RadioType = null,
    int Priority = 100,
    double Confidence = 0.8,
    bool Exclusion = false,
    string? Excludes = null,
    string? Notes = null);

public sealed record RuleCategory(string Code, string Name, CategoryLane Lane, string? Color = null);

/// <summary>A set of rules that is loaded, updated and removed together.</summary>
/// <param name="License">Preferably an SPDX identifier.</param>
/// <param name="Source">Where the pack comes from, for attribution.</param>
public sealed record RulePack(
    string Code,
    string Name,
    int Version,
    IReadOnlyList<RuleCategory> Categories,
    IReadOnlyList<Rule> Rules,
    string? License = null,
    string? Source = null);
