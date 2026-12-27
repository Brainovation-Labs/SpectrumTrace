# Third-party notices

This file covers all SpectrumTrace packages and is part of each. Take it along when you pass a program on that uses them.

## wardrive-go (inspiration only)

SpectrumTrace's classification follows an idea from **wardrive-go** by RocketGod: tell notable devices apart by combining address blocks, Bluetooth numbers and names, and group them into categories people care about.

- Project: <https://github.com/RocketGod-git/wardrive-go>
- The file that prompted the feature: `app/src/main/java/com/rocketgod/warble/classify/NotableDevices.kt`
- License: GPL-3.0

SpectrumTrace contains **none of its code and none of its curated lists**. The rule engine is an independent implementation, and the starter rules were written for this project. This clean-room approach is deliberate: copying either one would bring the GPL's terms with it. The approach only stays valid if nobody pastes from that repository later, so please don't.

The app itself is a different matter: `SpectrumTrace.Importers` reads the files it writes, including its verdict on a device ("Ring", "Ring home camera"). These verdicts are data in the user's own backup. The rules and the importer therefore know the brand names that the app uses there. The rules of December 2026 were written without opening that repository. The verdicts in two real backups served to see which brand names occur and to count how often finished rules agree. They were **not** used to collect the addresses that the app reacts to, which would have rebuilt its list through the back door.

## Registries (not included)

SpectrumTrace reads these lists, but doesn't contain or redistribute them. Your program or its user supplies them as files.

| List | Publisher |
|---|---|
| MA-L, MA-M and MA-S address blocks | IEEE Registration Authority |
| Company identifiers | Bluetooth SIG, Assigned Numbers |

The Bluetooth SIG file states that it is proprietary and grants no license. The IEEE's terms couldn't be read when this was written. Check both before you redistribute anything that contains their data, **including a database that has them loaded**.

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

## Libraries

The NuGet packages and their versions are listed in `Directory.Packages.props`, each under its own license.
