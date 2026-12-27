using System.Reflection;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Identification;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Architecture.Tests;

/// <summary>Other programs use these libraries. Whatever a library needs, they have to take along.</summary>
public sealed class DependencyTests {
    private static readonly Assembly Domain = typeof(RadioCatalog).Assembly;

    [Fact]
    public void Domain_needs_only_the_base_class_library() => AssertReferencesOnly(Domain);

    [Fact]
    public void Identification_needs_only_the_domain() =>
        AssertReferencesOnly(typeof(DeviceIdentifier).Assembly, "SpectrumTrace.Domain");

    [Fact]
    public void Importers_need_only_the_domain_and_the_reader_for_sqlite_files() =>
        AssertReferencesOnly(typeof(CaptureFormats).Assembly, "SpectrumTrace.Domain", "Microsoft.Data.Sqlite");

    private static void AssertReferencesOnly(Assembly library, params string[] allowed) => Assert.All(
        library.GetReferencedAssemblies(),
        a => Assert.True(allowed.Contains(a.Name) || a.Name!.StartsWith("System.", StringComparison.Ordinal), a.Name));
}
