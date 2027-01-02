using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using SpectrumTrace.Domain.Values;

namespace SpectrumTrace.Importers.Kismet;

/// <summary>
/// Reads the JSON in Kismet's databases. A value of the wrong type counts as missing, and doesn't cost the rest. Its
/// functions for values know how Kismet writes what it doesn't know.
/// </summary>
internal static class KismetJson {
    /// <param name="json">Kismet stores the text as bytes.</param>
    /// <exception cref="JsonException">It isn't JSON.</exception>
    public static JsonDocument Parse(object json) => json is byte[] bytes && Utf8.IsValid(bytes)
        ? JsonDocument.Parse(bytes)
        : JsonDocument.Parse(json is byte[] damaged ? Encoding.UTF8.GetString(damaged) : json as string ?? string.Empty);

    /// <summary>Whether <paramref name="e"/> means that the JSON is damaged. The second type is for text that isn't Unicode.</summary>
    public static bool IsUnreadable(Exception e) => e is JsonException or (InvalidOperationException and not ObjectDisposedException);

    public static JsonElement? Child(this JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out JsonElement child) ? child : null;

    public static JsonElement? Group(this JsonElement parent, string key) =>
        parent.Child(key) is { ValueKind: JsonValueKind.Object } child ? child : null;

    /// <returns>Never null.</returns>
    public static string Text(this JsonElement parent, string key) => parent.Child(key) is { } child ? child.Text() : string.Empty;

    /// <returns>Never null.</returns>
    public static string Text(this JsonElement value) => value.ValueKind == JsonValueKind.String
        ? value.GetString()!.Replace("\0", null, StringComparison.Ordinal)
        : string.Empty;

    /// <returns>Null for an empty text.</returns>
    public static string? TextOrNull(this JsonElement parent, string key) => parent.Text(key) is { Length: > 0 } text ? text : null;

    public static double? Number(this JsonElement parent, string key) =>
        parent.Child(key) is { ValueKind: JsonValueKind.Number } child ? child.GetDouble() : null;

    /// <summary>For measurements where 0 means "not known".</summary>
    public static double? NonZero(this JsonElement parent, string key) => parent.Number(key) is { } value and not 0 ? value : null;

    /// <returns>Null for a negative number, too, because Kismet counts nothing that could be one.</returns>
    public static long? Count(this JsonElement parent, string key) => parent.Number(key) is >= 0 and < long.MaxValue and { } value ? (long)value : null;

    public static int? SmallCount(this JsonElement parent, string key) => parent.Count(key) is <= int.MaxValue and { } value ? (int)value : null;

    /// <summary>For numbers where 0 means "not known".</summary>
    public static int? Positive(this JsonElement parent, string key) => parent.SmallCount(key) is > 0 and { } value ? value : null;

    /// <summary>Kismet writes -1 for a level that it doesn't know.</summary>
    public static int? Percent(this JsonElement parent, string key) => parent.SmallCount(key) is <= 100 and { } value ? value : null;

    /// <summary>Kismet writes 0 and 1 for most of them.</summary>
    public static bool? Flag(this JsonElement parent, string key) => parent.Child(key) switch {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.Number } number => number.GetDouble() != 0,
        _ => null,
    };

    public static Instant? Time(this JsonElement parent, string key) => Time(parent.Count(key));

    /// <summary>Kismet writes 0 for a time that it doesn't know.</summary>
    public static Instant? Time(long? seconds, long? microseconds = null) => seconds is { } value
        ? SourceTime.FromUnixMilliseconds((Math.Clamp(value, 0, uint.MaxValue * 1000L) * 1000) + (Math.Clamp(microseconds ?? 0, 0, 999_999) / 1000)).At
        : null;

    /// <summary>Kismet measures in kilohertz, and writes 0 when it doesn't know.</summary>
    public static int? Megahertz(double? kilohertz) =>
        kilohertz is >= 1000 and <= 1e9 and { } value ? (int)Math.Round(value / 1000) : null;

    public static Dbm? Signal(this JsonElement parent, string key) => Signal(parent.Number(key));

    /// <summary>Kismet writes 0 when the radio reported nothing.</summary>
    public static Dbm? Signal(double? value) =>
        value is >= Dbm.Minimum and <= Dbm.Maximum and not 0 and { } level && Dbm.TryCreate((int)Math.Round(level), out Dbm signal) ? signal : null;

    /// <returns>Null for an address that is all zeros, too, which Kismet writes when there is none.</returns>
    public static KismetAddress? Address(string text) =>
        KismetAddress.TryParse(text, out KismetAddress address) && address.Value != 0 ? address : null;

    /// <summary>Newer versions of Kismet write these collections as arrays, older ones as objects.</summary>
    public static IEnumerable<JsonElement> Items(this JsonElement parent, string key) => parent.Child(key) switch {
        { ValueKind: JsonValueKind.Array } array => array.EnumerateArray(),
        { ValueKind: JsonValueKind.Object } map => map.EnumerateObject().Select(p => p.Value),
        _ => [],
    };

    /// <summary>For collections whose names matter.</summary>
    public static IEnumerable<JsonProperty> Properties(this JsonElement parent, string key) =>
        parent.Group(key) is { } map ? map.EnumerateObject() : [];
}
