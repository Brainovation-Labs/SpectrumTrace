using System.Text.RegularExpressions;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>What a <see cref="CustomRadioType"/> is made from. A program can store it in its own database.</summary>
/// <param name="Key">
/// Its permanent name: small letters, digits and underscores, beginning with a letter. The type's code is this after
/// <c>custom.</c>, so it can never clash with a type that a later version of this library brings.
/// </param>
/// <param name="MapColor">Like <c>#2F80ED</c>.</param>
/// <param name="SourceNames">The words that capture files use for this radio. See <see cref="RadioType.SourceNames"/>.</param>
public sealed record CustomRadioDefinition(
    string Key, string DisplayName, string MapColor, IReadOnlyList<string> SourceNames, IReadOnlyList<CustomFieldDefinition> Fields,
    string? Description = null, bool VisibleByDefault = true);

/// <param name="Key">Spelled like the key of a radio.</param>
/// <param name="EnumValues">Needed for the type <see cref="AttributeDataType.Enum"/>, and only there.</param>
public sealed record CustomFieldDefinition(
    string Key, string DisplayName, AttributeDataType DataType, AttributeScope Scope = AttributeScope.Device,
    bool HasSeveralValues = false, bool IsSearchable = false, string? Unit = null, IReadOnlyList<AttributeEnumValue>? EnumValues = null);

/// <summary>
/// A radio type that a program's user has defined. It knows nothing special about its devices: their identifiers are taken
/// as they are, and frequencies aren't turned into channels.
/// </summary>
public sealed partial class CustomRadioType : RadioType {
    internal const string Root = "custom";

    private CustomRadioType(CustomRadioDefinition definition)
        : base($"{Root}.{definition.Key}", definition.DisplayName.Trim(), definition.MapColor.ToUpperInvariant()) {
        Definition = definition;
        Description = definition.Description;
        VisibleByDefault = definition.VisibleByDefault;
        SourceNames = [.. definition.SourceNames.Select(n => n.Trim())];
        foreach (CustomFieldDefinition field in definition.Fields) {
            Add(field.Key, field.DisplayName.Trim(), field.DataType, field.Scope, field.HasSeveralValues, searchable: field.IsSearchable,
                unit: field.Unit, values: (field.EnumValues ?? []).Select(v => (v.Value, v.Label)));
        }
    }

    public CustomRadioDefinition Definition { get; }

    /// <summary>Makes the type, or says what is wrong with its definition.</summary>
    public static Result<CustomRadioType> Create(CustomRadioDefinition definition) {
        ArgumentNullException.ThrowIfNull(definition);
        return Check(definition) is { } error ? error : new CustomRadioType(definition);
    }

    private static Error? Check(CustomRadioDefinition definition) {
        if (!CatalogCode.IsValidSegment(definition.Key)) {
            return new Error($"'{definition.Key}' can't be the key of a radio type.", nameof(definition.Key));
        }

        if (string.IsNullOrWhiteSpace(definition.DisplayName)) {
            return new Error("The radio type needs a name.", nameof(definition.DisplayName));
        }

        if (!Color().IsMatch(definition.MapColor)) {
            return new Error($"'{definition.MapColor}' is not a color like #2F80ED.", nameof(definition.MapColor));
        }

        return definition.SourceNames.Any(string.IsNullOrWhiteSpace)
            ? new Error("A source name is empty.", nameof(definition.SourceNames))
            : definition.Fields.Select(Check).FirstOrDefault(e => e is not null)
                ?? (definition.Fields.CountBy(f => f.Key).FirstOrDefault(c => c.Value > 1).Key is { } twice
                    ? new Error($"There are two fields '{twice}'.", nameof(definition.Fields))
                    : null);
    }

    private static Error? Check(CustomFieldDefinition field) {
        const string Fields = nameof(CustomRadioDefinition.Fields);
        IReadOnlyList<AttributeEnumValue> values = field.EnumValues ?? [];
        return !CatalogCode.IsValidSegment(field.Key) ? new Error($"'{field.Key}' can't be the key of a field.", Fields)
            : string.IsNullOrWhiteSpace(field.DisplayName) ? new Error($"The field '{field.Key}' needs a name.", Fields)
            : !Enum.IsDefined(field.DataType) || !Enum.IsDefined(field.Scope) ? new Error($"The field '{field.Key}' has an unknown type.", Fields)
            : (field.DataType == AttributeDataType.Enum) != values.Count > 0
                ? new Error($"The field '{field.Key}' must have a list of values if it is an Enum, and only then.", Fields)
            : values.Any(v => string.IsNullOrWhiteSpace(v.Value)) || values.DistinctBy(v => v.Value).Count() != values.Count
                ? new Error($"The field '{field.Key}' has an empty value, or one twice.", Fields)
            : null;
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex Color();
}

/// <summary>Only groups the types that users have defined.</summary>
internal sealed class CustomRadioGroup : RadioType {
    public CustomRadioGroup() : base(CustomRadioType.Root, "Custom", "#7A869A") => IsAssignable = false;
}
