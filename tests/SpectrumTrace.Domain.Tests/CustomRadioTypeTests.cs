using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Domain.Tests;

public class CustomRadioTypeTests {
    private static readonly CustomRadioDefinition Definition = new(
        "zwave", "Z-Wave", "#aa00ff", ["Z-Wave"],
        [new("home_id", "Home ID", AttributeDataType.String, IsSearchable: true), new("rssi", "RSSI", AttributeDataType.Integer, AttributeScope.Observation, Unit: "dBm")]);

    [Fact]
    public void A_catalog_with_a_custom_type_treats_it_like_any_other() {
        CustomRadioType type = CustomRadioType.Create(Definition).Value!;

        RadioCatalog catalog = BuiltInCatalog.Catalog.With([type]).Value!;

        Assert.Same(type, catalog.FromSource("z-wave/Node"));
        Assert.Same(type, catalog.Find(RadioTypeCode.Parse("custom.zwave")));
        Assert.Equal(["custom.zwave.home_id", "custom.zwave.rssi"], catalog.EffectiveAttributes(type.Code).Select(a => a.Key));
        Assert.Equal(type, Assert.Single(catalog.ChildrenOf(type.Code.Parent!)));
        Assert.True(type.TryIdentify("home:1", out DeviceIdentity? identity));
        Assert.Equal(new DeviceIdentity("source_key", "home:1"), identity);

        // The catalog it was made from stays as it was, and so do types that aren't given again.
        Assert.Same(BuiltInCatalog.Other, BuiltInCatalog.Catalog.FromSource("z-wave"));
        Assert.Null(catalog.With([]).Value!.Find(type.Code));
    }

    [Fact]
    public void Types_that_clash_are_refused() {
        CustomRadioType taken = CustomRadioType.Create(Definition with { SourceNames = ["wifi"] }).Value!;
        CustomRadioType type = CustomRadioType.Create(Definition).Value!;

        Assert.Contains("'Wi-Fi'", BuiltInCatalog.Catalog.With([taken]).Error!.Message, StringComparison.Ordinal);
        Assert.Contains("custom.zwave", BuiltInCatalog.Catalog.With([type, type]).Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_faulty_definition_is_refused_and_the_error_names_the_input() {
        CustomFieldDefinition field = Definition.Fields[0];
        CustomRadioDefinition[] faulty =
        [
            Definition with { Key = "Z-Wave" },
            Definition with { DisplayName = " " },
            Definition with { MapColor = "purple" },
            Definition with { SourceNames = [""] },
            Definition with { Fields = [field with { Key = "Home ID" }] },
            Definition with { Fields = [field with { DisplayName = "" }] },
            Definition with { Fields = [field, field] },
            Definition with { Fields = [field with { DataType = AttributeDataType.Enum }] },
            Definition with { Fields = [field with { EnumValues = [new("a", "A")] }] },
            Definition with { Fields = [field with { DataType = AttributeDataType.Enum, EnumValues = [new("a", "A"), new("a", "B")] }] },
            Definition with { Fields = [field with { DataType = (AttributeDataType)99 }] },
        ];

        Assert.Equal(
            ["Key", "DisplayName", "MapColor", "SourceNames", "Fields", "Fields", "Fields", "Fields", "Fields", "Fields", "Fields"],
            faulty.Select(d => CustomRadioType.Create(d).Error?.Field));
    }
}
