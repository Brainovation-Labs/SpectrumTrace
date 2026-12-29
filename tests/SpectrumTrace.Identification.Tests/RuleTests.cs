using System.Text;
using System.Text.Json;
using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;

namespace SpectrumTrace.Identification.Tests;

/// <summary>What rules mean, checked without a detour through imports.</summary>
public sealed class RuleTests {
    private static readonly VendorDirectory Vendors = new(
        new Dictionary<string, string> {
            ["A00001"] = "Axis Communications AB",
            ["A00002"] = "SZ DJI TECHNOLOGY CO.,LTD",
            ["A00003"] = "IEEE Registration Authority",
            ["A000031"] = "Flock Safety",
            ["A00003222"] = "Skydio Inc.",
            ["A00004"] = "Cisco Systems, Inc",
            ["A00005"] = "Spring Networks",
            ["A00006"] = "Hewlett Packard Enterprise",
            ["A00007"] = "Hewlett Packard",
            ["A00008"] = "Sonos Inc.",
            ["A00009"] = "SonoSite, Inc.",
            ["A0000A"] = "WatchGuard Video",
            ["A0000B"] = "WatchGuard Technologies, Inc.",
            ["A0000C"] = "PRO-VISION, Inc.",
            ["A0000D"] = "Provision-ISR",
            ["A0000E"] = "Nest Labs Inc.",
            ["A0000F"] = "SAMSARA NETWORKS INC",
        },
        new Dictionary<string, string>());

    private readonly RadioCatalog _catalog = BuiltInCatalog.Catalog;

