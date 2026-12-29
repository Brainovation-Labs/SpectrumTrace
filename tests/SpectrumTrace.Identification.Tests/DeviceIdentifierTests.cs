using System.Text;
using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification.Tests;

/// <summary>What another program sees of the library. All addresses and lists are made up.</summary>
public sealed class DeviceIdentifierTests {
    private static readonly Registry Blocks = new(RegistryKind.IeeeMaL, new Dictionary<string, string> {
        ["A00001"] = "Axis Communications AB",
        ["000000"] = "Sonos, Inc.",
    });

    private static readonly DeviceIdentifier Starter = DeviceIdentifier.WithStarterRules(Blocks);

    [Fact]
    public void Says_what_a_device_is_and_what_that_rests_on() {
        DeviceMatch match = Assert.Single(Starter.Identify("wifi", "02:00:00:00:00:01", [new("wifi.ssid", "Flock-A1B2C3")]));

        Assert.Equal("Flock Safety license plate reader", match.Label);
        Assert.Equal("flock_camera", match.Category.Code);
        Assert.Equal([EvidenceKind.Name], match.Evidence);
        Assert.InRange(match.Confidence, 0.5, 1);
    }

    [Theory]
    [InlineData("a0:00:01:00:00:01")]
    [InlineData("A0-00-01-00-00-01")]
    [InlineData("a00001000001")]
    public void Takes_an_address_in_any_notation(string address) =>
        Assert.Equal("Axis camera", Assert.Single(Starter.Identify("wifi", address)).Label);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a0:00:01")]
    [InlineData("00:00:00:00:00:00")] // A placeholder, although somebody owns that block.
    public void Without_a_usable_address_only_the_values_count(string? address) {
        Assert.Empty(Starter.Identify("wifi", address));
        Assert.Equal("Flipper Zero", Assert.Single(
            Starter.Identify("bluetooth.ble", address, [new("bluetooth.name", "Flipper Ab1c")])).Label);
    }

    /// <summary>A key may repeat, and values are understood in every spelling that an import understands.</summary>
    [Fact]
    public void Takes_several_values_of_one_attribute_in_any_spelling() => Assert.Equal(
        "Raven gunshot detector (Flock Safety)",
        Assert.Single(Starter.Identify(
            "bluetooth.ble", "c0:00:00:00:00:01",
            [
                new("bluetooth.ble.service_uuid", "0x3100"),
                new("bluetooth.ble.service_uuid", "00003200-0000-1000-8000-00805F9B34FB"),
            ])).Label);

    [Fact]
    public void An_unremarkable_device_is_nothing() =>
        Assert.Empty(Starter.Identify("wifi", "a0:00:02:00:00:01", [new("wifi.ssid", "Example")]));

