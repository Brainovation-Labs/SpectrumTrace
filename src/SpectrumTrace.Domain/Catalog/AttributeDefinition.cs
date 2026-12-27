namespace SpectrumTrace.Domain.Catalog;

/// <summary>Something that can be known about the devices of a radio type.</summary>
/// <param name="DeclaredOn">The type that has it. The types below that one have it, too.</param>
/// <param name="Unit">What a number counts, for example <c>MHz</c>.</param>
/// <param name="Format">How a program may show the value, for example <c>company_name</c> for the number of a company.</param>
public sealed record AttributeDefinition(
    RadioTypeCode DeclaredOn,
    string Code,
    string DisplayName,
    AttributeDataType DataType,
    AttributeScope Scope = AttributeScope.Device,
    AttributeCardinality Cardinality = AttributeCardinality.Single,
    AttributeHistoryMode HistoryMode = AttributeHistoryMode.Latest,
    bool IsSearchable = false,
    string? Unit = null,
    string? Format = null,
    string? Description = null) {
    /// <summary>The values that are allowed. Only for the type <see cref="AttributeDataType.Enum"/>.</summary>
    public IReadOnlyList<AttributeEnumValue> EnumValues { get; init; } = [];

    /// <summary>The full name, for example <c>bluetooth.ble.service_uuid</c>.</summary>
    public string Key => $"{DeclaredOn}.{Code}";
}

public sealed record AttributeEnumValue(string Value, string Label);
