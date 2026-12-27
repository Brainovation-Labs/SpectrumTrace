using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Domain.Tests;

public class RadioCatalogTests {
    private static readonly RadioTypeCode Bluetooth = RadioTypeCode.Parse("bluetooth");
    private static readonly RadioTypeCode Ble = RadioTypeCode.Parse("bluetooth.ble");
    private static readonly RadioTypeCode Classic = RadioTypeCode.Parse("bluetooth.classic");

    private readonly RadioCatalog _catalog = new(
        1,
        [Type(Ble), Type(Bluetooth), Type(Classic)],
        [Attribute(Ble, "appearance"), Attribute(Bluetooth, "name"), Attribute(Classic, "class_of_device")]);

    [Theory]
    [InlineData("wifi", true)]
    [InlineData("bluetooth.ble_5.mesh", true)]
    [InlineData("", false)]
    [InlineData("Wifi", false)]
    [InlineData("5g", false)]
    [InlineData("bluetooth.", false)]
    [InlineData(".ble", false)]
    [InlineData("bluetooth ble", false)]
    public void RadioTypeCode_spelling(string text, bool valid) => Assert.Equal(valid, RadioTypeCode.TryParse(text) is not null);

    [Fact]
    public void A_code_that_only_starts_the_same_is_not_a_descendant() {
        Assert.True(Ble.IsDescendantOf(Bluetooth));
        Assert.False(RadioTypeCode.Parse("bluetooth2").IsDescendantOf(Bluetooth));
        Assert.False(Bluetooth.IsDescendantOf(Bluetooth));
    }

    [Fact]
    public void Effective_attributes_list_inherited_ones_first_and_leave_out_siblings() =>
        Assert.Equal(["bluetooth.name", "bluetooth.ble.appearance"], _catalog.EffectiveAttributes(Ble).Select(a => a.Key));

    [Theory]
    [InlineData("bluetooth.ble", "name", "bluetooth.name")]
    [InlineData("bluetooth", "appearance", "bluetooth.ble.appearance")]
    [InlineData("bluetooth.ble", "class_of_device", null)]
    public void Conflicts_are_found_above_and_below_but_not_beside(string on, string code, string? conflict) =>
        Assert.Equal(conflict, _catalog.FindConflict(RadioTypeCode.Parse(on), code)?.Key);

    [Fact]
    public void A_type_without_its_parent_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => new RadioCatalog(1, [Type(Ble)], []));

    private static RadioType Type(RadioTypeCode code) => new(0, code, code.Value, null, true, true, null, 0, true, false);

    private static AttributeDefinition Attribute(RadioTypeCode on, string code) => new(
        0, on, code, code, null, AttributeDataType.String, null, AttributeScope.Device, AttributeCardinality.Single,
        AttributeHistoryMode.Latest, false, false, 0, true, false, []);
}
