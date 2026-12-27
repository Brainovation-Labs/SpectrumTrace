# SpectrumTrace

SpectrumTrace is a set of .NET libraries for working with wireless surveys ("wardriving"). It answers two questions:

1. **What is this device?** Rules turn an address, a name and Bluetooth details into findings such as "surveillance camera" or "item tracker", with a confidence and the kind of evidence behind each.
2. **What is in this capture?** Readers turn the files of WiGLE, Wardrive Go, Kismet, airodump-ng and others, packet captures and GPS tracks into one common kind of record.

It has no user interface, keeps no database and makes no network requests, so any .NET 10 program can use it: a desktop app, a web service or a script.

**Status:** version 0.1.0, an early version. Its public interface can still change.

## Contents

- [Packages](#packages)
- [Installing](#installing)
- [Quick start](#quick-start)
- [Identifying devices](#identifying-devices)
- [Address and company lists](#address-and-company-lists)
- [Writing your own rules](#writing-your-own-rules)
- [Reading captures](#reading-captures)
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
| `SpectrumTrace.Domain` | Value types (addresses, positions, signal strength, times), and the catalog of radio types and their attributes | Nothing |
| `SpectrumTrace.Identification` | The rule engine, the starter rules, and the reader for the IEEE and Bluetooth lists | `SpectrumTrace.Domain` |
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
Flock Safety license plate reader: Police and public safety, confidence 0.85, based on Name
```

This device is recognized by its name. Most manufacturers are recognized by address, which needs a list that you supply: see [Address and company lists](#address-and-company-lists).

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
| `Rule` | The rule itself, including its notes |

**Names must come from the catalog.** An unknown radio type or attribute throws an `ArgumentException`, because it would otherwise look like an unremarkable device.

**Create one `DeviceIdentifier` and keep it.** It compiles all rules when it is created.

A program that keeps its rules in a database can use `RuleCompiler`, `RuleSet` and `VendorDirectory` directly. `RuleSet.AttributeKeys` then says which attributes the rules need, so that nothing else has to be loaded.

### The starter rules

The library comes with 151 rules in 14 categories:

| Category | Code | Lane | Rules |
|---|---|---|---|
| Cameras and doorbells | `camera` | Surveillance | 59 |
| Police and public safety | `public_safety` | Surveillance | 16 |
| Drones | `drone` | Surveillance | 10 |
| Item trackers | `tracker` | Tracking | 13 |
| Security testing tools | `security_tool` | Attack | 7 |
| Business network equipment | `network_equipment` | Infrastructure | 8 |
| Vehicles | `vehicle` | Consumer | 1 |
| Phone hotspots | `hotspot` | Consumer | 2 |
| Watches and fitness | `wearable` | Consumer | 3 |
| Home devices and printers | `home` | Consumer | 3 |
| Camera glasses | `camera_glasses` | Surveillance | 5 |
| Fleet trackers and dashcams | `fleet` | Surveillance | 10 |
| Medical devices | `medical` | Consumer | 6 |
| Mesh and two-way radios | `mesh_radio` | Other | 8 |

Two of the drone rules are exclusions: they keep DJI's Osmo cameras from being taken for drones.

What the rules look at decides what you must supply. A rule can use more than one of these:

| Rules | Look at | You supply |
|---|---|---|
| 55 | Who registered the address block | The IEEE's list MA-L |
| 48 | What the capturing app took the device for | `reported_maker` or `reported_category`, for example from a Wardrive Go backup |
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
| Company identifiers | Bluetooth SIG, Assigned Numbers | YAML | `BtCompany` |

The library contains none of these lists and doesn't download them. Get them from their publishers and check their terms before you redistribute them: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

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
- **The most specific block wins.** The IEEE splits some 24-bit blocks between several organizations. MA-M and MA-S tell those apart.
- **Randomized addresses have no manufacturer.** Software chose them, so the lists aren't consulted.
- **The Bluetooth list isn't needed by the starter rules,** which compare the company numbers themselves. It serves your own rules that test `manufacturer_name`.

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

A pack can also state its `license` and `source`. A category has a `code`, a `name`, a `lane` and, if you like, a `color` such as `#1F63C6`. The lanes are `surveillance`, `tracking`, `attack`, `infrastructure`, `consumer` and `other`. Packs share categories by code, and the first pack to bring one decides on its name, lane and color.

### Subjects

| Subject | What it is |
|---|---|
| Any attribute key | A value of the device, such as `wifi.ssid`: see [Radio types and attributes](#radio-types-and-attributes) |
| `identifier` | The address in its canonical form, such as `a0:00:01:00:00:01` |
| `identifier.oui24` | The first 24 bits of a manufacturer-assigned address, such as `A00001` |
| `identifier.oui_org` | Who registered the address block (needs an IEEE list) |
| `identifier.is_laa` | `true` when software chose the address, as with randomized ones |
| `manufacturer_name` | The name behind the Bluetooth company number (needs the Bluetooth list) |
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
| WiGLE app, database backup | `wigle_sqlite` | One per sighting | Tested |
| Wardrive Go CSV | `wardrive_go_csv` | One per sighting | Tested |
| Wardrive Go, database from a backup | `wardrive_go_sqlite` | One per logged sighting, then a summary per device | Tested |
| Wardrive Go, aircraft (JSON) | `wardrive_go_aircraft` | A summary per aircraft | Tested |
| Kismet database (`.kismet`) | `kismet_db` | One per packet that has a position, then a summary per device | Tested |
| Kismet XML (`.netxml`) | `kismet_netxml` | A summary per network and per client | **Experimental** |
| Kismet CSV (`.kismet.csv`) | `kismet_csv` | A summary per network | **Experimental** |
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
- **`Notes` count what didn't become a record,** such as packets without a position. They are complete once `Read` has ended.
- **`PrivacyZones`** lists the zones that are switched on in a Wardrive Go backup. The records aren't filtered by them: the backup contains sightings in those zones, and it is up to your program to leave them out.
- **`DescribeSession`** says what the file knows about a record's `Session`, such as the phone or the receiver.

### What a record holds

| Property | Meaning |
|---|---|
| `Key` | Identifies the record within its file |
| `RadioType` | The **file's own word** for the radio, such as `WIFI`, `BLE` or `IEEE802.11/Wi-Fi AP` |
| `Identifier` | The device's address. For cell towers, `mcc-mnc-area-cell`. |
| `ObservedAt`, `WindowEnd` | When, in UTC. `WindowEnd` is set for records that cover a stretch of time. |
| `WrittenTime`, `TimeIssue`, `ClockShift` | The time as the file has it, why there is no `ObservedAt`, and whether a change of the clocks made a local time doubtful. A phone that didn't know the time yet writes 1970; such records get no `ObservedAt`. The readers of Wardrive Go's and Kismet's databases don't set these properties. |
| `Latitude`, `Longitude`, `AltitudeMeters`, `AccuracyMeters` | Where, in degrees and meters |
| `PositionOf` | Whose position it is: the `Receiver`'s, or the `Transmitter`'s own |
| `Signal`, `SignalMean` | Signal strength in dBm |
| `FrequencyMhz`, `Channel` | For Wi-Fi, and for whatever Kismet gives a frequency |
| `Kind` | `RawEncounter` (one sighting), `Windowed` (several packets combined), `SourceSummary` (the file's own summary of a device) or `TrackPoint` (where the receiver was; no device) |
| `PacketCount` | How many packets or sightings are behind it, if known |
| `Session` | Groups what one receiver captured in one go |
| `Fields` | Everything else, under the names the file uses |
| `Problem`, `Raw` | See above |

**The numbers are as the file has them.** Files contain positions of 0, 0 and impossible signal strengths. Check them with the [value types](#value-types) before you use them.

**Don't count summaries as sightings.** For devices that also have sightings of their own, a summary repeats them.

### Kismet: combining packets

Kismet stores every packet, which can make millions of records. `new ImportOptions(KismetReduction: 5)` combines up to five consecutive packets of a device from the same receiver, provided that they lie within ten seconds. The result has their mean position, the strongest signal, and the mean signal. The choices are 1 (off), 2 and 5.

### Local times

airodump-ng and older versions of Kismet write the local time of the capturing computer, without saying where it was. For these formats `NeedsTimeZone` is true, and `Open` throws an `ImportFormatException` unless you set `ImportOptions.TimeZone`.

airodump-ng also writes a packet capture with UTC times. If that file is still in the same folder under its original name (`survey-01.cap` beside `survey-01.csv`), the time zone is checked against it. A zone that can't be right is refused, and the message says which offset from UTC the computer's clock had.

- A time that occurred twice, because the clocks were set back, is taken as the earlier one. `ClockShift` is then `Repeated`.
- A time that never occurred, because the clocks were set forward, is moved forward by as much. `ClockShift` is then `Skipped`.
- KML files of unknown programs can also have local times. Without a time zone their records have no `ObservedAt`, and `TimeIssue` is `TimeZoneUnknown`.

### airodump-ng and Kismet's text files

- The log repeats the last reading of a device many times a second. All of them are returned.
- A signal of 0 or -1 means that the adapter measured none. `Signal` is then null, and the field `power` or `best_signal` has the original text.
- Clients have the fields `associated_bssid` (the access point they were connected to) and `probed_ssid` (a network they asked for).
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
| Export of the WiGLE app | A summary per device: the strongest signal, but the last time and position |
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

## From a capture to an identification

Records use the names of their file (`SSID`), while `Identify` expects those of the catalog (`wifi.ssid`). **Your program has to translate between them for now.** For WiGLE's CSV files, it can look like this:

```csharp
using SpectrumTrace.Identification;
using SpectrumTrace.Importers;

DeviceIdentifier identifier = DeviceIdentifier.WithStarterRules();
ICaptureImporter importer = CaptureFormats.Importers.Single(i => i.ParserKey == "wigle_csv");
using ICaptureReader reader = importer.Open(Path.GetFullPath("capture.csv"), new ImportOptions());

foreach (SourceRecord record in reader.Read()) {
    string? radio = record.RadioType switch {
        "WIFI" => "wifi",
        "BT" => "bluetooth.classic",
        "BLE" => "bluetooth.ble",
        _ => null,
    };
    if (radio is null || record.Problem is not null) {
        continue;
    }

    List<KeyValuePair<string, string>> values = [];
    foreach (SourceField field in record.Fields.Where(f => f.Value.Length > 0)) {
        string? key = (field.Name, radio) switch {
            ("SSID", "wifi") => "wifi.ssid",
            ("SSID", _) => "bluetooth.name", // The column holds the name of Bluetooth devices, too.
            ("MfgrId", not "wifi") => "bluetooth.manufacturer_company_id",
            _ => null,
        };
        if (key is not null) {
            values.Add(new(key, field.Value));
        }
    }

    if (identifier.Identify(radio, record.Identifier, values) is [DeviceMatch headline, ..]) {
        Console.WriteLine($"{record.Identifier}: {headline.Label}");
    }
}
```

`FieldTransforms` has functions that help with this, such as `auth_mode`, which turns `[WPA2-PSK-CCMP][ESS]` into `wpa2`. `FieldTransforms.Names` lists them.

## Radio types and attributes

`BuiltInCatalog.Catalog` holds the radio types and what can be known about each. Types form a tree, and each type also has the attributes of the types above it: `bluetooth.ble` has `bluetooth.name`.

| Radio type | Code |
|---|---|
| Wi-Fi | `wifi` |
| Bluetooth | `bluetooth` |
| Bluetooth Classic | `bluetooth.classic` |
| Bluetooth LE | `bluetooth.ble` |
| Cellular | `cellular` |
| GSM | `cellular.gsm` |
| WCDMA | `cellular.wcdma` |
| CDMA | `cellular.cdma` |
| LTE | `cellular.lte` |
| 5G NR | `cellular.nr` |
| Other / unrecognized | `other` |

`cellular` only groups the types below it. `bluetooth` is for sources that don't say which kind they mean.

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
| `cellular.lte.tac` | Tracking area code | Whole number |  |
| `cellular.lte.eci` | E-UTRAN cell ID | Whole number |  |
| `cellular.lte.pci` | Physical cell ID | Whole number |  |
| `cellular.lte.earfcn` | EARFCN | Whole number |  |
| `cellular.nr.tac` | Tracking area code | Whole number |  |
| `cellular.nr.nci` | NR cell ID | Whole number |  |
| `cellular.nr.pci` | Physical cell ID | Whole number |  |
| `cellular.nr.nrarfcn` | NR-ARFCN | Whole number |  |
| `other.phy_name` | Source radio name | Text |  |

`EffectiveAttributes` lists what a type has, inherited attributes included:

```csharp
using SpectrumTrace.Domain.Catalog;

foreach (AttributeDefinition attribute in BuiltInCatalog.Catalog.EffectiveAttributes(RadioTypeCode.Parse("bluetooth.ble"))) {
    Console.WriteLine($"{attribute.Key} ({attribute.DataType}): {attribute.DisplayName}");
}
```

A program can build its own `RadioCatalog` with further types and attributes, and pass it to the rules. The readers don't use the catalog.

## Value types

| Type | What it ensures |
|---|---|
| `MacAddress` | Reads the common notations and refuses damaged ones. Knows randomized (`IsLocallyAdministered`), multicast and broadcast addresses. |
| `GeoPoint` | A WGS 84 position. Refuses impossible ones and 0, 0, which means "no fix". |
| `GeoBounds`, `MapTile` | A box on the map, and a Web Mercator tile |
| `Dbm` | A signal strength from -160 to 20 dBm. `MeanDbm` averages power, not the numbers. |
| `Instant`, `Period` | A UTC time in milliseconds, and a stretch of time |
| `WifiChannel` | The channel that belongs to a frequency |
| `DeviceIdentity` | What identifies a device, by radio type. Placeholder addresses such as `00:00:00:00:00:00` identify nothing. |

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
| A rule pack has a mistake | A `Result` whose `Error` says what is wrong |
| A list isn't one the library knows | `RegistryFile.Read` returns null |
| A file isn't a capture | `Detect` returns null |
| One line of a text file is unreadable | A record with a `Problem` |
| A time zone is missing or contradicts the packet capture beside the file | `ImportFormatException` when opening it |
| A capture is damaged as a whole | `ImportFormatException` when opening or reading it. A database can also cause a `SqliteException`. |
| A file in an archive is damaged | `InvalidDataException` |
| An unknown radio type or attribute | `ArgumentException` |

Damage can show up late in a file. Records read before that are fine, but don't treat the import as complete.

## Threads

A `DeviceIdentifier`, a `RuleSet`, a `RadioCatalog` and everything in `CaptureFormats` can be shared between threads. An `ICaptureReader` belongs to one.

## Limits

- **Findings are likely, not proven.** Names can be imitated, one manufacturer makes many things, and randomized addresses say nothing about a manufacturer.
- **The starter rules can't be complete.** Finding nothing doesn't mean that nothing is there.
- **Only the formats listed above can be read,** and some of them are experimental.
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
| `src/SpectrumTrace.Domain` | Value types and the catalog |
| `src/SpectrumTrace.Identification` | The rule engine, `starter-rules.json` and the list reader |
| `src/SpectrumTrace.Importers` | The capture readers |
| `src/Shared` | The CSV reader, compiled into both libraries that need it |
| `tests` | One test project per library, and one that checks what the libraries depend on |

## Extending the library

**To add a capture format:**

1. Write a class that implements `ICaptureImporter`, and a reader that implements `ICaptureReader`. The reader must always give the same records in the same order.
2. Add it to `CaptureFormats.All`, and a signature to `FormatDetector` that recognizes the file by its contents. Mark it as experimental until it has been checked against real files.
3. Add tests with made-up data, including damaged files.

**To change the starter rules,** edit `starter-rules.json` and raise its `version`. Only use facts whose source you can name, and add the source to [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Don't copy from GPL-licensed projects: the notices explain why.

## License and notices

**No license has been chosen yet.** Until there is one, don't assume that you may use, change or pass on this code; ask the copyright holder.

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) names the sources behind the starter rules and the terms of the lists. It is part of every package.
