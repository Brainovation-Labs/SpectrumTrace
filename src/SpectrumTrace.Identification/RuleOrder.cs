namespace SpectrumTrace.Identification;

/// <summary>
/// Which of several matching rules gives the headline. A rule that rests on what the capturing app reported comes after
/// every other, whatever its author wrote, because nobody can check it. Among the rest, the lowest priority number comes
/// first, then the highest confidence, then the rule's place in its pack.
/// </summary>
internal sealed class RuleOrder : IComparer<CompiledRule> {
    public static RuleOrder Instance { get; } = new();

    public int Compare(CompiledRule? x, CompiledRule? y) {
        if (x is null || y is null) {
            return Comparer<object>.Default.Compare(x, y);
        }

        int order = x.IsReported.CompareTo(y.IsReported);
        order = order != 0 ? order : x.Rule.Priority.CompareTo(y.Rule.Priority);
        order = order != 0 ? order : y.Rule.Confidence.CompareTo(x.Rule.Confidence);
        return order != 0 ? order : x.Id.CompareTo(y.Id);
    }
}
