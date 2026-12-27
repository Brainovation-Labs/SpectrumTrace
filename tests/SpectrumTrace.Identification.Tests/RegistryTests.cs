using System.Text;

namespace SpectrumTrace.Identification.Tests;

/// <summary>Files in the form the IEEE and the Bluetooth SIG publish them, with made-up contents.</summary>
public sealed class RegistryTests {
    private const string Header = "Registry,Assignment,Organization Name,Organization Address\r\n";

    [Theory]
    [InlineData("MA-L", "A00001", RegistryKind.IeeeMaL)]
    [InlineData("MA-M", "A000021", RegistryKind.IeeeMaM)]
    [InlineData("MA-S", "A00003456", RegistryKind.IeeeMaS)]
    public void Reads_each_size_of_address_block(string registry, string prefix, RegistryKind kind) {
        Registry result = Read($"{Header}{registry},{prefix.ToLowerInvariant()},Example Corp ,1 Main Street US 12345\r\n")!;

        Assert.Equal(kind, result.Kind);
        Assert.Equal("Example Corp", Assert.Single(result.Entries, e => e.Key == prefix).Value);
    }

    [Fact]
    public void Reads_quoted_names_and_addresses_that_span_lines() {
        Registry result = Read(Header
            + "MA-L,A00001,\"Example \"\"Best\"\" Cameras, Inc.\",\"1 Main Street\r\nSuite 5\r\nUS\"\r\n"
            + "MA-L,A00002,Second,Somewhere\r\n"
            + "MA-L,NOTHEX,Broken,Somewhere\r\n"
            + "MA-L,A00002,Third,Somewhere\r\n")!;

        Assert.Equal(["Example \"Best\" Cameras, Inc.", "Second / Third"], result.Entries.Values);
    }

    [Fact]
    public void Reads_company_identifiers_in_every_quoting_style() {
        Registry result = Read(
            """
            # A comment, as in the published file.
            company_identifiers:

              - value: 0x1160
                name: 'O''Brien: Radios'

              - value: 0x0002
                name: "Say \"hi\", Inc."

              - value: 0x0003
                name: Plain Name
            """)!;

        Assert.Equal(RegistryKind.BtCompany, result.Kind);
        Assert.Equal(
            [("4448", "O'Brien: Radios"), ("2", "Say \"hi\", Inc."), ("3", "Plain Name")],
            result.Entries.Select(e => (e.Key, e.Value)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Shopping list\nMilk")]
    [InlineData(Header)]
    [InlineData(Header + "CID,A00001,Example,Somewhere\r\n")]
    [InlineData("company_identifiers:\n")]
    public void Refuses_files_that_are_no_registry_or_an_empty_one(string text) => Assert.Null(Read(text));

    private static Registry? Read(string text) {
        using MemoryStream content = new(Encoding.UTF8.GetBytes(text));
        return RegistryFile.Read(content);
    }
}
