using System.Globalization;
using System.Text.Json.Nodes;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Domain.Catalog;

/// <summary>An attribute value in the one canonical spelling used for storing and comparing.</summary>
/// <param name="Number">Set for numeric types, so that ranges can be searched.</param>
public readonly record struct AttributeValue(string Text, double? Number) {
    public static bool TryParse(AttributeDefinition attribute, string text, out AttributeValue value) {
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(text);
        AttributeValue? parsed = attribute.DataType switch {
            AttributeDataType.String => new(text, null),
            AttributeDataType.Integer or AttributeDataType.Instant => ParseInteger(text),
            AttributeDataType.Real => ParseReal(text),
            AttributeDataType.Boolean => ParseBoolean(text),
            AttributeDataType.Enum => attribute.EnumValues.Any(v => v.Value == text) ? new(text, null) : null,
            AttributeDataType.Mac => MacAddress.TryParse(text, out MacAddress mac) ? new(mac.ToString(), null) : null,
            AttributeDataType.Uuid => ParseUuid(text),
            AttributeDataType.HexBytes =>
                text.Length % 2 == 0 && text.All(char.IsAsciiHexDigit) ? new(text.ToLowerInvariant(), null) : null,
            _ => null,
        };
        value = parsed.GetValueOrDefault();
        return parsed is not null;
    }

    /// <summary>The canonical spelling, or the text as it is when it isn't a value of the attribute's type.</summary>
    public static string Normalize(AttributeDefinition attribute, string text) =>
        TryParse(attribute, text, out AttributeValue value) ? value.Text : text;

    public JsonNode ToJson(AttributeDataType type) => type switch {
        AttributeDataType.Integer or AttributeDataType.Instant => JsonValue.Create(long.Parse(Text, CultureInfo.InvariantCulture)),
        AttributeDataType.Real => JsonValue.Create(Number!.Value),
        AttributeDataType.Boolean => JsonValue.Create(Number != 0),
        _ => JsonValue.Create(Text),
    };

    private static AttributeValue? ParseInteger(string text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            ? new(number.ToString(CultureInfo.InvariantCulture), number)
            : null;

    private static AttributeValue? ParseReal(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
            ? new(number.ToString("R", CultureInfo.InvariantCulture), number)
            : null;

    private static AttributeValue? ParseBoolean(string text) => text.ToUpperInvariant() switch {
        "TRUE" or "1" or "YES" => new("true", 1),
        "FALSE" or "0" or "NO" => new("false", 0),
        _ => null,
    };

    /// <summary>Accepts full UUIDs and the 4 or 8 digit short forms Bluetooth assigns.</summary>
    private static AttributeValue? ParseUuid(string text) {
        string hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        if (hex.Length is 4 or 8 && hex.All(char.IsAsciiHexDigit)) {
            return new($"{hex.PadLeft(8, '0').ToLowerInvariant()}-0000-1000-8000-00805f9b34fb", null);
        }

        return Guid.TryParse(text, out Guid uuid) ? new(uuid.ToString("D"), null) : null;
    }
}
