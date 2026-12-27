namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// The permanent name of a radio type, written as a dotted path from its root (<c>bluetooth.ble</c>).
/// </summary>
public sealed record RadioTypeCode {
    private RadioTypeCode(string value) => Value = value;

    public string Value { get; }

    /// <summary>The code of the parent type, or null for a root type.</summary>
    public RadioTypeCode? Parent =>
        Value.LastIndexOf('.') is int dot and > 0 ? new RadioTypeCode(Value[..dot]) : null;

    public static RadioTypeCode? TryParse(string? text) =>
        text is not null && text.Split('.').All(CatalogCode.IsValidSegment) ? new RadioTypeCode(text) : null;

    public static RadioTypeCode Parse(string text) =>
        TryParse(text) ?? throw new FormatException($"'{text}' is not a valid radio type code.");

    /// <summary>True for strict descendants only; a code is not its own descendant.</summary>
    public bool IsDescendantOf(RadioTypeCode other) {
        ArgumentNullException.ThrowIfNull(other);
        return Value.StartsWith(other.Value + ".", StringComparison.Ordinal);
    }

    /// <summary>True when one of the two codes is an ancestor of the other, or they are the same.</summary>
    public bool IsOnSamePathAs(RadioTypeCode other) {
        ArgumentNullException.ThrowIfNull(other);
        return this == other || IsDescendantOf(other) || other.IsDescendantOf(this);
    }

    public override string ToString() => Value;
}
