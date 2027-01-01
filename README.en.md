<p align="center">
  <a href="README.md"><img alt="한국어" src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-%ED%95%9C%EA%B5%AD%EC%96%B4%EB%A1%9C%20%EB%B3%B4%EA%B8%B0-6e7681?style=for-the-badge"></a>
  <a href="README.en.md"><img alt="English (this page)" src="https://img.shields.io/badge/English-This%20page-1f6feb?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en"><img src="site/img/og.jpg" alt="SAIN zzap project site" width="820"></a>
</p>

<h2 align="center">📖 <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en">Everything is explained on the project site →</a></h2>
<p align="center">Tactics · door-stuck fixes · settings screens · presets · compatible mods · bug reports — one page, with GIFs.</p>

<p align="center">
  <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en"><img alt="Open the project site" src="https://img.shields.io/badge/Project%20site-Open-f5c518?style=for-the-badge"></a>
  <a href="https://github.com/danyhappy564-cmyk/SAIN-zzap--Bootleg-/releases/latest"><img alt="Download the latest release" src="https://img.shields.io/badge/Latest%20release-Download-2ea043?style=for-the-badge&logo=github&logoColor=white"></a>
</p>

---

### ⚠️ IMPORTANT NOTICE / DISCLAIMER

- **Original Author:** Solarint
- **Original Repository:** SAIN - Solarint's AI Modifications
- **Original Link:** https://github.com/Solarint/SAIN
- **License:** See upstream repository
- **This Port By:** R_F (danyhappy564-cmyk) — unofficial, AI-assisted port. Not affiliated with or endorsed by the original author.

1. **Reflection & Take-Downs:** I deeply reflect on the ECOT incident. As an AI-assisted "vibe coder," I will immediately delete files if the original authors ask.
2. **No Re-Distribution:** These ported builds are unverified, temporary fixes. Please do NOT re-upload or share them anywhere else.
3. **Do Not Pester Original Authors:** Never report bugs or pester original modders regarding issues from my unofficial ports.
4. **Full Credit & Respect:** I will always credit original creators on GitHub and prioritize their decisions above all else.
5. **Support Original Creators:** Instead of using my ports, please visit the original authors' Forge pages to leave kind words or tips.

---

## Changelog

The full changelog (326 entries) is in the [`changelog/`](changelog/) folder, 10 per file (higher number = newer, latest: [`CHANGELOG-033.md`](changelog/CHANGELOG-033.md)). Per-release summaries: [Releases](../../releases).

## SAIN zzap

