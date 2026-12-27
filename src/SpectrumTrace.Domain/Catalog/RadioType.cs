namespace SpectrumTrace.Domain.Catalog;

public sealed record RadioType(
    long Id,
    RadioTypeCode Code,
    string DisplayName,
    string? Description,
    bool IsAssignable,
    bool VisibleByDefault,
    string? MapColor,
    int SortOrder,
    bool IsSystem,
    bool IsDeprecated);

public sealed record AttributeDefinition(
    long Id,
    RadioTypeCode DeclaredOn,
    string Code,
    string DisplayName,
    string? Description,
    AttributeDataType DataType,
    string? Unit,
    AttributeScope Scope,
    AttributeCardinality Cardinality,
    AttributeHistoryMode HistoryMode,
    bool IsSearchable,
    bool IsFilterable,
    int SortOrder,
    bool IsSystem,
    bool IsDeprecated,
    IReadOnlyList<AttributeEnumValue> EnumValues) {
    /// <summary>The full name, for example <c>bluetooth.ble.service_uuid</c>.</summary>
    public string Key => $"{DeclaredOn}.{Code}";
}

public sealed record AttributeEnumValue(string Value, string Label);
