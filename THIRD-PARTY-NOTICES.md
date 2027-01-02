# Third-party notices

This file covers all SpectrumTrace packages and is part of each. Take it along when you pass a program on that uses them.

## wardrive-go (inspiration only)

SpectrumTrace's classification follows an idea from **wardrive-go** by RocketGod: tell notable devices apart by combining address blocks, Bluetooth numbers and names, and group them into categories people care about.

- Project: <https://github.com/RocketGod-git/wardrive-go>
- The file that prompted the feature: `app/src/main/java/com/rocketgod/warble/classify/NotableDevices.kt`
- License: GPL-3.0

SpectrumTrace contains **none of its code and none of its curated lists**. The rule engine is an independent implementation, and the starter rules were written for this project. This clean-room approach is deliberate: copying either one would bring the GPL's terms with it. The approach only stays valid if nobody pastes from that repository later, so please don't.

The app itself is a different matter: `SpectrumTrace.Importers` reads the files it writes, including its verdict on a device ("Ring", "Ring home camera"). These verdicts are data in the user's own backup. The rules and the importer therefore know the brand names that the app uses there. The rules of December 2026 were written without opening that repository. The verdicts in two real backups served to see which brand names occur and to count how often finished rules agree. They were **not** used to collect the addresses that the app reacts to, which would have rebuilt its list through the back door.

## Kismet (facts only)

The readers understand files that **Kismet** writes, and some radio types use the names that Kismet gives to radios. Its source code was read to learn these facts: names of fields, what they mean, their units, and how text is written.

- Project: <https://github.com/kismetwireless/kismet>
- License: GPL-2.0

SpectrumTrace contains **none of its code**. The readers and the radio types were written for this project. Please keep it that way: copying code from there would bring the GPL's terms with it. To check the readers, two old versions of Kismet were built and run apart from this project, and the files they wrote were compared with what the readers returned. Neither the programs nor the files are part of it.

| Fact | File | Version |
|---|---|---|
| CSV and XML files: altitude, names, missing positions | `packetracker.cc`, `packet.cc`, `gpsd.cc` | `kismet-old-2009-05-R1` |
| XML files: signal, position, times, names | `dumpfile_netxml.cc`, `devicetracker.h`, `gpscore.h`, `util.cc` | `kismet-2013-03-R1` |
| Aircraft | `phy_adsb.h`; before, `phy_rtladsb.h` | Commit `f6c845d` of 2026-12-26; `kismet-2020-12-R3` |
| IEEE 802.15.4, Zigbee, Thread: fields, kinds of device, channels | `phy_802154.h`, `phy_802154.cc`, `tap_802_15_4.h` | Commit `f6c845d` |
| Sensors | `phy_sensor.h`; before, `phy_rtl433.h` | Commit `f6c845d`; `kismet-2025-09-R1` |
| Cell towers | `phy_cell.h` | Commit `f6c845d` |
| Drones | `phy_uav_drone.h` | Commit `f6c845d` |
| Channels of Bluetooth LE | `kis_dlt_btle_radio.cc` | Commit `f6c845d` |
| Databases: tables, addresses, what devices have in common | `kis_databaselogfile.cc`, `macaddr.h`, `devicetracker_component.cc` | `kismet-2020-12-R3` to commit `361328d` (release `2026-10-R1`) |
| Databases: packets and data records, and which device they belong to | `kis_databaselogfile.cc`, `phy_80211_dissectors.cc`, `phy_cell.cc`, `phy_802154.cc` | The same |
| Databases: alerts, messages and snapshots | `kis_databaselogfile.cc`, `alertracker.h`, `gpstracker.cc`, `system_monitor.cc`, `phy_radiation.cc` | The same |
| Ships, meters, ANT, Z-Wave, mesh networks, mice and keyboards | `phy_ais.h`, `phy_meter.h` (before, `phy_rtlamr.h`), `phy_ant.h`, `phy_zwave.h`, `phy_meshtastic.h`, `phy_meshcore.h`, `phy_nrf_mousejack.h` | The same |
| Wi-Fi: networks, clients, probes | `phy_80211_components.h`, `phy_80211_components.cc` | The same |
| Bluetooth from a scan and from a sniffer: services, companies, trackers, beacons, batteries | `phy_bluetooth.h`, `phy_btle.h`, `phy_btle.cc`, `uuid.h` | The same |

## Registries (not included)

SpectrumTrace reads these lists, but doesn't contain or redistribute them. Your program or its user supplies them as files, or has the library download them from their publishers to the user's own computer.

| List | Publisher |
|---|---|
| MA-L, MA-M, MA-S and IAB address blocks, and CID company IDs | IEEE Registration Authority |
| Company identifiers, service numbers, appearance values and classes of device | Bluetooth SIG, Assigned Numbers |

The Bluetooth SIG's files with service numbers, appearance values and classes of device state that they are proprietary and grant no license. Its file with company identifiers had no such statement when it was looked at on 2026-12-29, but that doesn't make it free. The IEEE's terms couldn't be read when this was written. Check both before you redistribute anything that contains their data, **including a database that has them loaded**.

The starter rules do mention individual organization names and some Bluetooth numbers, as facts needed to recognize a device. The numbers were looked up in [Nordic Semiconductor's copy](https://github.com/NordicSemiconductor/bluetooth-numbers-database) of the Bluetooth SIG list.

## Sources of the starter rules

Only facts were taken from these: what a network is called, or which number a device sends. No code or text was copied.

| What | Source |
|---|---|
| Names of Flock Safety cameras and their batteries | Ryan O'Horo, [Spotting Flock Safety's Falcon Cameras](https://www.ryanohoro.com/post/spotting-flock-safety-s-falcon-cameras) |
| Service numbers of Raven gunshot detectors | [flock-you](https://github.com/colonelpanichacks/flock-you), which credits GainSec |
| Why Flock cameras aren't recognized by address block | SimeonOnSecurity, [audit of address-block matching](https://simeononsecurity.com/articles/flock-finder-oui-false-positive-audit-2026/) |
| Which company numbers camera glasses send | [Nearby Glasses](https://github.com/yjeanrenaud/yj_nearbyglasses) |
| Service number and default name of Meshtastic radios | Meshtastic, [client API](https://meshtastic.org/docs/development/device/client-api/) and [firmware](https://github.com/meshtastic/firmware) |
| Setup network of Blink cameras | [Blink support](https://support.blinkforhome.com/en_US/setting-up-mini/setting-up-your-plug-in-camera) |
| Networks of Arlo base stations | [Arlo community](https://community.arlo.com/t5/Arlo/Arlo-Base-Station-Network-Name-Changed/m-p/1722245) |

## Sources of the radio types

| What | Source |
|---|---|
| The address of an aircraft, and what "~" before it means | readsb, [description of its JSON files](https://github.com/wiedehopf/readsb/blob/dev/README-json.md) |
| What CDMA and WCDMA towers are identified by | Android Open Source Project, [CellIdentityCdma](https://github.com/aosp-mirror/platform_frameworks_base/blob/main/telephony/java/android/telephony/CellIdentityCdma.java) and [CellIdentityWcdma](https://github.com/aosp-mirror/platform_frameworks_base/blob/main/telephony/java/android/telephony/CellIdentityWcdma.java) |
| Everything taken from Kismet | See [above](#kismet-facts-only) |

## Libraries

The NuGet packages and their versions are listed in `Directory.Packages.props`, each under its own license.
