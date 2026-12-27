namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// The radio types that a program works with: the built-in ones, and those its user has defined. It never changes, so
/// threads can share it. <see cref="With"/> makes another one.
/// </summary>
public sealed class RadioCatalog {
    private readonly RadioType[] _ordered;
    private readonly Dictionary<RadioTypeCode, RadioType> _types;
    private readonly Dictionary<string, RadioType> _bySourceName;

    internal RadioCatalog(IReadOnlyList<RadioType> types) {
        if (Check(types) is { } error) {
            throw new ArgumentException(error.Message, nameof(types));
        }

        _ordered = [.. types];
        _types = types.ToDictionary(t => t.Code);
        _bySourceName = types.SelectMany(t => t.SourceNames.Select(n => (Name: n, Type: t)))
            .ToDictionary(n => n.Name, n => n.Type, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>In the order in which to list them.</summary>
    public IReadOnlyList<RadioType> Types => _ordered;

    public IEnumerable<RadioType> Roots => _ordered.Where(t => t.Code.Parent is null);

    public RadioType? Find(RadioTypeCode code) => _types.GetValueOrDefault(code);

    public IEnumerable<RadioType> ChildrenOf(RadioTypeCode code) {
        ArgumentNullException.ThrowIfNull(code);
        return _ordered.Where(t => t.Code.Parent == code);
    }

    /// <summary>
    /// The type that a capture file means by its word for a radio, such as <c>WIFI</c> or <c>IEEE802.11/Wi-Fi AP</c>. If
    /// the whole isn't known, the part before the slash counts.
    /// </summary>
    /// <returns><see cref="BuiltInCatalog.Other"/> when no type has the name.</returns>
    public RadioType FromSource(string? name) {
        string text = name?.Trim() ?? string.Empty;
        return _bySourceName.GetValueOrDefault(text)
            ?? _bySourceName.GetValueOrDefault(text.Split('/')[0])
            ?? BuiltInCatalog.Other;
    }

    /// <summary>
    /// Every attribute valid for a type: those inherited from the types above it (root first), then its own.
    /// </summary>
    public IReadOnlyList<AttributeDefinition> EffectiveAttributes(RadioTypeCode code) {
        Stack<RadioType> path = [];
        for (RadioTypeCode? current = code; current is not null; current = current.Parent) {
            if (Find(current) is { } type) {
                path.Push(type);
            }
        }

        return [.. path.SelectMany(t => t.Attributes)];
    }

    /// <summary>
    /// A catalog with these custom types in place of the ones that this catalog has. It is refused if two types have the
    /// same code, or claim the same source name.
    /// </summary>
    public Result<RadioCatalog> With(IEnumerable<CustomRadioType> customTypes) {
        List<RadioType> types = [.. _ordered.Where(t => t is not CustomRadioType)];
        types.InsertRange(types.FindIndex(t => t is CustomRadioGroup) + 1, customTypes);
        return Check(types) is { } error ? error : new RadioCatalog(types);
    }

    private static Error? Check(IReadOnlyList<RadioType> types) {
        HashSet<RadioTypeCode> codes = [];
        Dictionary<string, RadioType> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (RadioType type in types) {
            if (!codes.Add(type.Code)) {
                return new Error($"There are two radio types '{type.Code}'.");
            }

            if (type.Code.Parent is { } parent && !codes.Contains(parent)) {
                return new Error($"The radio type '{type.Code}' has no parent in the catalog.");
            }

            foreach (string name in type.SourceNames) {
                if (!names.TryAdd(name, type)) {
                    return new Error($"The source name '{name}' of '{type.DisplayName}' already belongs to '{names[name].DisplayName}'.");
                }
            }
        }

        return null;
    }
}
