namespace SpectrumTrace.Identification;

/// <summary>One thing that a device was recognized as.</summary>
/// <param name="Rule">The rule that recognized it.</param>
/// <param name="Basis">The device's own values that the rule went by.</param>
public sealed record DeviceMatch(Rule Rule, RuleCategory Category, IReadOnlyList<MatchedValues> Basis) {
    public string Label => Rule.Label;

    /// <summary>From 0 to 1. This is what the rule's author estimated, not a measured hit rate.</summary>
    public double Confidence => Rule.Confidence;

    public IReadOnlyList<EvidenceKind> Evidence => Identification.Evidence.Of(Rule.When);
}
