using System.Text;
using System.Text.RegularExpressions;

namespace SpectrumTrace.Importers;

/// <summary>What is particular to the text files of Kismet's versions before 2018.</summary>
internal static partial class KismetText {
    /// <summary>What the oldest versions wrote for a network that hides its name.</summary>
    private const string NoName = "<no ssid>";

    /// <summary>The oldest versions turned meters into something like feet with this number, instead of 3.28.</summary>
    private const double AltitudeFactor = 3.3;

    public static double? Meters(double? feet) => feet / AltitudeFactor;

    /// <summary>
    /// Kismet wrote every byte that isn't a printable ASCII character as a backslash and three octal digits, and in CSV
    /// files the semicolon, too. Other sequences of this form can only be part of the name itself.
    /// </summary>
    public static string Name(string text) => EscapedBytes().Replace(text, Decode);

    /// <summary>
    /// Versions before the middle of 2009 also escaped the backslash itself, so every such sequence is an escaped byte.
    /// </summary>
    public static string OldName(string text) => text == NoName ? string.Empty : AllEscapedBytes().Replace(text, Decode);

    private static string Decode(Match run) =>
        Encoding.UTF8.GetString([.. run.Value.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(b => Convert.ToByte(b, 8))]);

    /// <summary>The strongest signal starts at -256, and stays there if the adapter didn't measure in dBm.</summary>
    public static string? Signal(string? text) => SourceText.Whole(text) == -256 ? null : text;

    /// <summary>One or more bytes in a row, since a letter can take several: 0 to 37, 73, and 177 to 377.</summary>
    [GeneratedRegex(@"(?:\\(?:0[0-3][0-7]|073|177|[23][0-7]{2}))+", RegexOptions.CultureInvariant)]
    private static partial Regex EscapedBytes();

    [GeneratedRegex(@"(?:\\[0-3][0-7]{2})+", RegexOptions.CultureInvariant)]
    private static partial Regex AllEscapedBytes();
}
