using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SpectrumTrace.Importers;

/// <summary>A placemark, together with the name of the folder it is in.</summary>
internal sealed partial class KmlPlacemark {
    private readonly XElement _element;
    private readonly double?[] _coordinates;
    private Dictionary<string, string>? _fields;

    public KmlPlacemark(long number, string folder, XElement element) {
        Number = number;
        Folder = folder;
        _element = element;
        Name = element.Child("name")?.Value ?? string.Empty;
        Description = element.ChildText("description") ?? string.Empty;
        string? first = element.Child("Point")?.ChildText("coordinates")?.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
        _coordinates = [.. (first ?? string.Empty).Split(',').Select(SourceText.Real)];
    }

    public long Number { get; }

    public string Folder { get; }

    /// <summary>Not trimmed, because a network name may begin or end with a space.</summary>
    public string Name { get; }

    public string Description { get; }

    /// <summary>KML puts the longitude first.</summary>
    public double? Longitude => _coordinates.ElementAtOrDefault(0);

    public double? Latitude => _coordinates.ElementAtOrDefault(1);

    public double? Altitude => _coordinates.ElementAtOrDefault(2);

    public string? TimeStamp => _element.Child("TimeStamp")?.ChildText("when");

    /// <summary>
    /// The first of these values that the placemark has, either as a line "key: value" of its description or in its
    /// extended data. Upper and lower case, spaces, hyphens and underscores in keys make no difference.
    /// </summary>
    public string? Field(params ReadOnlySpan<string> keys) {
        _fields ??= ReadFields();
        foreach (string key in keys) {
            if (_fields.TryGetValue(key, out string? value)) {
                return value;
            }
        }

        return null;
    }

    public string Raw() {
        // The usual writer refuses characters that are forbidden in XML, but they can arrive as "&#x1;".
        StringBuilder text = new();
        using (XmlWriter writer = XmlWriter.Create(text, new XmlWriterSettings { CheckCharacters = false, OmitXmlDeclaration = true })) {
            _element.WriteTo(writer);
        }

        return text.ToString();
    }

    private Dictionary<string, string> ReadFields() {
        Dictionary<string, string> fields = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in LineBreaks().Split(Description)) {
            string text = Tags().Replace(line, string.Empty);
            int colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0) {
                Add(text[..colon], text[(colon + 1)..]);
            }
        }

        foreach (XElement data in _element.Descendants()) {
            if (data.Name.LocalName is "Data" or "SimpleData") {
                Add(data.Attribute("name")?.Value, data.Name.LocalName == "Data" ? data.ChildText("value") : data.Value);
            }
        }

        return fields;

        void Add(string? key, string? value) {
            if (key is not null && value?.Trim() is { Length: > 0 } text) {
                fields.TryAdd(KeyNoise().Replace(key, string.Empty), text);
            }
        }
    }

    [GeneratedRegex(@"\r?\n|<br\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Tags();

    [GeneratedRegex(@"[\s_-]+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyNoise();
}
