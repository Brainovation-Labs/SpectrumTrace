using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;

namespace SpectrumTrace.Domain.Tests;

public class RadioCatalogTests {
    private static readonly RadioCatalog BuiltIn = BuiltInCatalog.Catalog;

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
        RadioTypeCode bluetooth = BuiltInCatalog.Bluetooth.Code;
        Assert.True(BuiltInCatalog.BluetoothLe.Code.IsDescendantOf(bluetooth));
        Assert.False(RadioTypeCode.Parse("bluetooth2").IsDescendantOf(bluetooth));
        Assert.False(bluetooth.IsDescendantOf(bluetooth));
    }

    [Fact]
    public void Effective_attributes_list_inherited_ones_first_and_leave_out_siblings() {
        string[] keys = [.. BuiltIn.EffectiveAttributes(BuiltInCatalog.BluetoothLe.Code).Select(a => a.Key)];

        Assert.Equal("bluetooth.name", keys[0]);
        Assert.Contains("bluetooth.ble.appearance", keys);
        Assert.DoesNotContain("bluetooth.classic.class_of_device", keys);
        Assert.Same(BuiltInCatalog.Bluetooth.Name, BuiltInCatalog.BluetoothLe.Name);
    }

    [Fact]
    public void No_attribute_has_the_name_of_an_inherited_one() => Assert.All(BuiltIn.Types, type => {
        IReadOnlyList<AttributeDefinition> attributes = BuiltIn.EffectiveAttributes(type.Code);
        Assert.Equal(attributes.Count, attributes.DistinctBy(a => a.Code).Count());
        Assert.All(attributes, a => Assert.True(CatalogCode.IsValidSegment(a.Code), a.Key));
    });

    [Theory]
    [InlineData("WIFI", "wifi")]
    [InlineData("w", "wifi")]
    [InlineData("IEEE802.11/Wi-Fi AP", "wifi")]
    [InlineData("IEEE802.11/Drone / UAV", "wifi")]
    [InlineData("Bluetooth", "bluetooth")]
    [InlineData("Bluetooth/BTLE", "bluetooth.ble")]
    [InlineData("Bluetooth/BR/EDR", "bluetooth.classic")]
    [InlineData("BT", "bluetooth.classic")]
    [InlineData("E", "bluetooth.ble")]
    [InlineData("Cellular/LTE", "cellular.lte")]
    [InlineData("Cellular/Cell", "cellular")]
    [InlineData("NR", "cellular.nr")]
    [InlineData("AIRCRAFT", "aircraft")]
    [InlineData("ADSB/Helicopter", "aircraft")]
    [InlineData("802.15.4/Zigbee router", "ieee802154.zigbee")]
    [InlineData("802.15.4/Thread end device", "ieee802154.thread")]
    [InlineData("802.15.4/6LoWPAN device", "ieee802154")]
    [InlineData("RTL433/Sensor", "sensor")]
    [InlineData("UAV/DJI UAV", "drone")]
    [InlineData("Z-Wave", "other")]
    [InlineData("", "other")]
    [InlineData(null, "other")]
    public void The_words_of_capture_files_lead_to_a_type(string? name, string code) =>
        Assert.Equal(code, BuiltIn.FromSource(name).Code.Value);

    [Theory]
    [InlineData("wifi", "00-11-22-33-44-55", "wifi_bssid", "00:11:22:33:44:55")]
    [InlineData("wifi", "02:00:00:00:00:0A", "wifi_bssid_laa", "02:00:00:00:00:0a")]
    [InlineData("wifi", "FF:FF:FF:FF:FF:FF", null, null)]
    [InlineData("bluetooth.classic", "00:11:22:33:44:55", "bt_bd_addr", "00:11:22:33:44:55")]
    [InlineData("bluetooth.ble", "00:11:22:33:44:55", "bt_address_unknown", "00:11:22:33:44:55")]
    [InlineData("cellular.lte", "001-01-1234-567890", "cell_global_id", "001-01-1234-567890")]
    [InlineData("cellular.lte", "001-01-65535-567890", null, null)]
    [InlineData("aircraft", "A1B2C3", "icao_address", "a1b2c3")]
    [InlineData("aircraft", "~a1b2c3", "aircraft_other", "~a1b2c3")]
    [InlineData("ieee802154.zigbee", "00:11:22:33:44:55:66:77", "eui64", "0011223344556677")]
    [InlineData("ieee802154", "12:34:AB:CD", "ieee802154_short", "1234abcd")]
    [InlineData("ieee802154", "FF:FF:AB:CD", null, null)]
    [InlineData("drone", "1581F45T7229S00A1B2C", "drone_serial", "1581F45T7229S00A1B2C")]
    [InlineData("drone", "02:00:00:00:00:0A", "source_key", "02:00:00:00:00:0A")]
    [InlineData("sensor", "Acme-7", "source_key", "Acme-7")]
    [InlineData("other", " ", null, null)]
    public void Each_type_knows_what_identifies_its_devices(string type, string identifier, string? kind, string? canonical) {
        Assert.True(BuiltIn.Find(RadioTypeCode.Parse(type))!.TryIdentify(identifier, out DeviceIdentity? identity));
        Assert.Equal((kind, canonical), (identity?.Kind, identity?.Identifier));
    }

    [Theory]
    [InlineData("wifi", "not an address")]
    [InlineData("cellular", "02:00:00:00:00:0A")]
    [InlineData("aircraft", "02:00:00:00:00:0A")]
    [InlineData("ieee802154", "00:11:22:33:44:55")]
    [InlineData("ieee802154", "0011:2233")]
    [InlineData("drone", "has a space")]
    public void A_malformed_identifier_is_refused(string type, string identifier) {
        Assert.False(BuiltIn.Find(RadioTypeCode.Parse(type))!.TryIdentify(identifier, out DeviceIdentity? identity));
        Assert.Null(identity);
    }

    [Theory]
    [InlineData("wifi", 2437, 6)]
    [InlineData("bluetooth.ble", 2402, 37)]
    [InlineData("bluetooth.ble", 2404, 0)]
    [InlineData("bluetooth.ble", 2424, 10)]
    [InlineData("bluetooth.ble", 2426, 38)]
    [InlineData("bluetooth.ble", 2428, 11)]
    [InlineData("bluetooth.ble", 2478, 36)]
    [InlineData("bluetooth.ble", 2480, 39)]
    [InlineData("bluetooth.ble", 2437, null)]
    [InlineData("ieee802154.zigbee", 2405, 11)]
    [InlineData("ieee802154.zigbee", 2480, 26)]
    [InlineData("ieee802154.zigbee", 2412, null)]
    [InlineData("bluetooth", 2437, null)]
    [InlineData("sensor", 433, null)]
    public void Channels_are_those_of_the_radio(string type, int megahertz, int? channel) =>
        Assert.Equal(channel, BuiltIn.Find(RadioTypeCode.Parse(type))!.ChannelAt(megahertz));
}
