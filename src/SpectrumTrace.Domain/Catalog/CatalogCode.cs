namespace SpectrumTrace.Domain.Catalog;

/// <summary>The spelling rule shared by radio type segments and attribute codes: <c>[a-z][a-z0-9_]*</c>.</summary>
public static class CatalogCode {
    public const int MaximumLength = 64;

    public static bool IsValidSegment(string? text) =>
        text is { Length: > 0 and <= MaximumLength }
        && char.IsAsciiLetterLower(text[0])
        && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
}
