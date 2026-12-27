using System.Globalization;
using System.Xml;

namespace SpectrumTrace.Importers;

/// <summary>Numbers as capture files write them, whatever the computer's own settings.</summary>
internal static class SourceText {
    public static double? Real(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    /// <summary>The nearest whole number, halves away from zero.</summary>
    public static int? Whole(string? text) =>
        Real(text) is { } value && Math.Abs(value) < int.MaxValue ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;

    /// <summary>For programs that write a stand-in when they measured no signal. None can be this strong.</summary>
    public static int? Signal(string? text) => Whole(text) is { } value and not (0 or -1) ? value : null;
}

internal static class ReadGuard {
    /// <summary>Turns the ways in which a file can be damaged into the one error that callers expect.</summary>
    public static IEnumerable<T> Guarded<T>(this IEnumerable<T> source) {
        using IEnumerator<T> items = source.GetEnumerator();
        while (Run(items.MoveNext)) {
            yield return items.Current;
        }
    }

    public static T Run<T>(Func<T> read) {
        try {
            return read();
        } catch (Exception e) when (e is XmlException or InvalidDataException or System.Text.Json.JsonException) {
            throw new ImportFormatException("The file is damaged or incomplete.", e);
        }
    }
}