**Original author · Original project (credits)**
- **Solarint** — SAIN (Solarint's AI Modifications) · https://github.com/Solarint/SAIN
- 4.x maintenance: **ArchangelWTF** · https://github.com/ArchangelWTF/SAIN
- Code and values taken from or modelled on:
  - **bmpq (tarkin)** — doordash · https://github.com/bmpq/spt-doordash · Forge https://sp-mod.com/mod/2214/doordash (MIT — as stated on its Forge page; the repository has no license file)
  - **maschine34675** — DualSideDoorBreach 2.0.2 · https://github.com/maschine34675/DualSideDoorBreach (MIT, Copyright (c) 2026 maschine34675)
  - **Chazut** — ORBIT · https://github.com/Chazut/ORBIT (MIT) — three door-stuck fixes (door-state watchdog, 0.25x slow-down near doors, horizontal-only stillness check) modelled on ORBIT's code, rewritten for SAIN's own door handling and adjusted since then from in-game problems (1.2 s watchdog for every door on the map, urgent moves slow only for shut doors from 1.5 m, and more — full history and current state in [`changelog/FIXES.md` section 16](changelog/FIXES.md) (Korean)). The zzap presets use ORBIT's recommended personality mix and extraction settings
  - **Chazut** — COMET · https://github.com/Chazut/COMET (MIT, Copyright (c) 2026 Chazut) — fixes and squad tactics COMET 1.2.0 made on top of zzap (building siege, waiting for a repeated peek, boss-escort caution, grenade suppression, picking a dropped magazine back up), brought back into zzap with the author's permission (bot footstep range by gait and more). Remake8.2 adds five more from COMET 1.3.0: withdrawing after a setback and avoiding contacts worth avoiding, by personality; 3 s of cover after an unseen 80 m+ hit; an assault rifle over a bolt-action indoors; no repeated first aid on the same limb and a bleed-kit swap; letting go of a search contact that never moves (wounded conditions left out). List in [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)
  - **liquidwarp** — SPT-SAIN · https://github.com/liquidwarp/SPT-SAIN (a SAIN fork, same MIT as SAIN) — thirteen fixes to inherited SAIN code (path-visibility rays that checked only the first metre, the grenade landing ray direction, the enemy-active check target, the path cache, recoil / pose / lean speed following the frame rate, taking over a surgery the game started, weapon selection on dead bots, hostility for late-activating groups, stuck reloads, cover / retreat restarts, retrying unwalkable paths, ending searches, sighting-report range; list in [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md))
  - **Chazut · Fums · ArchangelWTF** — SAIN 5.0 RC2 · RC3 · RC4 · RC5.2 · https://github.com/ArchangelWTF/SAIN/tree/feat/SAIN-5 · RC5.2 https://github.com/Chazut/SAIN (MIT) — spotting time, settings that did nothing, vision rays, cover, reload, healing and door-leaf fixes, the calm first shot, cutting a reload short, and building siege and squad role fixes, from RC4 aiming, healing and grenade fixes and the sidestep, and from RC5.2 shooting math, search and healing fixes, cover for busy squadmates and the long-range sidestep, reworked for zzap (including the own fixes of the SPT 5.0 port by **Fums**, https://github.com/MrFums). Includes the work RC2 thanks **ODT** (tracing the frame-rate dependence) and **liquidwarp** (fixes) for
  - **DrakiaXYZ** — BigBrain · https://github.com/DrakiaXYZ/SPT-BigBrain (MIT, Copyright (c) 2023-2026 DrakiaXYZ) — [install the official 5.0 version](https://sp-mod.com/mod/902/bigbrain) (2.0.0) yourself. The one navmesh file for blackout Labs is DrakiaXYZ's work too ([source](https://github.com/DrakiaXYZ/SPT-Waypoints), MIT)
  - **Sage** — Advanced Movement · https://github.com/SageSPT/Advanced-Movement (All Rights Reserved) — **optional link only**: when that mod is installed separately, bots use its slide and dive body animations. Used as a soft dependency with the author's permission (no merging or modifying); none of its code or files are copied, changed or shipped.
  - **harmony** — TwitchPlayers · https://github.com/harmonyzt/TwitchPlayers · Forge https://sp-mod.com/mod/1895/sain-twitch-players (MIT — as stated on its Forge page; the repository has no license file) — the zzap presets' shooting, aiming and reaction values come from the TwitchPlayers (hardcore) preset

An unofficial fork of SAIN (the mod that replaces EFT's bot AI). It ① fixes **bots getting stuck at doors**, ② adds **tactics modelled on veteran play**, and ③ ships ready-to-use **zzap presets**.

**SPT 5.0 only** (from Rebuild 1.0.0; for SPT 4.1 use [Remake8.2](../../releases/tag/remake8.2)) · based on upstream **SAIN v4.5.1** · the required [**BigBrain 2.0.0**](https://sp-mod.com/mod/902/bigbrain) is a separate download · recommended [**Pathing Fixes**](https://github.com/MrFums/PathingFixes-SPT5/releases/latest) (Fums, installed separately — opens up more rooms and doors for bots) · optional **Advanced Movement** (Sage, installed separately — with it, bots slide and dive too)

## Install / update

**Downloads**

| Mod | Author | Link |
|---|---|---|
| SAIN ZZAP | R_F (original by Solarint) | [Latest release](../../releases/latest) |
| BigBrain 2.0.0 (required) | DrakiaXYZ | [Download](https://sp-mod.com/mod/902/bigbrain) |
| Pathing Fixes (recommended) | Fums | [Download](https://github.com/MrFums/PathingFixes-SPT5/releases/latest) |

Each [release](../../releases/latest) has one `SAIN.REBUILD.<version>.7z` holding the client mod (`BepInEx`) and the server mod (`SPT_Runtime`). Coming from 1.0.0, first delete the `DrakiaXYZ-BigBrain` and `DrakiaXYZ-Waypoints` folders in `BepInEx/plugins`.

**BigBrain is not included.** The official 5.0 version is out, so install [BigBrain 2.0.0](https://sp-mod.com/mod/902/bigbrain) first. The official file sits elsewhere, so it does not overwrite the one that came with 1.0.0. SAIN 1.0.0 does not load with the official BigBrain 2.0.0, so update SAIN to 1.0.1 or later together with it.

**Coming from Remake on SPT 4.1:** don't copy 4.1 files into a 5.0 folder. Install fresh and bring over only your own presets and slots. Settings that used to do nothing (vision distance, aim time, spread, hearing delays) now work, so check those values in presets you bring along.

**Clean install (recommended):**
1. If you made presets, copy just those files somewhere safe (`SPT_Runtime/user/mods/Solarint-SAIN-ServerMod/Presets/`), including any with `[Modified]` in the name and your slots file `ClientData/botSettingsSlots.json`.
2. Delete both folders of any previous SAIN (upstream or this fork): `BepInEx/plugins/SAIN/`, `SPT_Runtime/user/mods/Solarint-SAIN-ServerMod/`
3. **Keep `BepInEx/config/SAIN-zzap/`** — it holds the player adaptation and learning data.
4. Extract the new 7z into your SPT folder (where `EscapeFromTarkov.exe` is) and put the files from step 1 back.
5. The first launch selects the `zzap` preset once. After that, whatever you pick in F6 sticks.

## Reporting bugs / lag

Always include `BepInEx/LogOutput.log`. How to turn on the raid journal, diagnostic logs and scene marks (F8) is in the [report section of the site](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#report).
**Never report this fork's issues to the original authors (Solarint / ArchangelWTF / DrakiaXYZ / rootdarkarchon).**

## More

- [Project site](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en) — [tactics](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#tactics) · [door fixes](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#doors) · [settings](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#settings) · [presets](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#presets) · [compatible mods](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#compat) · [performance & safety](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#perf) · [how it is tested](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/?lang=en#verify)
- [Release notes](../../releases) — what changed in each version
- [Detailed notes](docs/DETAILS.en.md) — feature tables, simulation lab, how to build: the full previous README
- [Door fix details](changelog/FIXES.md)

## License

Follows the original license by Solarint.
The bot door ramming code (`SAIN/Classes/Bot/Doors/BotDoorBreacher.cs`) contains code from doordash (bmpq, MIT) and DualSideDoorBreach (maschine34675, MIT — Copyright (c) 2026 maschine34675);
the door handling (`DoorOpener.cs`, `BotPathData.cs`) contains code modelled on ORBIT (Chazut, MIT); some hearing, magazine, cover and light-detection fixes and some squad tactics contain code from COMET (Chazut, MIT); thirteen fixes to inherited SAIN code contain code from liquidwarp (a SAIN fork, MIT); the Rebuild 1.0.0 fixes contain code from SAIN 5.0 RC2 (Chazut and ArchangelWTF, MIT); the zzap presets contain values from TwitchPlayers (harmony, MIT).
Bot slides and dives call Advanced Movement's (Sage, All Rights Reserved) body animations only when it is installed; none of its code or files are in this repository or the release archive.
Full permission notices and sources are in [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
