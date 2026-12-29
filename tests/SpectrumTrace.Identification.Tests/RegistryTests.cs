using System.Globalization;
using System.Text;

namespace SpectrumTrace.Identification.Tests;

/// <summary>Files in the form the IEEE and the Bluetooth SIG publish them, with made-up contents.</summary>
public sealed class RegistryTests {
    private const string Header = "Registry,Assignment,Organization Name,Organization Address\r\n";

    [Theory]
    [InlineData("MA-L", "A00001", RegistryKind.IeeeMaL)]
    [InlineData("MA-M", "A000021", RegistryKind.IeeeMaM)]
    [InlineData("MA-S", "A00003456", RegistryKind.IeeeMaS)]
    [InlineData("IAB", "A00003456", RegistryKind.IeeeIab)]
    [InlineData("CID", "AA0001", RegistryKind.IeeeCid)]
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

    [Fact]
    public void Reads_standard_services_and_those_of_companies() {
        Registry standard = Read(
            """
            # A comment, as in the published files.
            ---
            uuids:
             - uuid: 0x18ff
               name: Example Service
               id: org.bluetooth.service.example
             - uuid: 0x18FE
               name: 'Bob''s Service'
               id: org.bluetooth.service.bob
            """)!;
        Registry companies = Read("uuids:\n - uuid: 0xFE01\n   name: \"Example, Inc.\"\n - uuid: 0xFBFF\n   name: Second\n")!;

        Assert.Equal((RegistryKind.BtService, RegistryKind.BtService), (standard.Kind, companies.Kind));
        Assert.Equal([("18FF", "Example Service"), ("18FE", "Bob's Service")], standard.Entries.Select(e => (e.Key, e.Value)));
        Assert.Equal([("FE01", "Example, Inc."), ("FBFF", "Second")], companies.Entries.Select(e => (e.Key, e.Value)));
    }

    [Theory]
    [InlineData("FE01", "Example")]
    [InlineData("fe01", "Example")]
    [InlineData("0000fe01-0000-1000-8000-00805f9b34fb", "Example")]
    [InlineData("0000FE01-0000-1000-8000-00805F9B34FB", "Example")]
    [InlineData("0001fe01-0000-1000-8000-00805f9b34fb", null)]
    [InlineData("0000fe01-0000-1000-8000-00805f9b34fc", null)]
    [InlineData("FE02", null)]
    [InlineData("", null)]
    public void Finds_a_service_in_either_form_of_its_number(string uuid, string? name) {
        VendorDirectory directory = VendorDirectory.From([new(RegistryKind.BtService, new Dictionary<string, string> { ["FE01"] = "Example" })]);

        Assert.Equal(name, directory.ServiceOf(uuid));
        Assert.Null(VendorDirectory.From([]).ServiceOf(uuid));
    }

    [Fact]
    public void Names_the_category_and_the_kind_of_an_appearance() {
        VendorDirectory directory = VendorDirectory.From([Read(
            """
            # A comment, as in the published file.
            appearance_values:
             - category: 0x000
               name: Unknown
             - category: 0x003
               name: Timepiece
               subcategory:
                - value: 0x01
                  name: "Diver's Timepiece"
             - category: 0x004
               name: Plain
            """)!]);

        Assert.Equal(["Timepiece"], directory.AppearanceOf("192"));
        Assert.Equal(["Timepiece", "Diver's Timepiece"], directory.AppearanceOf("193"));
        Assert.Equal(["Timepiece"], directory.AppearanceOf("194"));
        Assert.Equal(["Plain"], directory.AppearanceOf("256"));
        Assert.All(["0", "320", "", "-1", "watch"], a => Assert.Empty(directory.AppearanceOf(a)));
    }

    /// <summary>The three ways in which a major class can divide the bits of the minor one, with made-up names.</summary>
    [Theory]
    [InlineData(0x000400, "Sound")]
    [InlineData(0x000418, "Sound,Six")]
    [InlineData(0x200418, "Humming,Sound,Six")]
    [InlineData(0x00041B, "Sound,Six")]
    [InlineData(0x000540, "Input,Keys")]
    [InlineData(0x0005C8, "Input,Keys and pointer,Pad")]
    [InlineData(0x000690, "Pictures,Shows,Prints")]
    [InlineData(0x001F00, "")]
    [InlineData(0x000000, "")]
    public void Names_every_part_of_a_class_of_device(int value, string expected) {
        VendorDirectory directory = VendorDirectory.From([Read(
            """

            cod_services:
             - bit: 21
               name: Humming
            cod_device_class:
             - major: 4
               name: Sound
               minor:
                - value: 0
                  name: Uncategorized (code not assigned)
                - value: 6
                  name: Six
             - major: 5
               name: Input
               subsplit: 2
               minor:
                - value: 1
                  name: Keys
                - value: 3
                  name: Keys and pointer
               subminor:
                - value: 0
                  name: Uncategorized
                - value: 2
                  name: Pad
             - major: 6
               name: Pictures
               subsplit: 4
               minor_bits:
                - value: 4
                  name: Shows
                - value: 7
                  name: Prints
               subminor:
                - value: 0
                  name: Uncategorized (default)
             - major: 31
               name: "Uncategorized (device code not specified)\n"
            """)!]);

        Assert.Equal(expected, string.Join(',', directory.ClassOf(value.ToString(CultureInfo.InvariantCulture))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Shopping list\nMilk")]
    [InlineData(Header)]
    [InlineData(Header + "MAN_ID,15504,Example,Somewhere\r\n")]
    [InlineData("appearance_values:\n")]
    [InlineData("cod_services:\n")]
    [InlineData("company_identifiers:\n")]
    [InlineData("uuids:\n")]
    [InlineData("uuids:\n - uuid: 0x2A00\n   name: Not a service\n   id: org.bluetooth.characteristic.example\n")]
    [InlineData("uuids:\n - uuid: 0x1000\n   name: Not a service\n   id: org.bluetooth.service_class.example\n")]
    [InlineData("uuids:\n - uuid: 0x1600\n   name: Not a service, without an ID\n - uuid: 0xFE01\n   name: Example\n")]
    public void Refuses_files_that_are_no_registry_or_an_empty_one(string text) => Assert.Null(Read(text));

    private static Registry? Read(string text) {
        using MemoryStream content = new(Encoding.UTF8.GetBytes(text));
        return RegistryFile.Read(content);
    }
}
