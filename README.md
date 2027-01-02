# SpectrumTrace

SpectrumTrace is a set of .NET libraries for working with wireless surveys ("wardriving"). It answers two questions:

1. **What is this device?** Rules turn an address, a name and Bluetooth details into findings such as "surveillance camera" or "item tracker", with a confidence and the kind of evidence behind each.
2. **What is in this capture?** Readers turn the files of WiGLE, Wardrive Go, Kismet, airodump-ng and others, packet captures and GPS tracks into one common kind of record.

It has no user interface, keeps no database and makes no network requests, except to [download the address and company lists](#downloading-the-lists) when a program asks for that. So any .NET 10 program can use it: a desktop app, a web service or a script.

**Status:** version 0.6.0, an early version. Its public interface can still change.

## Contents

- [Packages](#packages)
- [Installing](#installing)
- [Quick start](#quick-start)
- [Identifying devices](#identifying-devices)
- [Address and company lists](#address-and-company-lists)
- [Writing your own rules](#writing-your-own-rules)
- [Reading captures](#reading-captures)
- [Kismet databases as objects](#kismet-databases-as-objects)
- [From a capture to an identification](#from-a-capture-to-an-identification)
- [Radio types and attributes](#radio-types-and-attributes)
- [Value types](#value-types)
- [Errors](#errors)
- [Threads](#threads)
- [Limits](#limits)
- [Privacy and responsible use](#privacy-and-responsible-use)
- [Building and testing](#building-and-testing)
- [Extending the library](#extending-the-library)
- [License and notices](#license-and-notices)

## Packages

| Package | What it does | What it needs |
|---|---|---|
| `SpectrumTrace.Domain` | Value types (addresses, positions, signal strength, times), and the radio types: their attributes, how each tells its devices apart, and types of your own | Nothing |
| `SpectrumTrace.Identification` | The rule engine, the starter rules, and the reader and downloader for the IEEE and Bluetooth lists | `SpectrumTrace.Domain` |
| `SpectrumTrace.Importers` | The capture readers | `SpectrumTrace.Domain`, `Microsoft.Data.Sqlite` |

`Identification` and `Importers` don't depend on each other. A program that only identifies devices never gets SQLite, and one that only reads captures never gets the rules.

## Installing

The packages aren't on nuget.org. Build them from this repository with the .NET SDK 10.0.4xx:

```
dotnet pack SpectrumTrace.slnx
```

They end up in `artifacts/packages`. In the program that is to use them, put a `nuget.config` next to the project or solution, with the path to that folder or to a copy of it:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="SpectrumTrace" value="../SpectrumTrace/artifacts/packages" />
  </packageSources>
</configuration>
```

Then add what you need:

```
dotnet add package SpectrumTrace.Identification
dotnet add package SpectrumTrace.Importers
```

NuGet keeps a copy of every package version it has installed. If you change the library, raise `Version` in `Directory.Build.props` before you pack again, or other programs will keep using the old copy.

## Quick start

The examples are complete programs. They rely on the implicit usings that new .NET projects have switched on.

```csharp
using SpectrumTrace.Identification;

DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules();

foreach (DeviceMatch match in identifier.Identify("wifi", "a0:00:01:00:00:01", [new("wifi.ssid", "Flock-A1B2C3")])) {
    Console.WriteLine($"{match.Label}: {match.Category.Name}, confidence {match.Confidence}, based on {string.Join(", ", match.Evidence)}");
}
```

It prints:

```
Flock Safety license plate reader: Flock cameras, confidence 0.85, based on Name
```

This device is recognized by its name. Most manufacturers are recognized by address, which needs a list that the library can download: see [Address and company lists](#address-and-company-lists).

## Identifying devices

`DeviceIdentifier.Identify` takes three things:

| Parameter | Meaning |
|---|---|
| `radioType` | A type from the catalog, such as `wifi` or `bluetooth.ble` |
| `address` | The device's address in any common notation, or null. If it can't be read as an address, only the values count. |
| `values` | What else is known, by attribute key, such as `wifi.ssid`. A key can appear more than once. |

It returns a list of `DeviceMatch`, the headline first. **An empty list means that no rule applies**, not that the device is harmless.

| Property | Meaning |
|---|---|
| `Label` | What the device was recognized as |
| `Category` | The group it belongs to, with `Code`, `Name`, `Lane` and `Color` |
| `Confidence` | From 0 to 1. The rule author's estimate, not a measured hit rate. |
| `Evidence` | What the finding rests on: `AddressBlock`, `BluetoothCompany`, `BluetoothService`, `Name`, `Reported` or `Other` |
| `Basis` | The device's own values that the rule went by, for each subject it looked at |
| `Rule` | The rule itself, including its notes |

**Names must come from the catalog.** An unknown radio type or attribute throws an `ArgumentException`, because it would otherwise look like an unremarkable device.

**Create one `DeviceIdentifier` and keep it.** It compiles all rules when it is created.

A program that keeps its rules in a database can use `RuleCompiler`, `RuleSet` and `VendorDirectory` directly. `RuleSet.AttributeKeys` then says which attributes the rules need, so that nothing else has to be loaded. `RuleSet.Classify` also returns what exclusions took away (`Excluded`) and which exclusions did it (`Exclusions`).

### The starter rules

The library comes with 152 rules in 21 categories:

| Category | Code | Lane | Rules |
|---|---|---|---|
| Flock cameras | `flock_camera` | Surveillance | 5 |
| CCTV cameras | `cctv_camera` | Surveillance | 19 |
| Home cameras and doorbells | `home_camera` | Surveillance | 38 |
| Police cameras | `police_camera` | Surveillance | 9 |
| Drones | `drone` | Surveillance | 10 |
| Action cameras | `action_camera` | Surveillance | 3 |
| Smart glasses | `smart_glasses` | Surveillance | 5 |
| Gunshot sensors | `gunshot_sensor` | Surveillance | 2 |
| Fleet cameras and trackers | `fleet` | Surveillance | 10 |
| RF and attack tools | `rf_tool` | Attack | 4 |
| Wi-Fi attack platforms | `wifi_attack` | Attack | 2 |
| Wardriving rigs | `wardriving` | Attack | 1 |
| Trackers | `tracker` | Tracking | 13 |
| Police and two-way radios | `police_radio` | Other | 3 |
| Vehicles | `vehicle` | Consumer | 1 |
| Health devices | `health` | Consumer | 6 |
| Watches and fitness | `wearable` | Consumer | 3 |
| Mesh radios | `mesh_radio` | Other | 5 |
| Access points and network equipment | `access_point` | Infrastructure | 8 |
| Hotspots | `hotspot` | Consumer | 2 |
| Home devices | `home_device` | Consumer | 3 |

Two of the drone rules are exclusions: they keep DJI's Osmo cameras from being taken for drones.

The pack names 11 more categories that have **no rules yet**: `alpr_camera`, `covert_camera`, `deauther`, `intercept`, `retail_beacon`, `police_radar`, `ems_medical`, `train`, `vehicle_security`, `adult`, `cell_tower`. A program can show them, and your own packs can fill them, but nothing is ever found in them until then.

Which brand belongs to which camera category is this project's own judgment. Several makers sell to homes and to businesses alike.

What the rules look at decides what you must supply. A rule can use more than one of these:

| Rules | Look at | You supply |
|---|---|---|
| 55 | Who registered the address block | The IEEE's list MA-L |
| 49 | What the capturing app took the device for | `reported_maker` or `reported_category`, for example from a Wardrive Go backup |
| 20 | The company number in Bluetooth messages | `bluetooth.manufacturer_company_id` |
| 21 | The name of a network or device | `wifi.ssid` or `bluetooth.name` |
| 8 | A Bluetooth LE service | `bluetooth.ble.service_uuid` |

## Address and company lists

`RegistryFile.Read` reads these files. It recognizes them by their contents and returns null for anything else.

| List | Publisher | File | `RegistryKind` |
|---|---|---|---|
| MA-L, address blocks of 24 bits | IEEE Registration Authority | CSV | `IeeeMaL` |
| MA-M, blocks of 28 bits | IEEE Registration Authority | CSV | `IeeeMaM` |
| MA-S, blocks of 36 bits | IEEE Registration Authority | CSV | `IeeeMaS` |
| IAB, older blocks of 36 bits | IEEE Registration Authority | CSV | `IeeeIab` |
| CID, company IDs of 24 bits | IEEE Registration Authority | CSV | `IeeeCid` |
| Company identifiers | Bluetooth SIG, Assigned Numbers | YAML | `BtCompany` |
| Service numbers: standard services, and those assigned to companies and to other organizations | Bluetooth SIG, Assigned Numbers | YAML, three files | `BtService` |
| Appearance values: what a Bluetooth LE device can say it looks like | Bluetooth SIG, Assigned Numbers | YAML | `BtAppearance` |
| Classes of device: what a Bluetooth Classic device can say it is | Bluetooth SIG, Assigned Numbers | YAML | `BtClass` |

The library contains none of these lists. It can download them from their publishers, or read files that you supply. Check the publishers' terms before you redistribute them: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

### Downloading the lists

`RegistryFolder` downloads all of these lists into a folder and loads them from there:

```csharp
using SpectrumTrace.Identification;

RegistryFolder folder = new("lists");
using HttpClient client = new();
foreach (RegistryUpdate update in await folder.UpdateAsync(client)) {
    Console.WriteLine($"{update.Source.FileName}: {update.Status}, {update.Registry?.Entries.Count ?? 0} entries {update.Error?.Message}");
}

DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules(folder.Load());
Console.WriteLine(identifier.Identify("wifi", "a0:00:01:00:00:01").Count);
```

- **Only `UpdateAsync` uses the network.** `Load` reads what is in the folder, so a program can work offline once it has the lists.
- **Without further arguments, `UpdateAsync` takes care of every list in the table above.** `kinds` picks single ones.
- **A list is downloaded again when its file is older than seven days,** missing or damaged. `MaximumAge` changes that limit: see [how often to update](#how-often-to-update).
- **A failed download doesn't stop the others.** It gives the status `Failed` and an `Error`, and the file from before stays in place and in use.
- **An answer that isn't the expected list is refused,** such as a web page that asks visitors to wait.
- **The files keep their published names:** `oui.csv`, `mam.csv`, `oui36.csv`, `iab.csv`, `cid.csv`, `company_identifiers.yaml`, `service_uuids.yaml`, `member_uuids.yaml`, `sdo_uuids.yaml`, `appearance_values.yaml` and `class_of_device.yaml`. If a publisher can't be reached from your program, download the file by hand and put it there.
- `RegistryFolder.Sources` has the addresses. The IEEE's are those on its [Registration Authority page](https://standards.ieee.org/products-programs/regauth/), and the Bluetooth SIG's lists are in its [public repository](https://bitbucket.org/bluetooth-SIG/public).

### How often to update

**Once a month is enough for most uses.** Update once a week if you survey regularly and new devices matter to you, and right before an analysis that others will rely on. Checking more than once a day gains nothing, because the IEEE [updates its lists once every 24 hours](https://standards.ieee.org/products-programs/regauth/).

A program can call `UpdateAsync` at every start, because it only downloads what is older than seven days. All lists together are about 6 MB. To change the limit, set it once for the folder, or pass it to a single call:

```csharp
using SpectrumTrace.Identification;

RegistryFolder folder = new("lists") { MaximumAge = TimeSpan.FromDays(30) };
using HttpClient client = new();
await folder.UpdateAsync(client); // Downloads what is older than 30 days.
await folder.UpdateAsync(client, TimeSpan.Zero); // Downloads everything now.
```

An old list doesn't become wrong as much as incomplete: devices with newer numbers are found without a manufacturer or a name, and rules that need one don't apply to them. A few entries do change or disappear. This is how fast the lists grew when it was measured on 2026-12-29:

| List | Entries | What a copy lacked |
|---|---|---|
| MA-L | 40,793 | 8,267 after 52 months, about 160 a month |
| MA-M | 6,766 | 2,376 after 52 months, about 46 a month |
| MA-S | 7,374 | 2,345 after 52 months, about 45 a month |
| IAB | 4,575 | None after 52 months |
| Company identifiers | 4,086 | 9 after 30 days, 54 after 91 days, 291 after a year |
| Service numbers of companies | 732 | 6 after 30 days, 23 after 91 days, 50 after a year |

The Bluetooth SIG changed the other service numbers, the appearance values and the classes of device one to four times a year in 2025 and 2026. How often the CID list grows wasn't measured. The IEEE's numbers come from a comparison with the copies of August 2022 in Debian's package `ieee-data`, and those of the Bluetooth SIG from the history of its [public repository](https://bitbucket.org/bluetooth-SIG/public).

### Lists that aren't covered

The two publishers have more lists, but these don't help to tell what a device in a survey is:

- **IEEE:** manufacturer IDs (`MAN_ID`), operator IDs (`OpID`) and EtherTypes. No attribute of the built-in radio types holds such a number.
- **Bluetooth SIG:** numbers used within a connection or a protocol, such as those of characteristics, descriptors, units and mesh messages.

### Reading files that you have


```csharp
using SpectrumTrace.Identification;

List<Registry> registries = [];
foreach (string path in new[] { "oui.csv", "company_identifiers.yaml" }) {
    using FileStream file = File.OpenRead(path);
    registries.Add(RegistryFile.Read(file) ?? throw new InvalidDataException($"{path} isn't a list that SpectrumTrace knows."));
}

DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules(registries);
Console.WriteLine(identifier.Identify("wifi", "a0:00:01:00:00:01").Count);
```

- **Without MA-L, 55 of the starter rules find nothing,** and the library doesn't warn about it. `Evidence.RegistryNeededBy` says which list a rule's conditions need.
- **The most specific block wins.** The IEEE splits some 24-bit blocks between several organizations. MA-M, MA-S and IAB tell those apart.
- **Randomized addresses have no manufacturer.** Software chose them, so the lists of address blocks aren't consulted. Such an address can begin with a company ID (CID), and `identifier.cid_org` says whose. That is who defined the address, not who made the device, and a random address can begin with one by chance.
- **The Bluetooth lists aren't needed by the starter rules,** which compare the numbers themselves. They serve your own rules that test `manufacturer_name`, `service_name`, `appearance_name` or `class_name`.
- **A service number can stand for a company.** `service_name` is the name of the service for standard ones, such as those for heart rate or battery, and otherwise the name of the company or organization that got the number. Only UUIDs that have a short form of four digits are listed.
- **Other files with UUIDs are refused,** such as the Bluetooth SIG's list of characteristics.

## Writing your own rules

A rule pack is a JSON file. This one finds a network by name and Bluetooth devices by company number:

```json
{
  "code": "mine",
  "name": "My rules",
  "version": 1,
  "categories": [
    { "code": "my_places", "name": "My places", "lane": "other", "color": "#1F63C6" }
  ],
  "rules": [
    {
      "key": "lobby",
      "category": "my_places",
      "label": "Lobby network",
      "radio_type": "wifi",
      "priority": 10,
      "confidence": 0.9,
      "when": [
        { "subject": "wifi.ssid", "op": "eq", "value": "Lobby" }
      ]
    },
    {
      "key": "test_beacon",
      "category": "my_places",
      "label": "Test beacon",
      "radio_type": "bluetooth",
      "when": [
        { "subject": "bluetooth.manufacturer_company_id", "op": "in", "value": [65535] },
        { "subject": "bluetooth.name", "op": "prefix", "value": "Beacon" }
      ]
    }
  ]
}
```

Use it together with the starter rules, or leave those out:

```csharp
using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Identification;

RadioCatalog catalog = BuiltInCatalog.Catalog;
Result<RulePack> mine = RulePackFile.Parse(File.ReadAllBytes("my-rules.json"), catalog);
if (!mine.IsSuccess) {
    Console.WriteLine(mine.Error.Message);
    return;
}

RulePack starter = RulePackFile.Parse(RulePackFile.ReadStarter(), catalog).Value!;
DeviceIdentifier identifier = new(catalog, [mine.Value, starter], []); // The last list takes the registries.
Console.WriteLine(identifier.Identify("wifi", null, [new("wifi.ssid", "Lobby")])[0].Label);
```

A pack with a mistake is refused as a whole, and the message says what is wrong. A misspelled setting is a mistake too.

### Settings of a rule

| Setting | Required | Meaning |
|---|---|---|
| `key` | Yes | Identifies the rule within its pack |
| `category` | Yes | The code of one of the pack's categories |
| `label` | Yes | What the device is |
| `when` | Yes | The conditions, at least one. **All of them must hold.** Write alternatives as separate rules. |
| `radio_type` | No | Limits the rule to this type and its subtypes |
| `priority` | No | The matching rule with the lowest number gives the headline. 100 if left out. |
| `confidence` | No | From 0 to 1. 0.8 if left out. |
| `exclusion` | No | `true` takes devices out of a category instead of putting them into one. It counts for the rules of every pack. |
| `excludes` | No | For exclusions, the category in question. If left out, all of them. |
| `notes` | No | For people |

Between rules of equal priority, the higher confidence comes first, and then the order of the packs and rules.

**Rules that look at `reported.maker` or `reported.category` come after all others, whatever their priority.** Nobody can check what the capturing app went by, so its verdict never hides a finding of the rules themselves.

A pack can also state its `license` and `source`. A category has a `code`, a `name`, a `lane` and, if you like, a `color` such as `#1F63C6`. The lanes are `surveillance`, `tracking`, `attack`, `infrastructure`, `consumer` and `other`. Packs share categories by code, and the first pack to bring one decides on its name, lane and color.

### Subjects

| Subject | What it is |
|---|---|
| Any attribute key | A value of the device, such as `wifi.ssid`: see [Radio types and attributes](#radio-types-and-attributes) |
| `identifier` | The address in its canonical form, such as `a0:00:01:00:00:01` |
| `identifier.oui24` | The first 24 bits of a manufacturer-assigned address, such as `A00001` |
| `identifier.oui_org` | Who registered the address block (needs an IEEE list) |
| `identifier.is_laa` | `true` when software chose the address, as with randomized ones |
| `identifier.cid_org` | Whose company ID a software-chosen address begins with (needs the IEEE's list CID) |
| `manufacturer_name` | The name behind the Bluetooth company number (needs the list of company identifiers) |
| `service_name` | The names behind the Bluetooth LE service numbers (needs the lists of service numbers) |
| `appearance_name` | What a Bluetooth LE device says it looks like: the category, and the kind within it (needs the appearance values) |
| `class_name` | What a Bluetooth Classic device says it is: its major and minor class, and its kinds of service (needs the classes of device) |
| `reported.maker`, `reported.category` | What the capturing app took the device for |

### Operators

| Operator | `value` | Holds when the subject |
|---|---|---|
| `eq` | One value | is this value |
| `in` | A list | is one of these |
| `prefix` | Text | begins with this |
| `contains` | Text | contains this |
| `regex` | A pattern | matches it. Lookarounds and backreferences aren't available, so that no pattern can hang the program. |
| `range` | Two numbers | lies between them, both included. `null` leaves a side open. |
| `empty`, `not_empty` | None | has no value, or has one |

- Upper and lower case make no difference in text, **except in `regex`**. Begin a pattern with `(?i)` to ignore case there.
- When a subject has several values, one that passes is enough.
- `"negate": true` turns a condition around: no value may pass.

## Reading captures

| Format | Code | Records | Support |
|---|---|---|---|
| WiGLE CSV | `wigle_csv` | One per sighting | Tested |
| WiGLE app, database backup | `wigle_sqlite` | One per sighting, a summary per network without a sighting, then the phone's route | Tested |
| Wardrive Go CSV | `wardrive_go_csv` | One per sighting | Tested |
| Wardrive Go, database from a backup | `wardrive_go_sqlite` | One per logged sighting, a summary per device, a summary per cell tower, then a summary per aircraft | Tested |
| Wardrive Go, aircraft (JSON) | `wardrive_go_aircraft` | A summary per aircraft, [without a time](#wardrive-go) | Tested |
| Kismet database (`.kismet`) | `kismet_db` | One per packet that names its sender, then a summary per device | Tested |
| Kismet XML (`.netxml`, `.xml`) | `kismet_netxml` | A summary per network and per client | Tested, positions only with simulated ones |
| Kismet CSV (`.kismet.csv`, `.csv`) | `kismet_csv` | A summary per network | Tested, positions only with simulated ones |
| airodump-ng log (`.log.csv`) | `airodump_log` | One per reading | Tested, except positions |
| airodump-ng CSV (`-01.csv`) | `airodump_summary` | A summary per access point and per client | Tested |
| Packet capture (`.pcap`, `.cap`) | `pcap` | One per Wi-Fi frame that names its sender | Tested, except positions and PPI headers |
| Packet capture (`.pcapng`) | `pcapng` | One per Wi-Fi frame that names its sender | **Experimental** |
| KML | `kml` | Depends on the program, see [below](#kml-and-kmz) | Tested with WiGLE's files |
| KMZ | `kmz` | The same as KML | **Experimental** |
| GPX track | `gpx` | One per track point | Tested |
| NMEA log of a GPS receiver | `nmea` | One per point with a fix | **Experimental** |
| Vistumbler detailed CSV | `vistumbler_csv` | One per reading | **Experimental** |

**Experimental** means that a reader was written from descriptions of the format and tested with made-up files, or that the real files lacked something important, such as signal strengths. Compare what it gives with what you expect. `CaptureFormat.Untested` says what exactly hasn't been checked.

Every format except databases and KMZ can also be compressed with gzip.

```csharp
using SpectrumTrace.Importers;

string path = Path.GetFullPath("capture.csv"); // Must be a full path.
CaptureFormat? format = CaptureFormats.Find(CaptureFormats.Detector.Detect(path));
if (format is null) {
    Console.WriteLine("SpectrumTrace can't read this file.");
    return;
}

if (format.Support == FormatSupport.Experimental) {
    Console.WriteLine($"{format.Name} is experimental. Not checked: {format.Untested}");
}

// Only a few formats need the time zone. Ask the user for it, because a wrong one shifts everything by hours.
ImportOptions options = new(TimeZone: format.NeedsTimeZone ? TimeZoneInfo.Local : null);

using ICaptureReader reader = format.Importer.Open(path, options);
foreach (SourceRecord record in reader.Read()) {
    Console.WriteLine(record.Problem is null
        ? $"{record.ObservedAt} {record.RadioType} {record.Identifier} {record.Signal} dBm"
        : $"{record.Key}: {record.Problem}");
}

foreach ((string note, long count) in reader.Notes) {
    Console.WriteLine($"{note}: {count}");
}
```

- **Files are recognized by their contents,** never by their names.
- **Files are never changed.** Databases are opened read-only, and no journal files appear next to them.
- **Records come one at a time,** so the file is never loaded as a whole. The one exception is the small aircraft list. Call `Read` once per reader, and open the file again for another pass.
- **The order is always the same** for the same file and options, and so is each record's `Key`. An interrupted import can therefore continue where it stopped.
- **A bad line doesn't end the import.** It becomes a record with a `Problem` and, for text files, its original text in `Raw`. airodump-ng's CSV files can contain network passwords; those are never read, and `Raw` leaves them out.
- **`Notes` count what didn't become a record,** such as frames without a sender, and what is worth knowing about those that did. They are complete once `Read` has ended. For databases, `not_read:` and the name of a table counts the rows of each table that isn't read, such as `not_read:pmkids`.
- **`Details`** says what the file tells about itself, such as `format_version` or `kismet_version`. For databases and CSV files it is there from the start, for the others once `Read` has ended.
- **`ReadDevices`** gives only the summaries of a Kismet database, for programs that want the names of the devices before their packets. It can be called before `Read`. For other formats it gives nothing.
- **`PrivacyZones`** lists the zones that are switched on in a Wardrive Go backup. The records aren't filtered by them: the backup contains sightings in those zones, and it is up to your program to leave them out. The note `privacy_zones_switched_off` counts the others, and `privacy_zones_unreadable` those that are switched on but lack a usable position or radius: what lies in them can't be told.
- **`DescribeSession`** says what the file knows about a record's `Session`, such as the phone or the receiver.

### What a record holds

| Property | Meaning |
|---|---|
| `Key` | Identifies the record within its file |
| `RadioType` | The **file's own word** for the radio, such as `WIFI`, `BLE` or `IEEE802.11/Wi-Fi AP` |
| `Identifier` | The device's address. For cell towers, `mcc-mnc-area-cell`. `RadioType.TryIdentify` checks it: see [Radio types](#radio-types-and-attributes). |
| `ObservedAt`, `WindowEnd` | When, in UTC. `WindowEnd` is set for records that cover a stretch of time. |
| `WrittenTime`, `TimeIssue`, `ClockShift` | The time as the file has it, why there is no `ObservedAt`, and whether a change of the clocks made a local time doubtful. A phone that didn't know the time yet writes 1970; such records get no `ObservedAt`. `LacksOffset` is true if the time was written without its offset from UTC. The format then says where the clock was, or else `ImportOptions.TimeZone`. The readers of Wardrive Go's and Kismet's databases don't set these properties. |
| `Latitude`, `Longitude`, `AltitudeMeters`, `AccuracyMeters` | Where, in degrees and meters |
| `PositionOf` | Whose position it is: the `Receiver`'s, the `Transmitter`'s own, or `Unknown` if the file doesn't say |
| `Signal`, `SignalMean` | Signal strength in dBm |
| `FrequencyMhz`, `Channel` | For Wi-Fi, and for whatever Kismet gives a frequency. Channels are counted as the radio type counts them. `IsChannelDerived` is true if the file gives only the frequency, and the channel was worked out from it. |
| `Kind` | `RawEncounter` (one sighting), `Windowed` (several packets combined), `SourceSummary` (the file's own summary of a device) or `TrackPoint` (where the receiver was; no device) |
| `PacketCount` | How many packets or sightings are behind it, if known |
| `Session` | Groups what one receiver captured in one go |
| `Layout` | For KML, which of the [layouts](#kml-and-kmz) the placemark has: `wigle_app_export`, `wigle_net_download`, `wigle_site_survey` or `generic` |
| `Fields` | Everything else, under the names the file uses |
| `Problem`, `Raw` | See above |

**The numbers are as the file has them.** Files contain positions of 0, 0 and impossible signal strengths. Check them with the [value types](#value-types) before you use them.

**Don't count summaries as sightings.** For devices that also have sightings of their own, a summary repeats them.

### WiGLE and Wardrive Go

- A CSV file needs only the columns `MAC` and `FirstSeen`; the others can be missing or in any order. A row with too few or too many cells gets a `Problem`, and its cells are in `Fields` as far as they can be told apart.
- **A name can contain a line break,** which spreads its row over several lines. The lines are put together again if that gives a complete row. `Raw` has the row as it was written.
- **The route** in WiGLE's database consists of `TrackPoint` records, with one `Session` per run.
- In Wardrive Go's database, `written_name` has the name as the app stored it wherever `Fields` gives it differently.

### Kismet databases

- **Summaries say more than packets.** The summary of a device has its names and details as fields. Kismet makes up a hardware address for aircraft, sensors, cell towers and drones; the summary has the real identifier in `Identifier` instead, if the file knows it. The packets of the same device still have the made-up address.
- **Aircraft and drones:** once Kismet knew their position, some versions stored that one, and before that the receiver's. The file doesn't say which it is, so `PositionOf` is `Unknown`.
- **Large files:** packets come in the order of time, to the second. For that, only their numbers are sorted, so the temporary files stay much smaller than the capture.
- **Packets without a position** become records without one, and `packets_without_position` counts them. Kismet writes the position 0, 0 when it had none.
- A Wi-Fi packet is credited to the transmitter in its header, as in [packet captures](#packet-captures).
- **Messages without a packet,** which Kismet keeps in a table of its own, aren't read. `messages_not_read` counts them. The devices that sent them still have a summary.
- The details of aircraft, cell towers, IEEE 802.15.4 devices, sensors and drones were taken from Kismet's source code and tested with made-up data only.
- Devices that a Bluetooth LE sniffer heard (`phy` is `BTLE`) have the fields `service_uuid`, `manuf_company_id` (four hexadecimal digits), `appearance` and `random_address_type`, if the version of Kismet wrote them. They were taken from Kismet's source code and tested with made-up data only.
- For more than the records tell, see [Kismet databases as objects](#kismet-databases-as-objects).

### Kismet: combining packets

Kismet stores every packet, which can make millions of records. `new ImportOptions(KismetReduction: 5)` combines up to five consecutive packets of a device from the same receiver, provided that they lie within ten seconds. The result has their mean position, the strongest signal, and the mean signal. The choices are 1 (off), 2 and 5.

### Local times

airodump-ng and older versions of Kismet write the local time of the capturing computer, without saying where it was. For these formats `NeedsTimeZone` is true, and `Open` throws an `ImportFormatException` unless you set `ImportOptions.TimeZone`.

airodump-ng also writes a packet capture with UTC times. If that file is still in the same folder under its original name (`survey-01.cap` beside `survey-01.csv`), the time zone is checked against it. A zone that can't be right is refused, and the message says which offset from UTC the computer's clock had.

- A time that occurred twice, because the clocks were set back, is taken as the earlier one. `ClockShift` is then `Repeated`.
- A time that never occurred, because the clocks were set forward, is moved forward by as much. `ClockShift` is then `Skipped`.
- KML files of unknown programs can also have local times. Without a time zone their records have no `ObservedAt`, and `TimeIssue` is `TimeZoneUnknown`.

### Wardrive Go

- **Brands.** When the app recognizes a device without a name, it writes the brand where the name belongs. The readers put it in the field `notable_maker` instead of the name. A backup marks these devices, and its records have the original in `written_name`. A CSV file doesn't mark them, so there a known brand counts as a label if the row has no security. Networks with security can really be called "Nest": they keep the name, and `brands_kept_as_names` counts their rows.
- **Aircraft** in a backup have the times when they were first and last heard, and their own last position and altitude.
- **The aircraft list in JSON has no usable times.** Its `seen` should count the seconds back from `now`, the time of the file. The app counts them from the last aircraft it heard instead, which can be weeks earlier; a comparison of two exports with the app's database showed this. Records have no `ObservedAt`, `TimeIssue` is `Relative`, and the field `seen` keeps the number. Read the times from a backup.

### airodump-ng and Kismet's text files

- The log repeats the last reading of a device many times a second. All of them are returned.
- A signal of 0 or -1 means that the adapter measured none. `Signal` is then null, and the field `power` or `best_signal` has the original text.
- Clients have the fields `associated_bssid` (the access point they were connected to) and `probed_ssid` (a network they asked for).
- **Kismet itself** wrote names, altitudes and missing signals in its own way, in its CSV files and in its XML files. The readers recognize which program wrote a file, and undo this: an "é", for example, stands in those files as `\303\251`.
- The old CSV files of Kismet give the position where the signal was strongest. The newer XML files give the average position.
- The XML files of Kismet's versions up to May 2009 give only the area in which a device was heard. Their records have no position, and `devices_with_area_only` counts them.
- For clients, Kismet's version of March 2013 writes the time they were last heard in the place of the first time, too. `ObservedAt` is then the same as `WindowEnd`. Other versions weren't checked for this.
- airodump-ng writes names without quotes, so a comma in a name that a client asked for can't be told from the end of the name.

### Packet captures

- A frame is credited to its **transmitter**, never to its "source", which can be a machine behind an access point that was never on the air.
- Acknowledgements and similar frames don't name their sender. They are only counted in `Notes`, as are damaged frames.
- Only headers and network names are read, never what people sent.
- Signal strengths come from a radiotap or PPI header. Captures without one, such as those of airodump-ng, have none. Positions come from Kismet's additions to pcapng and from PPI.
- A capture that breaks off in the middle of a packet is read up to there, and `cut_off_end` is noted.

### KML and KMZ

| Layout | Records |
|---|---|
| Export of the WiGLE app | A summary per device: the strongest signal, but the last time and position. With Bluetooth services (`service`) and roaming partners (`rcois`) where the app recorded them |
| Download from WiGLE.net | A summary per device. The position is WiGLE's estimate of where the **transmitter** is. |
| WiGLE site survey | One per sighting |
| Any other program | Placemarks that give a hardware address under a usual name, such as `BSSID` or `MAC`. If no device occurs twice, they count as summaries. |

The WiGLE app saves its KML files in Latin-1 although they claim to be UTF-8. Letters such as "é" are read correctly and counted as `latin_characters`. For other characters, such as "’" or Chinese ones, the app writes a question mark, so names are more reliable in its database.

`DescribeSession` tells which layout most of a file has. Other placemarks become records with a `Problem`.

WiGLE.net labels its times with an offset such as `-07:00`, although they are UTC. This showed when a download was compared with the phone that had made the recordings. They are read as UTC, and `WrittenTime` keeps the original.

A zip file counts as KMZ if a KML file is the only capture in it.

### Tracks

GPX files and NMEA logs give records of the kind `TrackPoint`, without a radio or a device. In a GPX file, `Session` separates the segments of the track; its waypoints and planned routes are only counted. From NMEA logs the sentences RMC and GGA are used, and moments without a fix are only counted.

### Zip files

`CaptureFormats.Archives` looks inside zip files, such as the backups of Wardrive Go. Unpack a file before you read it:

```csharp
using SpectrumTrace.Importers;

using IArchive? archive = CaptureFormats.Archives.Open(new LocalFile("backup.zip"));
foreach (IArchivedFile file in archive?.Files ?? []) {
    if (file.IsEncrypted) {
        continue;
    }

    using (Stream start = file.OpenRead()) {
        if (!CaptureFormats.Detector.MayBeCapture(start)) {
            continue; // Not worth unpacking.
        }
    }

    string path = Path.GetTempFileName(); // Never use the name from the archive as a path.
    try {
        using (Stream content = file.OpenRead())
        using (FileStream copy = File.Create(path)) {
            content.CopyTo(copy);
        }

        Console.WriteLine($"{file.Name}: {CaptureFormats.Detector.Detect(path) ?? "unknown"}");
    } finally {
        File.Delete(path);
    }
}

internal sealed class LocalFile(string path) : IFileSource {
    public string Name => Path.GetFileName(path);

    public Stream OpenRead() => File.OpenRead(path);
}
```

- `Open` returns null when the file isn't a zip file.
- Reading a file to its end checks its size and checksum, and throws an `InvalidDataException` if they are wrong.
- `Length` is the size the archive claims. Set a limit if strangers can give your program files.
- An archive inside an archive isn't opened.

## Kismet databases as objects

`KismetLog` opens a Kismet database as typed objects, for programs that need more than the common records. It is **experimental**: it was written from Kismet's source code. Wi-Fi and Bluetooth from a scan have been checked with real files that version 2025-09 wrote. All other radios, positions, data records and other versions have been tested with made-up files only, so compare what it gives with what Kismet shows.

```csharp
using SpectrumTrace.Importers.Kismet;

using KismetLog log = KismetLog.Open(Path.GetFullPath("capture.kismet"));
foreach (KismetDevice device in log.Devices) {
    Console.WriteLine($"{device.Id} {device.Type} {device.StrongestSignal}");

    KismetDeviceDetails details = device.ReadDetails();
    foreach (KismetNetwork network in details.Wifi?.AdvertisedNetworks ?? []) {
        Console.WriteLine($"  {network.Ssid}, {network.Encryption}, channel {network.Channel}");
    }

    if (details.Bluetooth is { } bluetooth) {
        Console.WriteLine($"  Company {bluetooth.CompanyId}, services {string.Join(", ", bluetooth.ServiceUuids)}");
    }

    foreach (KismetSighting sighting in device.Sightings.Take(3)) {
        Console.WriteLine($"  {sighting.Time} {sighting.Signal} at {sighting.ReceiverPosition?.Point}");
    }
}
```

- **Devices come one at a time,** and the log keeps none of them, so a large file needs little memory. The same goes for packets. A device holds only the values of its row. `ReadDetails` gets the rest from the file, each time anew; keep the result if you need it again.
- **What you have read stays readable** after the log is closed. `ReadDetails`, `ReadJson` and `Sightings` then throw an `ObjectDisposedException`.
- **What Kismet doesn't know is null** or an empty list, and so is what its version didn't write yet. Zeros that mean "not known" are left out.
- **`Bluetooth`** has the same properties for devices from a scan and for those that a Bluetooth LE sniffer heard. `IsSniffed` tells them apart.
- **Other radios** have a property each: `Cellular`, `Sensor`, `Aircraft`, `Ship`, `Drone`, `Ieee802154` (such as Zigbee and Thread), `Meter`, `Ant`, `ZWave`, `Mesh` (Meshtastic and MeshCore) and `InputDevice` (wireless mice and keyboards). They hold what identifies the device and its main readings. Kismet writes 0 for some readings that it doesn't have. Where 0 could also be a real reading, it stays 0, and the property says so.
- **`ReadJson`** gives Kismet's own description of a device, for everything that has no property here. Dispose of it after use.
- **`Find`** gets one device by its radio and address.
- **`Sightings`** gives everything that was heard of one device. Kismet's files don't say which packets belong to a device, so the first use for any device goes through the whole file and builds an index. `BuildSightingIndex` does that at a moment of your choice, and can report progress and be canceled. The index needs 12 bytes of memory for each packet while it is built; beyond 256 MB it goes to a temporary file instead. `KismetLogOptions.SightingIndexMemory` changes the limit.
- **Many devices have no sightings.** Version 2025-09 kept neither packets nor data records of what a Bluetooth scan found, and a machine behind an access point was never on the air itself. Such devices have only their row and details.
- **Kismet's own counts differ** from the number of sightings. Kismet counts a frame that an access point passes on for the machine behind it, and leaves out control frames.
- **A sighting is a `KismetPacket` or a `KismetDataRecord`.** Data records are what a receiver reported instead of a packet, such as the results of a Bluetooth scan. What Kismet kept as both is one sighting: a packet with a `DataRecord`.
- **`Packets`** and **`DataRecords`** go through all of them, in the order of the file. `PacketsInTimeOrder` sorts by the second.
- **`DeviceId`** names the radio that was heard. For a Wi-Fi frame it comes from the frame itself, because Kismet's `Source` can be a machine behind the access point. It is null for damaged packets, for Wi-Fi frames that name only whom they are meant for, such as acknowledgments, and for reports about cell towers that aren't packets.
- **`ReadBytes`** gives a whole packet, which can contain what people sent. It works only if you set `KismetLogOptions.AllowPacketContents`.
- **`Alerts`**, **`Messages`** and **`Snapshots`** go through what Kismet warned about, its own log, and what it wrote down at regular times, such as the position of the receiver, the state of the computer and the readings of Geiger counters. `ReadJson` gives the contents of a snapshot.
- **Damage:** rows without a radio or an address are left out, details that can't be read have a `Problem`, and a damaged alert has no `Text`. `Notes` counts all of them, and with an index also the sightings that belong to no device in the list.
- **`Info.HasPendingChanges`** is true if Kismet is still running or crashed. Its latest changes then lie in a second file beside the database, and aren't read.

## From a capture to an identification

Records use the words of their file. `RadioCatalog.FromSource` finds the radio type that is meant. For the other values, `Identify` expects the names of the catalog (`wifi.ssid` instead of `SSID`), and **your program has to translate those for now.** For WiGLE's CSV files, it can look like this:

```csharp
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Identification;
using SpectrumTrace.Importers;

DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules();
ICaptureImporter importer = CaptureFormats.Importers.Single(i => i.ParserKey == "wigle_csv");
using ICaptureReader reader = importer.Open(Path.GetFullPath("capture.csv"), new ImportOptions());

foreach (SourceRecord record in reader.Read()) {
    if (record.Problem is not null) {
        continue;
    }

    RadioType radio = BuiltInCatalog.Catalog.FromSource(record.RadioType);
    List<KeyValuePair<string, string>> values = [];
    foreach (SourceField field in record.Fields.Where(f => f.Value.Length > 0)) {
        string? key = (field.Name, radio) switch {
            ("SSID", WifiRadio) => "wifi.ssid",
            ("SSID", BluetoothRadio) => "bluetooth.name", // The column holds the name of Bluetooth devices, too.
            ("MfgrId", BluetoothRadio) => "bluetooth.manufacturer_company_id",
            _ => null,
        };
        if (key is not null) {
            values.Add(new(key, field.Value));
        }
    }

    if (identifier.Identify(radio.Code.Value, record.Identifier, values) is [DeviceMatch headline, ..]) {
        Console.WriteLine($"{record.Identifier}: {headline.Label}");
    }
}
```

`FieldTransforms` has functions that help with this, such as `auth_mode`, which turns `[WPA2-PSK-CCMP][ESS]` into `wpa2`. `FieldTransforms.Names` lists them.

## Radio types and attributes

A radio type is an object of a class derived from `RadioType`. It knows what can be known about its devices, how files call it, and what identifies a device. What is particular to a kind of radio is in its own class: `WifiRadio`, `BluetoothLeRadio`, `AircraftRadio` and so on.

`BuiltInCatalog` has one object for each built-in type, such as `BuiltInCatalog.Wifi`, and `BuiltInCatalog.Catalog` has all of them. The objects never change, so the whole program can share them.

| Radio type | Code | Called in files | Support |
|---|---|---|---|
| Wi-Fi | `wifi` | `WIFI`, `W`, `IEEE802.11` | Tested |
| Bluetooth | `bluetooth` | `BLUETOOTH` | Tested |
| Bluetooth Classic | `bluetooth.classic` | `BT`, `B`, `BLUETOOTH/BR/EDR` | Tested |
| Bluetooth LE | `bluetooth.ble` | `BLE`, `E`, `BTLE`, `BLUETOOTH/BTLE` | Tested |
| Cellular | `cellular` | `CELL`, `CELLULAR` | Tested |
| GSM | `cellular.gsm` | `GSM`, `G`, `CELLULAR/GSM` | **Experimental** |
| WCDMA | `cellular.wcdma` | `WCDMA`, `UMTS`, `D`, `CELLULAR/WCDMA`, `CELLULAR/UMTS` | **Experimental** |
| CDMA | `cellular.cdma` | `CDMA`, `C`, `CELLULAR/CDMA` | **Experimental** |
| LTE | `cellular.lte` | `LTE`, `L`, `CELLULAR/LTE` | Tested |
| 5G NR | `cellular.nr` | `NR`, `N`, `CELLULAR/NR` | Tested |
| Aircraft | `aircraft` | `AIRCRAFT`, `ADSB`, `RTLADSB` | Tested |
| IEEE 802.15.4 | `ieee802154` | `802.15.4` | **Experimental** |
| Zigbee | `ieee802154.zigbee` | `ZIGBEE`, `802.15.4/Zigbee coordinator`, `802.15.4/Zigbee router`, `802.15.4/Zigbee device`, `802.15.4/Zigbee Green Power device` | **Experimental** |
| Thread | `ieee802154.thread` | `THREAD`, `802.15.4/Thread router`, `802.15.4/Thread end device`, `802.15.4/Thread device` | **Experimental** |
| Wireless sensor (433 MHz and similar) | `sensor` | `RFSENSOR`, `RTL433` | **Experimental** |
| Drone | `drone` | `UAV`, `DRONE` | **Experimental** |
| Other / unrecognized | `other` |  | Tested |

**Experimental** means here that no capture with such devices was available. The type was written from descriptions and tested with made-up data only. `RadioType.IsExperimental` says so, too.

Types form a tree, and a type has the attributes of the types above it as well: `bluetooth.ble` has `bluetooth.name`. `bluetooth`, `cellular` and `ieee802154` are also for sources that don't say which kind they mean.

- **IEEE 802.15.4** is the radio beneath both Zigbee and Thread. The two look alike on the air, and a receiver can't always tell which one it heard.
- **Drones** have this type when they were heard by a signal that only drones send. Many announce themselves by Wi-Fi or Bluetooth instead (Remote ID). Those stay Wi-Fi or Bluetooth devices, and Kismet's summaries give what they say in fields that begin with `uav_`.
- **Other** is for every radio the catalog doesn't know. `other.phy_name` can keep what the source called it, so that the devices can later move to a type of their own.

```csharp
using SpectrumTrace.Domain.Catalog;
using SpectrumTrace.Domain.Observations;

RadioType type = BuiltInCatalog.Catalog.FromSource("BLE"); // What a file calls the radio
Console.WriteLine($"{type.DisplayName}, code {type.Code}");
Console.WriteLine($"2426 MHz is channel {type.ChannelAt(2426)}");

if (!type.TryIdentify("02-00-00-00-00-01", out DeviceIdentity? identity)) {
    Console.WriteLine("The address is damaged.");
} else {
    Console.WriteLine(identity is null ? "Nothing identifies this device." : $"{identity.Kind}: {identity.Identifier}");
}

foreach (AttributeDefinition attribute in BuiltInCatalog.Catalog.EffectiveAttributes(type.Code)) {
    Console.WriteLine($"{attribute.Key} ({attribute.DataType}): {attribute.DisplayName}");
}
```

`TryIdentify` returns false for a damaged identifier. Without a lasting one, such as for the address `00:00:00:00:00:00`, it returns true and no identity. The kinds are:

| Radio type | Kind | Identifier |
|---|---|---|
| Wi-Fi | `wifi_bssid` | A hardware address |
| Wi-Fi | `wifi_bssid_laa` | A hardware address that software chose |
| Bluetooth Classic | `bt_bd_addr` | A hardware address |
| Bluetooth, Bluetooth LE | `bt_address_unknown` | A hardware address. No supported file says whether it is a lasting one. |
| Cellular | `cell_global_id` | `mcc-mnc-area-cell` |
| Aircraft | `icao_address` | The six hexadecimal digits of the aircraft's address |
| Aircraft | `aircraft_other` | `~` and six digits: a number that isn't from the ICAO |
| IEEE 802.15.4, Zigbee, Thread | `eui64` | The lasting address of eight bytes |
| IEEE 802.15.4, Zigbee, Thread | `ieee802154_short` | The number of the network and the short address, two bytes each. A device can get another one. |
| Drone | `drone_serial` | The serial number |
| All others, and drones without a serial number | `source_key` | Whatever the source uses |

### Attributes

| Attribute | Name | Type | Several values |
|---|---|---|---|
| `wifi.ssid` | SSID | Text |  |
| `wifi.hidden` | Hidden network | Yes or no |  |
| `wifi.capabilities` | Capabilities | Text | Yes |
| `wifi.auth_mode` | Security | `open`, `wep`, `wpa`, `wpa2`, `wpa3`, `owe`, `enterprise`, `unknown` |  |
| `wifi.rcoi` | Roaming consortium OI | Text | Yes |
| `wifi.probe_ssid` | Probed SSID | Text |  |
| `wifi.channel_width_mhz` | Channel width (MHz) | Whole number |  |
| `wifi.reported_maker` | Reported maker | Text |  |
| `wifi.reported_category` | Reported as | Text |  |
| `bluetooth.name` | Device name | Text |  |
| `bluetooth.tx_power_dbm` | Transmit power (dBm) | Whole number |  |
| `bluetooth.manufacturer_company_id` | Manufacturer ID | Whole number | Yes |
| `bluetooth.reported_maker` | Reported maker | Text |  |
| `bluetooth.reported_category` | Reported as | Text |  |
| `bluetooth.classic.class_of_device` | Class of device | Whole number |  |
| `bluetooth.ble.address_type` | Address type | `public`, `random_static`, `rpa`, `nrpa`, `unknown` |  |
| `bluetooth.ble.service_uuid` | Service UUID | UUID | Yes |
| `bluetooth.ble.appearance` | Appearance | Whole number |  |
| `bluetooth.ble.apple_continuity_type` | Apple Continuity type | Whole number |  |
| `bluetooth.ble.fmdn` | Google Find My frame seen | Yes or no |  |
| `cellular.mcc` | Mobile country code | Whole number |  |
| `cellular.mnc` | Mobile network code | Whole number |  |
| `cellular.operator` | Operator | Text |  |
| `cellular.gsm.lac` | Location area code | Whole number |  |
| `cellular.gsm.cid` | Cell ID | Whole number |  |
| `cellular.gsm.arfcn` | ARFCN | Whole number |  |
| `cellular.wcdma.lac` | Location area code | Whole number |  |
| `cellular.wcdma.cid` | Cell ID | Whole number |  |
| `cellular.wcdma.psc` | Primary scrambling code | Whole number |  |
| `cellular.wcdma.uarfcn` | UARFCN | Whole number |  |
| `cellular.cdma.sid` | System ID | Whole number |  |
| `cellular.cdma.nid` | Network ID | Whole number |  |
| `cellular.cdma.bsid` | Base station ID | Whole number |  |
| `cellular.lte.tac` | Tracking area code | Whole number |  |
| `cellular.lte.eci` | E-UTRAN cell ID | Whole number |  |
| `cellular.lte.pci` | Physical cell ID | Whole number |  |
| `cellular.lte.earfcn` | EARFCN | Whole number |  |
| `cellular.nr.tac` | Tracking area code | Whole number |  |
| `cellular.nr.nci` | NR cell ID | Whole number |  |
| `cellular.nr.pci` | Physical cell ID | Whole number |  |
| `cellular.nr.nrarfcn` | NR-ARFCN | Whole number |  |
| `aircraft.flight` | Flight or call sign | Text |  |
| `aircraft.registration` | Registration | Text |  |
| `aircraft.model` | Model | Text |  |
| `aircraft.owner` | Registered owner | Text |  |
| `aircraft.squawk` | Squawk | Text |  |
| `ieee802154.pan_id` | PAN ID | Whole number |  |
| `ieee802154.ext_pan_id` | Extended PAN ID | Bytes, in hexadecimal |  |
| `ieee802154.short_addr` | Short address | Whole number |  |
| `ieee802154.role` | Role in the network | Text |  |
| `ieee802154.zigbee.stack_profile` | Stack profile | Whole number |  |
| `ieee802154.thread.network_name` | Network name | Text |  |
| `sensor.model` | Model | Text |  |
| `sensor.sensor_id` | Sensor ID | Text |  |
| `sensor.subchannel` | Channel set on the sensor | Text |  |
| `sensor.battery` | Battery | Text |  |
| `sensor.temperature_c` | Temperature (°C) | Number |  |
| `sensor.humidity` | Humidity or moisture (%) | Number |  |
| `sensor.pressure_kpa` | Tire pressure (kPa) | Number |  |
| `drone.manufacturer` | Manufacturer | Text |  |
| `drone.model` | Model | Text |  |
| `drone.serial_number` | Serial number | Text |  |
| `drone.registration_id` | Registration | Text |  |
| `drone.operator_id` | Operator ID | Text |  |
| `other.phy_name` | Source radio name | Text |  |

### Radio types of your own

A `CustomRadioType` is a radio type that your program's user defines, for example in a settings window. It is made from a `CustomRadioDefinition`, a plain record that a program can keep in its database:

```csharp
using SpectrumTrace.Domain;
using SpectrumTrace.Domain.Catalog;

CustomRadioDefinition definition = new(
    Key: "zwave",
    DisplayName: "Z-Wave",
    MapColor: "#6B46C1",
    SourceNames: ["Z-Wave"],
    Fields: [new("home_id", "Home ID", AttributeDataType.String, IsSearchable: true)]);

Result<CustomRadioType> type = CustomRadioType.Create(definition);
if (!type.IsSuccess) {
    Console.WriteLine($"{type.Error.Field}: {type.Error.Message}");
    return;
}

Result<RadioCatalog> catalog = BuiltInCatalog.Catalog.With([type.Value]);
Console.WriteLine(catalog.IsSuccess
    ? $"{catalog.Value.FromSource("Z-Wave").Code} has {catalog.Value.EffectiveAttributes(type.Value.Code)[0].Key}"
    : catalog.Error.Message);
```

- **The code always begins with `custom.`,** so it can't clash with a type that a later version of the library brings.
- **`With` returns a new catalog** and leaves the old one as it is. It takes all custom types at once and replaces those from before. If two types claim the same source name, it is refused.
- **Pass that catalog on:** to `FromSource`, `RulePackFile.Parse` and `DeviceIdentifier`. Rules can then test the new attributes.
- **The readers don't need it.** They give every radio a file contains, under the file's own word.
- Custom types take identifiers as they are, and don't turn frequencies into channels.

## Value types

| Type | What it ensures |
|---|---|
| `MacAddress` | Reads the common notations and refuses damaged ones. Knows randomized (`IsLocallyAdministered`), multicast and broadcast addresses. |
| `GeoPoint` | A WGS 84 position. Refuses impossible ones and 0, 0, which means "no fix". |
| `GeoBounds`, `MapTile` | A box on the map, and a Web Mercator tile |
| `Dbm` | A signal strength from -160 to 20 dBm. `MeanDbm` averages power, not the numbers. |
| `Instant`, `Period` | A UTC time in milliseconds, and a stretch of time |
| `WifiChannel` | The channel that belongs to a frequency |
| `DeviceIdentity` | What identifies a device. Made by `RadioType.TryIdentify`. |

```csharp
using SpectrumTrace.Domain.Values;

if (MacAddress.TryParse("A0-00-01-00-00-01", out MacAddress address)) {
    Console.WriteLine($"{address}, block {address.Oui}, randomized: {address.IsLocallyAdministered}");
}

Console.WriteLine(GeoPoint.TryCreate(0, 0) is null ? "No fix" : "A position");
Console.WriteLine(Dbm.TryCreate(127, out Dbm _) ? "Plausible" : "Not a signal strength");
Console.WriteLine($"Channel {WifiChannel.FromFrequency(2437)}");
```

## Errors

| What happened | What you get |
|---|---|
| A rule pack or the definition of a radio type has a mistake | A `Result` whose `Error` says what is wrong |
| A list isn't one the library knows | `RegistryFile.Read` returns null, and `RegistryFolder.Load` leaves it out |
| A list can't be downloaded | A `RegistryUpdate` with the status `Failed` and an `Error` |
| A file isn't a capture | `Detect` returns null |
| One line of a text file is unreadable | A record with a `Problem` |
| A time zone is missing or contradicts the packet capture beside the file | `ImportFormatException` when opening it |
| A capture is damaged as a whole | `ImportFormatException` when opening or reading it. A database can also cause a `SqliteException`. |
| A file in an archive is damaged | `InvalidDataException` |
| An unknown radio type or attribute | `ArgumentException` |

Damage can show up late in a file. Records read before that are fine, but don't treat the import as complete.

## Threads

A `DeviceIdentifier`, a `RuleSet`, a `RadioCatalog` and everything in `CaptureFormats` can be shared between threads. Update a `RegistryFolder` from one at a time. An `ICaptureReader` or a `KismetLog` belongs to one.

## Limits

- **Findings are likely, not proven.** Names can be imitated, one manufacturer makes many things, and randomized addresses say nothing about a manufacturer.
- **The starter rules can't be complete.** Finding nothing doesn't mean that nothing is there.
- **Only the formats listed above can be read,** and some of them are experimental. So are some of the radio types.
- **Translating field names is up to your program,** as described above.

## Privacy and responsible use

Captures show where their owner has been, often including home and work, and they contain other people's device addresses and network names. Treat them as personal data. Don't publish real captures, for example in bug reports or tests; use made-up ones, as the tests here do.

What you may capture, store and publish depends on where you are. Find out before you do.

## Building and testing

You need the .NET SDK 10.0.4xx, as `global.json` specifies.

```
dotnet build SpectrumTrace.slnx
dotnet test --solution SpectrumTrace.slnx
dotnet pack SpectrumTrace.slnx
```

Warnings count as errors. Package versions are locked. The workflow in `.github/workflows/ci.yml` builds, tests and packs on Windows and Ubuntu.

| Folder | Contents |
|---|---|
| `src/SpectrumTrace.Domain` | Value types and the radio types |
| `src/SpectrumTrace.Identification` | The rule engine, `starter-rules.json`, and the reader and downloader for the lists |
| `src/SpectrumTrace.Importers` | The capture readers |
| `src/Shared` | The CSV reader, compiled into both libraries that need it |
| `tests` | One test project per library, and one that checks what the libraries depend on |

## Extending the library

**To add a capture format:**

1. Write a class that implements `ICaptureImporter`, and a reader that implements `ICaptureReader`. The reader must always give the same records in the same order.
2. Add it to `CaptureFormats.All`, and a signature to `FormatDetector` that recognizes the file by its contents. Mark it as experimental until it has been checked against real files.
3. Add tests with made-up data, including damaged files.

**To add a built-in radio type:**

1. Derive a class from `RadioType`, or from an existing type if the new one is a kind of it. Declare its attributes in the constructor. Override `TryRead` if its devices have identifiers of a known form, and `ChannelAt` if its channels are known.
2. Add an object of it to `BuiltInCatalog`, below its parent in `Catalog`. Mark it as experimental until it has been checked against a real capture.
3. Name the source of each fact in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

**To change the starter rules,** edit `starter-rules.json` and raise its `version`. Give every new rule a device that it applies to and a near miss in `tests/SpectrumTrace.Identification.Tests/rule-fixtures.json`; a test insists on both. Only use facts whose source you can name, and add the source to [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Don't copy from GPL-licensed projects: the notices explain why.

## License and notices

SpectrumTrace is under the [MIT license](LICENSE). You may use, change, pass on and sell it, also as part of a closed program, as long as the copyright notice and the text of the license go along with it. It comes without any warranty.

The license covers this code. It doesn't cover the IEEE and Bluetooth lists, which come from their publishers, or the NuGet packages that the library uses.

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) names the sources behind the starter rules and the terms of the lists. It is part of every package.
