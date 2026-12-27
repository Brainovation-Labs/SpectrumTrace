using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>
/// A kind of radio: what it is called, what can be known about its devices, and how they are told apart. Each kind has a
/// class of its own that adds what is particular to it.
/// </summary>
/// <remarks>
/// One object stands for all devices of its type, and it never changes, so threads can share it. Types are the same when
/// their <see cref="Code"/> is.
/// </remarks>
public abstract class RadioType {
    private readonly List<AttributeDefinition> _attributes = [];

    private protected RadioType(string code, string displayName, string mapColor) {
        Code = RadioTypeCode.Parse(code);
        DisplayName = displayName;
        MapColor = mapColor;
    }

    public RadioTypeCode Code { get; }

    public string DisplayName { get; }

    /// <summary>Like <c>#2F80ED</c>.</summary>
    public string MapColor { get; }

    public string? Description { get; private protected init; }

    /// <summary>False for a type that only groups the ones below it. No device has such a type.</summary>
    public bool IsAssignable { get; private protected init; } = true;

    /// <summary>A suggestion for maps and lists, so that rare radios don't get in the way.</summary>
    public bool VisibleByDefault { get; private protected init; }

    /// <summary>
    /// No capture with such devices was available to check the type with. It was written from descriptions, and tested
    /// with made-up data only.
    /// </summary>
    public bool IsExperimental { get; private protected init; }

    /// <summary>
    /// The words that capture files use for this type. One with a slash, such as <c>BLUETOOTH/BTLE</c>, is more specific
    /// than one without. Upper and lower case make no difference.
    /// </summary>
    public IReadOnlyList<string> SourceNames { get; private protected init; } = [];

    /// <summary>What this type adds to the attributes of the types above it.</summary>
    public IReadOnlyList<AttributeDefinition> Attributes => _attributes;

    /// <summary>Works out what identifies a device of this type.</summary>
    /// <param name="identifier">As the source gave it.</param>
    /// <param name="identity">Null when the source has no lasting identifier for the device, which is not an error.</param>
    /// <returns>False when the identifier is malformed.</returns>
    public bool TryIdentify(string? identifier, out DeviceIdentity? identity) {
        identity = null;
        return string.IsNullOrWhiteSpace(identifier) || TryRead(identifier, out identity);
    }

    /// <summary>The channel centred on a frequency, or null when none is or this type's channels aren't known.</summary>
    public virtual int? ChannelAt(int megahertz) => null;

    public override string ToString() => Code.Value;

    /// <summary>Reads an identifier that isn't empty. Unless a type knows better, it is taken as it is.</summary>
    private protected virtual bool TryRead(string identifier, out DeviceIdentity? identity) {
        identity = new DeviceIdentity("source_key", identifier);
        return true;
    }

    /// <summary>For constructors. The order of the calls is the order in which the attributes are listed.</summary>
    private protected AttributeDefinition Add(
        string code, string name, AttributeDataType type, AttributeScope scope = AttributeScope.Device, bool multi = false,
        bool history = false, bool searchable = false, string? unit = null, string? format = null, string? description = null,
        params IEnumerable<(string Value, string Label)> values) {
        AttributeDefinition attribute = new(
            Code, code, name, type, scope, multi ? AttributeCardinality.Multi : AttributeCardinality.Single,
            history ? AttributeHistoryMode.History : AttributeHistoryMode.Latest, searchable, unit, format, description) {
            EnumValues = [.. values.Select(v => new AttributeEnumValue(v.Value, v.Label))],
        };
        _attributes.Add(attribute);
        return attribute;
    }
}