    /// <summary>A misspelled name would otherwise look like a device that no rule knows.</summary>
    [Theory]
    [InlineData("wlan", "wifi.ssid", "no radio type 'wlan'")]
    [InlineData("Wi-Fi", "wifi.ssid", "no radio type 'Wi-Fi'")]
    [InlineData("wifi", "ssid", "no attribute 'ssid'")]
    [InlineData("bluetooth.ble", "wifi.ssid", "no attribute 'wifi.ssid'")]
    public void Unknown_names_are_errors(string type, string key, string reason) {
        ArgumentException error = Assert.Throws<ArgumentException>(
            () => Starter.Identify(type, null, [new(key, "x")]));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Own_packs_work_beside_the_starter_rules_and_the_earlier_one_wins_a_tie() {
        RadioCatalog catalog = BuiltInCatalog.Catalog;
        RulePack first = Pack("first", 100);
        RulePack second = Pack("second", 100);
        RulePack urgent = Pack("urgent", 1);

        DeviceIdentifier identifier = new(catalog, [first, second, urgent], []);

        IReadOnlyList<DeviceMatch> matches = identifier.Identify("wifi", null, [new("wifi.ssid", "Lobby")]);
        Assert.Equal(["urgent", "first", "second"], matches.Select(m => m.Label));
        Assert.All(matches, m => Assert.Equal("Category of first", m.Category.Name)); // Not of the headline's pack.

        RulePack Pack(string name, int priority) => RulePackFile.Parse(Encoding.UTF8.GetBytes(
            $$"""
            {
              "code": "{{name}}", "name": "{{name}}", "version": 1,
              "categories": [{ "code": "places", "name": "Category of {{name}}", "lane": "other" }],
              "rules": [{ "key": "one", "category": "places", "label": "{{name}}", "priority": {{priority}},
                          "when": [{ "subject": "wifi.ssid", "op": "eq", "value": "Lobby" }] }]
            }
            """), catalog).Value!;
    }

    [Fact]
    public void Packs_share_categories_by_code_and_can_exclude_devices_from_them() {
        RulePack starter = RulePackFile.Parse(RulePackFile.ReadStarter(), BuiltInCatalog.Catalog).Value!;
        RulePack neighbor = RulePackFile.Parse(Encoding.UTF8.GetBytes(StarterPack.Neighbor), BuiltInCatalog.Catalog).Value!;
        DeviceIdentifier both = new(BuiltInCatalog.Catalog, [starter, neighbor], []);

        RuleCategory category = Assert.Single(both.Identify("wifi", null, [new("wifi.ssid", "Lobby")])).Category;
        Assert.Equal(("Hotspots", CategoryLane.Consumer), (category.Name, category.Lane));

        KeyValuePair<string, string>[] kim = [new("wifi.ssid", "Kim's iPhone")];
        Assert.Equal("iPhone hotspot", Assert.Single(Starter.Identify("wifi", "02:00:00:00:00:03", kim)).Label);
        Assert.Empty(both.Identify("wifi", "02:00:00:00:00:03", kim));
    }

    [Fact]
    public void A_rule_that_does_not_fit_the_catalog_is_refused_by_name() {
        RulePack pack = new("mine", "Mine", 1, [new RuleCategory("any", "Any", CategoryLane.Other)],
            [new Rule("broken", "any", "Broken", [new RuleCondition("wifi.sid", ConditionOperator.Empty)])]);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new DeviceIdentifier(BuiltInCatalog.Catalog, [pack], []));

        Assert.Contains("'broken'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'wifi.sid'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_old_small_block_wins_over_the_large_one_around_it() {
        Registry large = new(RegistryKind.IeeeMaL, new Dictionary<string, string> { ["A00001"] = "IEEE Registration Authority" });
        Registry old = new(RegistryKind.IeeeIab, new Dictionary<string, string> { ["A00001222"] = "Skydio Inc." });

        DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules(large, old);

        Assert.Equal("Skydio drone", Assert.Single(identifier.Identify("wifi", "a0:00:01:22:20:01")).Label);
        Assert.Empty(identifier.Identify("wifi", "a0:00:01:22:30:01"));
    }

    [Fact]
    public void A_rule_can_go_by_the_name_behind_a_service_number() {
        Registry services = new(RegistryKind.BtService, new Dictionary<string, string> { ["FE01"] = "Example, Inc." });
        RulePack pack = new("mine", "Mine", 1, [new RuleCategory("any", "Any", CategoryLane.Other)],
            [new Rule("example", "any", "Example device", [new RuleCondition("service_name", ConditionOperator.NotEmpty)])]);
        KeyValuePair<string, string>[] values = [new("bluetooth.ble.service_uuid", "0xfe01"), new("bluetooth.ble.service_uuid", "FE02")];

        DeviceMatch match = Assert.Single(
            new DeviceIdentifier(BuiltInCatalog.Catalog, [pack], [services]).Identify("bluetooth.ble", null, values));

        Assert.Equal([EvidenceKind.BluetoothService], match.Evidence);
        Assert.Equal(["Example, Inc."], Assert.Single(match.Basis).Values);
        Assert.Empty(new DeviceIdentifier(BuiltInCatalog.Catalog, [pack], []).Identify("bluetooth.ble", null, values));
    }

    [Theory]
    [InlineData("identifier.cid_org", "wifi", "aa:00:01:00:00:01", "wifi.ssid", "Any", "Owner")]
    [InlineData("identifier.cid_org", "wifi", "a0:00:01:00:00:01", "wifi.ssid", "Any", null)]
    [InlineData("identifier.oui_org", "wifi", "aa:00:01:00:00:01", "wifi.ssid", "Any", null)]
    [InlineData("appearance_name", "bluetooth.ble", null, "bluetooth.ble.appearance", "193", "Timepiece")]
    [InlineData("class_name", "bluetooth.classic", null, "bluetooth.classic.class_of_device", "2098176", "Sound")]
    public void Rules_can_go_by_what_the_other_lists_say(
        string subject, string radioType, string? address, string attribute, string value, string? expected) {
        Registry[] lists = [
            new(RegistryKind.IeeeCid, new Dictionary<string, string> { ["AA0001"] = "Owner" }),
            new(RegistryKind.BtAppearance, new Dictionary<string, string> { ["192"] = "Timepiece" }),
            new(RegistryKind.BtClass, new Dictionary<string, string> { ["001F00:000400"] = "Sound", ["unreadable"] = "Ignored" }),
        ];
        RulePack pack = new("mine", "Mine", 1, [new RuleCategory("any", "Any", CategoryLane.Other)],
            [new Rule("example", "any", "Example", [new RuleCondition(subject, ConditionOperator.NotEmpty)])]);

        IReadOnlyList<DeviceMatch> matches =
            new DeviceIdentifier(BuiltInCatalog.Catalog, [pack], lists).Identify(radioType, address, [new(attribute, value)]);

        Assert.Equal(expected is null ? [] : [expected], matches.SelectMany(m => m.Basis).SelectMany(b => b.Values));
    }

    [Fact]
    public void Lists_complement_each_other_and_a_later_one_of_the_same_kind_wins() {
        Registry small = new(RegistryKind.IeeeMaS, new Dictionary<string, string> { ["A00001222"] = "Skydio Inc." });
        Registry update = new(RegistryKind.IeeeMaL, new Dictionary<string, string> { ["A00001"] = "Nest Labs Inc." });

        DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules(Blocks, small, update);

        Assert.Equal("Nest camera, thermostat or doorbell", Assert.Single(identifier.Identify("wifi", "a0:00:01:00:00:01")).Label);
        Assert.Equal("Skydio drone", Assert.Single(identifier.Identify("wifi", "a0:00:01:22:20:01")).Label);
    }
}
