namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// An immutable snapshot of the radio types and their attributes at one catalog version.
/// It answers tree questions in memory and holds the rules for extending the tree.
/// </summary>
public sealed class RadioCatalog {
    private readonly Dictionary<RadioTypeCode, RadioType> _types;
    private readonly ILookup<RadioTypeCode, AttributeDefinition> _declared;
    private readonly ILookup<string, RadioType> _childrenByParent;

    public RadioCatalog(long version, IEnumerable<RadioType> types, IEnumerable<AttributeDefinition> attributes) {
        Version = version;
        _types = types.ToDictionary(t => t.Code);
        _declared = attributes.ToLookup(a => a.DeclaredOn);
        _childrenByParent = _types.Values
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Code.Value, StringComparer.Ordinal)
            .ToLookup(t => t.Code.Parent?.Value ?? string.Empty);

        if (_types.Values.FirstOrDefault(t => t.Code.Parent is { } p && !_types.ContainsKey(p)) is { } orphan) {
            throw new InvalidOperationException($"Radio type '{orphan.Code}' has no parent in the catalog.");
        }
    }

    public long Version { get; }

    public IReadOnlyCollection<RadioType> Types => _types.Values;

    public IEnumerable<RadioType> Roots => _childrenByParent[string.Empty];

    public RadioType? Find(RadioTypeCode code) => _types.GetValueOrDefault(code);

    public IEnumerable<RadioType> ChildrenOf(RadioTypeCode code) {
        ArgumentNullException.ThrowIfNull(code);
        return _childrenByParent[code.Value];
    }

    /// <summary>
    /// Every attribute valid for a type: those inherited from its ancestors (root first), then its own.
    /// </summary>
    public IReadOnlyList<AttributeDefinition> EffectiveAttributes(RadioTypeCode code) {
        Stack<RadioTypeCode> path = [];
        for (RadioTypeCode? current = code; current is not null; current = current.Parent) {
            path.Push(current);
        }

        return [.. path.SelectMany(p => _declared[p]
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Code, StringComparer.Ordinal))];
    }

    /// <summary>
    /// The attribute that would make <paramref name="attributeCode"/> ambiguous if it were declared on
    /// <paramref name="on"/>. Both directions matter: an ancestor's attribute would be shadowed, and a
    /// descendant's attribute would start shadowing the new one.
    /// </summary>
    public AttributeDefinition? FindConflict(RadioTypeCode on, string attributeCode) =>
        _declared
            .Where(group => group.Key.IsOnSamePathAs(on))
            .SelectMany(group => group)
            .FirstOrDefault(a => a.Code == attributeCode);
}
