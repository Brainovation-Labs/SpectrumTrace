using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification;

/// <summary>Reads rule packs, which are JSON files, and checks them completely before any of it is used.</summary>
public static partial class RulePackFile {
    /// <summary>The pack that comes with SpectrumTrace. A file can't replace it.</summary>
    public const string StarterCode = "starter";

    private static readonly JsonSerializerOptions Format = new() {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // A misspelled setting must not pass unnoticed.
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    public static byte[] ReadStarter() {
        using Stream resource = typeof(RulePackFile).Assembly.GetManifestResourceStream("starter-rules.json")!;
        using MemoryStream content = new();
        resource.CopyTo(content);
        return content.ToArray();
    }

    public static Result<RulePack> Parse(ReadOnlySpan<byte> content, RadioCatalog catalog) {
        RulePack pack;
        try {
            pack = JsonSerializer.Deserialize<RulePack>(content.StartsWith((byte[])[0xEF, 0xBB, 0xBF]) ? content[3..] : content, Format)
                ?? throw new JsonException("The file is empty.");
        } catch (JsonException e) {
            return new Error($"The rule pack can't be read. {e.Message}");
        }

        return Check(pack, catalog) is { } error ? error : pack;
    }

    private static Error? Check(RulePack pack, RadioCatalog catalog) {
        if (!CatalogCode.IsValidSegment(pack.Code) || string.IsNullOrWhiteSpace(pack.Name)) {
            return new Error("The rule pack needs a name, and a code of lowercase letters, digits and underscores.");
        }

        if (FirstDuplicate(pack.Categories.Select(c => c.Code)) is { } category) {
            return new Error($"The category '{category}' appears twice.");
        }

        if (FirstDuplicate(pack.Rules.Select(r => r.Key)) is { } key) {
            return new Error($"The rule key '{key}' appears twice.");
        }

        if (pack.Categories.FirstOrDefault(c => !CatalogCode.IsValidSegment(c.Code) || string.IsNullOrWhiteSpace(c.Name)
                || (c.Color is not null && !HexColor().IsMatch(c.Color))) is { } invalid) {
            return new Error($"The category '{invalid.Code}' needs a valid code, a name, and a color such as #1F63C6 or none.");
        }

        HashSet<string> categories = [.. pack.Categories.Select(c => c.Code)];
        RuleCompiler compiler = new(catalog);
        foreach (Rule rule in pack.Rules) {
            if (new[] { rule.Category, rule.Excludes }.FirstOrDefault(c => c is not null && !categories.Contains(c)) is { } unknown) {
                return new Error($"Rule '{rule.Key}': the pack has no category '{unknown}'.");
            }

            if (compiler.Compile(0, rule).Error is { } error) {
                return new Error($"Rule '{rule.Key}': {error.Message}");
            }
        }

        return null;
    }

    private static string? FirstDuplicate(IEnumerable<string> values) =>
        values.GroupBy(v => v).FirstOrDefault(g => g.Count() > 1)?.Key;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