    /// <summary>Known fixtures, and near misses that must stay unclassified.</summary>
    [Theory]
    [InlineData("wifi", "a0:00:01:00:00:01", "", "Axis camera")]
    [InlineData("wifi", "a2:00:01:00:00:01", "", null)] // Randomized: the prefix says nothing.
    [InlineData("wifi", "a0:00:03:00:00:01", "", null)] // Part of a divided block that nobody listed.
    [InlineData("wifi", "a0:00:03:10:00:01", "", "Flock Safety license plate reader")]
    [InlineData("wifi", "a0:00:03:22:20:01", "", "Skydio drone")]
    [InlineData("wifi", "a0:00:05:00:00:01", "", null)] // "Spring" contains "ring".
    [InlineData("wifi", "a0:00:02:00:00:01", "wifi.ssid=Mavic-1234", "DJI drone or controller")]
    [InlineData("wifi", "a0:00:02:00:00:01", "wifi.ssid=OsmoAction4", null)]
    [InlineData("wifi", "a0:00:04:00:00:01", "", "Cisco access point")]
    [InlineData("wifi", "a0:00:06:00:00:01", "", "HPE Aruba access point")] // The IEEE list doesn't name Aruba.
    [InlineData("wifi", "a0:00:07:00:00:01", "", null)] // HP's printers and laptops.
    [InlineData("wifi", "a0:00:08:00:00:01", "", "Sonos speaker")]
    [InlineData("wifi", "a0:00:09:00:00:01", "", null)] // Ultrasound machines, not speakers.
    [InlineData("bluetooth.classic", "a0:00:04:00:00:01", "", null)] // That rule is for Wi-Fi only.
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Pineapple_A1B2", "WiFi Pineapple with its default name")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Pineapple_Farm", null)]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Somebody's iPhone", "iPhone hotspot")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=FEED", "Tile tracker")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=0000feed-0000-1000-8000-00805f9b34fb", "Tile tracker")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=180F;bluetooth.ble.service_uuid=FCB2", "Tracker away from its owner")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=FFFA", "Drone broadcasting its Remote ID")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=3625", "Flipper Zero")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=845", "Axon body camera, TASER or dock")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=Flipper Ab1c", "Flipper Zero")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=S1a2b3c4d5e6f7081C", "Tesla vehicle")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=2218", "DJI drone or controller")]
    [InlineData("wifi", "a0:00:0a:00:00:01", "", "WatchGuard body camera or car video")]
    [InlineData("wifi", "a0:00:0b:00:00:01", "", null)] // Firewalls.
    [InlineData("wifi", "a0:00:0c:00:00:01", "", "PRO-VISION body camera or car video")]
    [InlineData("wifi", "a0:00:0d:00:00:01", "", null)] // Another company.
    [InlineData("bluetooth.ble", "a0:00:0e:00:00:01", "", "Nest camera, thermostat or doorbell")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=N0A1B", "Nest camera, thermostat or doorbell")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=N0A1B2", null)]
    [InlineData("wifi", "a0:00:0f:00:00:01", "", "Samsara fleet tracker or dashcam")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Netradyne-1234", "Netradyne dashcam")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Driver Inn Guests", null)]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=BLINK-A1B2", "Blink camera in setup mode")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=NTGR_VMB_1234567890", "Arlo base station")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Flock-A1B2C3", "Flock Safety license plate reader")]
    [InlineData("wifi", "02:00:00:00:00:01", "wifi.ssid=Flock-of-Seagulls", null)]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=Penguin-1234567890", "Flock Safety license plate reader")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=1234567890;bluetooth.manufacturer_company_id=2504", "Flock Safety license plate reader")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=1234567890", null)] // Too many things have such a name.
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=2504", null)]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=3100;bluetooth.ble.service_uuid=3200", "Raven gunshot detector (Flock Safety)")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=3100", null)]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=3411;bluetooth.manufacturer_company_id=427", "Ray-Ban or Oakley Meta glasses")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=427", "Meta glasses or headset")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.manufacturer_company_id=208", "Dexcom glucose sensor")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=Meshtastic_1a2b", "Meshtastic radio")]
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.name=Hallway_1a2b", null)] // A renamed one can't be told from others.
    [InlineData("bluetooth.ble", "c0:00:00:00:00:01", "bluetooth.ble.service_uuid=6ba1b218-15a8-461f-9fa8-5dcae273eafd", "Meshtastic radio")]
    [InlineData("cellular.lte", "310_260_1_2", "", null)]
    public void Starter_rules_recognize_known_devices(string type, string identifier, string values, string? expected) {
        RulePack pack = RulePackFile.Parse(RulePackFile.ReadStarter(), _catalog).Value!;

        DeviceClassification result = Compile(pack.Rules).Classify(Device(type, identifier, values));

        Assert.Equal(expected, result.RuleIds.Count == 0 ? null : pack.Rules[(int)result.RuleIds[0]].Label);
    }

    /// <summary>What Wardrive Go says counts, but only where SpectrumTrace has nothing better of its own.</summary>
    [Theory]
    [InlineData("wifi", "wifi.reported_maker=Ring;wifi.reported_category=Ring home camera", "Ring doorbell, camera or alarm")]
    [InlineData("wifi", "wifi.reported_maker=Ring", "Ring doorbell, camera or alarm")] // All that a CSV file says.
    [InlineData("bluetooth.ble", "bluetooth.reported_maker=Nest;bluetooth.reported_category=Nest home camera", "Nest camera, thermostat or doorbell")]
    [InlineData("bluetooth.ble", "bluetooth.reported_category=Apple Find My tracker", "Apple Find My tracker")]
    [InlineData("bluetooth.ble", "bluetooth.reported_maker=Apple;bluetooth.reported_category=Phone", null)]
    [InlineData("bluetooth.ble", "bluetooth.reported_maker=Flipper Zero (White)", "Flipper Zero")]
    [InlineData("bluetooth.ble", "bluetooth.reported_maker=Lovense;bluetooth.reported_category=Lovense toy", null)] // Nobody else's business.
    [InlineData("wifi", "wifi.reported_maker=Axon Networks Inc.;wifi.reported_category=WiFi AP", null)] // Not the body camera company.
    [InlineData("wifi", "wifi.reported_maker=Newcomer;wifi.reported_category=Newcomer CCTV camera", "CCTV camera")]
    [InlineData("wifi", "wifi.reported_maker=Newcomer;wifi.reported_category=Newcomer drone", "Drone")]
    [InlineData("wifi", "wifi.reported_maker=DJI;wifi.reported_category=DJI drone;wifi.ssid=OsmoAction4", null)]
    [InlineData("bluetooth.ble", "bluetooth.name=S1a2b3c4d5e6f7081C;bluetooth.reported_maker=Newcomer;bluetooth.reported_category=Newcomer tracker", "Tesla vehicle")]
    [InlineData("wifi", "wifi.ssid=HP-Print-12-LaserJet;wifi.reported_maker=Flock;wifi.reported_category=Flock camera", "HP printer")]
    [InlineData("wifi", "wifi.ssid=Somebody's iPhone;wifi.reported_maker=Flock;wifi.reported_category=Flock camera", "iPhone hotspot")]
    public void A_reported_verdict_is_used_when_nothing_better_is_known(string type, string values, string? expected) {
        RulePack pack = RulePackFile.Parse(RulePackFile.ReadStarter(), _catalog).Value!;

        DeviceClassification result = Compile(pack.Rules).Classify(Device(type, "02:00:00:00:00:01", values));

        Assert.Equal(expected, result.RuleIds.Count == 0 ? null : pack.Rules[(int)result.RuleIds[0]].Label);
    }

    [Fact]
    public void Rules_about_reported_verdicts_rank_below_all_others_and_never_repeat_each_other() {
        RulePack pack = RulePackFile.Parse(RulePackFile.ReadStarter(), _catalog).Value!;
        ILookup<bool, Rule> rules = pack.Rules.Where(r => !r.Exclusion).ToLookup(r => Evidence.Of(r.When).Contains(EvidenceKind.Reported));
        Assert.True(rules[true].Min(r => r.Priority) > rules[false].Max(r => r.Priority));

        RuleSet compiled = Compile(pack.Rules);
        foreach (string maker in StarterPack.ReportedMakers(pack)) {
            foreach (string kind in (string[])["home camera", "CCTV camera", "body cam", "drone", "tracker", "glasses", "fleet dashcam", "medical device", "mesh radio"]) {
                Assert.Single(compiled.Classify(Device("wifi", "02:00:00:00:00:01", $"wifi.reported_maker={maker};wifi.reported_category={maker} {kind}")).RuleIds);
            }
        }
    }

    /// <summary>A user without the IEEE list must be told which rules that leaves idle. No other list may be needed.</summary>
    [Fact]
    public void Starter_rules_need_no_list_but_the_one_of_the_IEEE() {
        RulePack pack = RulePackFile.Parse(RulePackFile.ReadStarter(), _catalog).Value!;

        Assert.All(pack.Rules, r => Assert.Contains(Evidence.RegistryNeededBy(r.When), (RegistryKind?[])[null, RegistryKind.IeeeMaL]));
        Assert.All(pack.Rules, r => Assert.NotEmpty(Evidence.Of(r.When)));
    }

    [Theory]
    [InlineData("""{"subject":"identifier.oui_org","op":"contains","value":"x"}""", EvidenceKind.AddressBlock, RegistryKind.IeeeMaL)]
    [InlineData("""{"subject":"manufacturer_name","op":"contains","value":"x"}""", EvidenceKind.BluetoothCompany, RegistryKind.BtCompany)]
    [InlineData("""{"subject":"service_name","op":"contains","value":"x"}""", EvidenceKind.BluetoothService, RegistryKind.BtService)]
    [InlineData("""{"subject":"identifier.cid_org","op":"contains","value":"x"}""", EvidenceKind.AddressBlock, RegistryKind.IeeeCid)]
    [InlineData("""{"subject":"appearance_name","op":"eq","value":"x"}""", EvidenceKind.Other, RegistryKind.BtAppearance)]
    [InlineData("""{"subject":"class_name","op":"eq","value":"x"}""", EvidenceKind.Other, RegistryKind.BtClass)]
    [InlineData("""{"subject":"bluetooth.manufacturer_company_id","op":"eq","value":1}""", EvidenceKind.BluetoothCompany, null)]
    [InlineData("""{"subject":"wifi.ssid","op":"eq","value":"x"},{"subject":"identifier.oui_org","op":"contains","value":"x","negate":true}""", EvidenceKind.Name, null)]
    [InlineData("""{"subject":"identifier.oui_org","op":"empty"}""", EvidenceKind.AddressBlock, null)]
    [InlineData("""{"subject":"wifi.auth_mode","op":"eq","value":"open"}""", EvidenceKind.Other, null)]
    public void A_rule_shows_what_it_rests_on_and_what_it_needs(string conditions, EvidenceKind evidence, RegistryKind? needed) {
        IReadOnlyList<RuleCondition> when = Parse(conditions).Value!.Rules[0].When;

        Assert.Equal([evidence], Evidence.Of(when));
        Assert.Equal(needed, Evidence.RegistryNeededBy(when));
    }

    [Fact]
    public void The_headline_is_the_lowest_priority_then_the_highest_confidence() {
        Rule[] rules = [Named("sure", 100, 0.9), Named("unsure", 100, 0.5), Named("urgent", 10, 0.1), Named("late", 200, 1)];

        DeviceClassification result = Compile(rules).Classify(Device("wifi", "a0:00:01:00:00:01", "wifi.ssid=Test"));

        Assert.Equal([2, 0, 1, 3], result.RuleIds);

        static Rule Named(string key, int priority, double confidence) => new(
            key, "any", key, [new RuleCondition("wifi.ssid", ConditionOperator.NotEmpty)], null, priority, confidence);
    }

    [Theory]
    [InlineData("""{"subject":"wifi.ssid","op":"empty"}""", "", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"empty"}""", "wifi.ssid=", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"empty"}""", "wifi.ssid=;wifi.ssid=Named", false)]
    [InlineData("""{"subject":"wifi.ssid","op":"empty","negate":true}""", "wifi.ssid=Named", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"not_empty"}""", "", false)]
    [InlineData("""{"subject":"wifi.ssid","op":"eq","value":"guest"}""", "wifi.ssid=Guest", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"eq","value":"guest","negate":true}""", "wifi.ssid=Other;wifi.ssid=Guest", false)]
    [InlineData("""{"subject":"wifi.ssid","op":"in","value":["a","b"]}""", "wifi.ssid=B", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"contains","value":"cam"}""", "wifi.ssid=MyCamera", true)]
    [InlineData("""{"subject":"wifi.ssid","op":"regex","value":"^cam"}""", "wifi.ssid=Camera", false)]
    [InlineData("""{"subject":"identifier.oui24","op":"eq","value":"a00001"}""", "", true)]
    [InlineData("""{"subject":"identifier.is_laa","op":"eq","value":false}""", "", true)]
    public void Conditions_hold_as_described(string condition, string values, bool expected) {
        Rule rule = Parse(condition).Value!.Rules[0];

        Assert.Equal(expected, Compile([rule]).Classify(Device("wifi", "a0:00:01:00:00:01", values)).RuleIds.Count == 1);
    }

    [Theory]
    [InlineData("""{"subject":"wifi.sid","op":"empty"}""", "nothing called 'wifi.sid'")]
    [InlineData("""{"subject":"wifi.ssid","op":"empty","value":"x"}""", "takes no value")]
    [InlineData("""{"subject":"wifi.ssid","op":"eq"}""", "can't be compared")]
    [InlineData("""{"subject":"wifi.ssid","op":"in","value":"a"}""", "needs a list")]
    [InlineData("""{"subject":"wifi.ssid","op":"range","value":[1,2]}""", "isn't a number")]
    [InlineData("""{"subject":"wifi.ssid","op":"regex","value":"(a"}""", "can't be used")]
    [InlineData("""{"subject":"wifi.ssid","op":"regex","value":"(a)\\1"}""", "can't be used")]
    [InlineData("""{"subject":"wifi.ssid","op":"matches","value":"a"}""", "can't be read")]
    [InlineData("""{"subject":"wifi.ssid","op":"eq","valeu":"a"}""", "can't be read")]
    [InlineData("""{"subject":"bluetooth.ble.service_uuid","op":"eq","value":"FEEDX"}""", "can't be compared")]
    public void Rules_that_could_never_work_are_refused_with_the_reason(string condition, string reason) =>
        Assert.Contains(reason, Parse(condition).Error!.Message, StringComparison.Ordinal);

    /// <summary>Whoever writes a pack can't put an unverifiable verdict before a finding of the library's own.</summary>
    [Fact]
    public void A_rule_about_a_reported_verdict_comes_last_whatever_its_priority() {
        RuleSet rules = Compile([
            Rule("reported", 1, 1, new RuleCondition(DerivedSubject.ReportedMaker, ConditionOperator.NotEmpty)),
            Rule("own", 900, 0.1, new RuleCondition("wifi.ssid", ConditionOperator.NotEmpty)),
        ]);

        Assert.Equal([1, 0], rules.Classify(Device("wifi", "02:00:00:00:00:01", "wifi.ssid=x;wifi.reported_maker=y")).RuleIds);
    }

    [Fact]
    public void A_hit_names_the_values_that_made_each_condition_hold() {
        RuleSet rules = Compile([
            Rule("one", 100, 1, Text("wifi.ssid", "\"Lobby\"", ConditionOperator.Prefix), Text(DerivedSubject.Organization, "\"Axis\"", ConditionOperator.Prefix),
                Text("wifi.ssid", "\"Guest\"", ConditionOperator.Prefix) with { Negate = true }),
        ]);

        RuleHit hit = Assert.Single(rules.Classify(Device("wifi", "a0:00:01:00:00:01", "wifi.ssid=Lobby 1;wifi.ssid=Other;wifi.ssid=Lobby 2")).Hits);

        Assert.Equal(["wifi.ssid", DerivedSubject.Organization], hit.Basis.Select(b => b.Subject));
        Assert.Equal(["Lobby 1", "Lobby 2"], hit.Basis[0].Values);
        Assert.Equal(["Axis Communications AB"], hit.Basis[1].Values);
    }

    /// <summary>What an exclusion takes away stays visible, so that somebody can disagree with it.</summary>
    [Fact]
    public void Excluded_rules_are_kept_apart() {
        RulePack pack = RulePackFile.Parse(RulePackFile.ReadStarter(), _catalog).Value!;

        DeviceClassification result = Compile(pack.Rules).Classify(Device("wifi", "a0:00:02:00:00:01", "wifi.ssid=OsmoAction4"));

        Assert.Empty(result.Hits);
        Assert.Equal("osmo_network", pack.Rules[(int)Assert.Single(result.Exclusions).RuleId].Key);
        Assert.Equal("dji", pack.Rules[(int)Assert.Single(result.Excluded).RuleId].Key);
    }

    /// <summary>Negated conditions can hold for a device that has no values at all, so such rules need to be tried on all.</summary>
    [Fact]
    public void A_rule_of_negated_conditions_only_applies_to_a_device_without_values() {
        RuleSet rules = Compile([Rule("none", 100, 1, new RuleCondition("wifi.ssid", ConditionOperator.Empty))]);

        Assert.Empty(Assert.Single(rules.Classify(Device("wifi", "02:00:00:00:00:01", "")).Hits).Basis);
        Assert.Empty(rules.Classify(Device("wifi", "02:00:00:00:00:01", "wifi.ssid=x")).Hits);
    }

    /// <summary>More names than the engine remembers answers for, from several threads.</summary>
    [Fact]
    public void Many_different_names_change_nothing() {
        RuleSet rules = Compile([Rule("even", 100, 1, Text("wifi.ssid", "\"[02468]$\"", ConditionOperator.Regex))]);

        int[] wrong = [.. Enumerable.Range(0, 150_000).AsParallel()
            .Where(i => rules.Classify(new DeviceFacts(i, BuiltInCatalog.Wifi.Code, "02:00:00:00:00:01",
                new[] { $"Net {i % 100_000}" }.ToLookup(_ => "wifi.ssid"))).Hits.Count != 1 - (i % 2))];

        Assert.Empty(wrong);
    }

    /// <summary>A pattern that takes other engines longer than the age of the universe on this name.</summary>
    [Fact(Timeout = 10_000)]
    public async Task A_malicious_name_cannot_stall_a_pattern() {
        Rule rule = Parse("""{"subject":"wifi.ssid","op":"regex","value":"^(a+)+$"}""").Value!.Rules[0];

        await Task.Run(() => Assert.Empty(
            Compile([rule]).Classify(Device("wifi", "a0:00:01:00:00:01", $"wifi.ssid={new string('a', 5_000)}!")).RuleIds),
            TestContext.Current.CancellationToken);
    }

    private static Rule Rule(string key, int priority, double confidence, params RuleCondition[] conditions) =>
        new(key, "any", key, conditions, Priority: priority, Confidence: confidence);

    private static RuleCondition Text(string subject, string json, ConditionOperator op) =>
        new(subject, op, JsonDocument.Parse(json).RootElement);

    private Result<RulePack> Parse(string condition) => RulePackFile.Parse(Encoding.UTF8.GetBytes(
        $$"""
        {
          "code": "test", "name": "Test", "version": 1,
          "categories": [{ "code": "any", "name": "Any", "lane": "other" }],
          "rules": [{ "key": "one", "category": "any", "label": "One", "when": [{{condition}}] }]
        }
        """), _catalog);

    /// <summary>Rules get their position as their id.</summary>
    private RuleSet Compile(IReadOnlyList<Rule> rules) {
        RuleCompiler compiler = new(_catalog);
        return new RuleSet(rules.Select((r, i) => compiler.Compile(i, r).Value!), Vendors);
    }

    private DeviceFacts Device(string type, string identifier, string values) => new(
        1, RadioTypeCode.Parse(type), identifier,
        values.Split(';').Select(v => v.Split('=', 2)).Where(v => v.Length == 2)
            .ToLookup(v => v[0], v => {
                AttributeDefinition attribute = _catalog.EffectiveAttributes(RadioTypeCode.Parse(type)).Single(a => a.Key == v[0]);
                Assert.True(AttributeValue.TryParse(attribute, v[1], out AttributeValue value));
                return value.Text;
            }));
}
