# Third-party notices

## DualSideDoorBreach (maschine34675) — https://github.com/maschine34675/DualSideDoorBreach

Used in `SAIN/Classes/Bot/Doors/BotDoorBreacher.cs` (dual-side breach swing direction).

```
MIT License

Copyright (c) 2026 maschine34675

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## doordash (bmpq / tarkin) — https://github.com/bmpq/spt-doordash

Used in `SAIN/Classes/Bot/Doors/BotDoorBreacher.cs` (sprint ram breach, door swing check, rammer damage). License: MIT, as stated on its Forge mod page https://sp-mod.com/mod/2214/doordash (the GitHub repository has no license file). Credited here and in README. Will be removed on the author's request.

## ORBIT (Chazut) — https://github.com/Chazut/ORBIT

Not copied verbatim: the approach was re-implemented on SAIN's own door classes on 2026-09-20 and adjusted since from in-game problems.
Current state (full history in Korean: `changelog/FIXES.md` section 16):

1. Door-state finalize watchdog (after ORBIT's `DoorWatch` / `DoorSystem`) — now in `SAIN/Classes/PlayerManager/Doors/DoorHandler.cs`.
   Every door on the map is watched through `OnDoorStateChanged` (whoever opened it, as ORBIT's `DoorSystem` does). A door stuck in
   `Interacting` is finalized after 1.2 s (was 3 s), waits while a player or bot is still in its own door animation (10 s / 4 s),
   only opens a locked door when a kick really landed, and re-syncs BSG's interaction record so the door keeps working.
2. Sprint off + 0.25x speed near doors (ORBIT `MovementSystem.HandleDoors`, same factor) — `SAIN/Classes/Bot/Mover/BotPathData.cs`.
   Normal moves: any door within 3 m, as in ORBIT. Urgent combat moves (cover, retreat, grenade, rush while under fire or with
   the enemy seen in the last 3 s): shut doors only, slow-down only in the last 1.5 m. Sprint-ram moves: no slow-down.
3. Horizontal-only stillness check (ORBIT `SoftStuckRemediation`) — `BotPathData.CheckStuck`. A fixed 0.05 m threshold instead
   of ORBIT's speed-scaled one (not verified for SAIN's speed units). Unchanged since 2026-09-20.

The bundled zzap presets also use ORBIT's recommended personality mix and extraction settings. ORBIT's own license also credits
Phobos (SleepingPills, MIT) for its dispatch foundation; that part is not used here.

```
MIT License

Copyright (c) 2026 Chazu

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## COMET (Chazut) — https://github.com/Chazut/COMET

Fixes from COMET 1.2.0 (behavior baseline: SAIN zzap `fbb86b83` / Remix7.6) ported back into zzap on 2026-11-29 with the author's
permission requested (comet-port branch). COMET's policy code was adapted to zzap's own classes; settings are zzap switches.
Ported so far:

1. Bot footstep range by gait (COMET P01, `Shared/FootstepAudibility.cs`) — `SAIN/Classes/Bot/Sense/Hearing/FootstepGaitRange.cs`,
   `HearingAnalysis.CheckGaitFootstep`; settings `Hearing.GaitFootstepRange`, `GaitQuietStepRange`, `GaitWalkStepRange`, `GaitSprintStepRange`.
2. Emergency reload only when needed (COMET W04, `Shared/QuickReload.cs` `QuickReloadPolicy.Evaluate`, `Client/QuickReloadAdapter.cs`) —
   `SAIN/Patches/QuickReloadPatch.KeepReason`, `WeaponLog.FeedingSpareMagazines` / `RoundCapacity`; settings
   `CloseCombat.QuickReloadMaxAmmoPercent` (30), `QuickReloadThreatDistance` (35).
3. Keep the inserted magazine on a tie or a loss (COMET "magazine exchanges without an ammo gain", `Client/ReloadMagazineGain.cs`) —
   `WeaponLog.KeepsCurrentMagazine` / `FeedableRounds`, `SelfActionDecisionClass.TryReload`.
4. Wrong-ammunition magazines (COMET Raid457, `Client/ReloadInventoryAdapter.cs`) — `SAIN/Patches/CompatibleAmmoPatch.cs`
   (`GetMagazineForReload` and `HaveBullets` postfixes), `WeaponLog.Feeds` / `BestFeedingMagazine`, feed-aware `LoadedRounds` / `HasAmmoFor`.
5. Leave and escape spotted cover (COMET "exposed cover", `Client/ExposedCoverEscape.cs`, `Client/CoverExposureAdapter.cs`) —
   `SAIN/Classes/Bot/ExposedCoverEscape.cs`, `SAINCoverClass` (GetHit, UpdateCover, FindCoverPoint); setting `Cover.EscapeSpottedCover`.
6. Let go of an unreachable contact after 45 s idle in cover (COMET "inaccessible contact in native SeekCover", `Shared/StalledCoverContact.cs`) —
   `SAIN/Classes/Bot/EnemyClasses/Checkers/UnreachableContactWatch.cs`, `EnemyKnownChecker`; setting `Cover.ForgetUnreachableInCover` (45 s).
7. No bush cover in autumn / winter (COMET "autumn and winter foliage cover", `Client/SeasonalCoverAdapter.cs`) —
   `SAIN/Classes/Coverfinder/SeasonalCover.cs`, `CoverAnalyzer.CheckColliderForCover`, `SAINCoverClass`; setting `Cover.NoBushCoverInBareSeasons`.
8. Flashlight / laser detection rays (COMET "flashlight and laser detection", `Client/LightDetectionAdapter.cs`) —
   `Types/Jobs/RaycastJob.cs` (point-list rays normalized, full distance), `FlashlightRaycastJob` calls `AddLaserPathPoints`.
9. Squad building siege (COMET S11, `Client/SquadSiege.cs`, `Client/SiegeBuilding.cs`, `Client/SiegeRoomCatalog.cs`, `Shared/SiegeCoverage.cs`) —
   `SAIN/Classes/Bot/Tactics/SquadSiege.cs` (coverage matching, watch time, squad hold), `SquadSiegeRooms.cs` (EFT acoustic rooms and
   exits), `DoorHandler.TryGetDoor`, `EnemyDecisionClass.GetDecision`, `FreezeAction` (exit gaze); settings `SquadCombat.SquadSiege`,
   `SquadSiegeWatchMin` / `Max` (10 / 30 s), `SquadSiegeSightRange` (35 m), `SquadSiegeContactAge` (15 s).
10. Recover the dropped magazine (COMET W04 magazine recovery, `Shared/MagazineRecovery.cs`, `Client/MagazineRecoveryAdapter.cs`,
   `Client/MagazineRecoveryLayer.cs`, `Client/QuickReloadAdapter.ObserveDroppedReloadMagazine`) — `SAIN/Classes/Bot/Tactics/MagazineRecovery.cs`,
   `SAIN/Patches/MagazineRecoveryPatch.cs` (GameWorld.ThrowItem postfix, EFT pickup), `PostCombatAction` (only inside the normal tidy-up time);
   settings `CloseCombat.RecoverDroppedMagazine` (experimental, off by default), `MagazineRecoveryDistance` (15 m).
11. 3D arrival for the back-door push (COMET S02 inward leg, `Client/SecondaryEntranceAdapter.cs`) — `SquadCombatClass` arrival test.
12. Wait for a repeated peek (COMET E03, `Shared/EncounterAdaptation.cs`, `Shared/EncounterScoring.cs`) —
    `SAIN/Classes/Bot/Tactics/RepeatedPeek.cs` (PeekTracker), `HiddenEnemyUtility` Hold bonus, `FreezeAction` aim; setting `CloseCombat.RepeatedPeekHold`.
13. Boss / guard / faction groups (COMET enemy role assessment, `Shared/EnemyRoleAssessment.cs`, `Client/EnemyRoleCapture.cs`,
    `Shared/ZzapUtility.cs` caution terms) — `SAIN/Classes/Bot/Tactics/EnemyRoles.cs`, `HiddenEnemyUtility`, `VisibleEnemyUtility`,
    `SquadStorm` join chance; setting `CloseCombat.RespectGroupRoles`.
14. Squad grenade suppression (COMET S10, `Client/SquadGrenadeSuppression.cs`) — `SAIN/Classes/Bot/Tactics/SquadGrenade.cs`,
    `EnemyDecisionClass.GetDecision`; setting `SquadCombat.SquadGrenadeSuppression`.
15. Hand the cover being left from SeekCover to the ShiftCover that follows (COMET "native SeekCover to ShiftCover handoff",
    `Client/ShiftCoverOrigin.cs`) — `SAINCoverClass.StopSeekingCoverForShift` / `TakeShiftOrigin`, `SeekCoverAction.Stop`,
    `ShiftCoverAction`, `EnemyDecisionClass.shallShiftCover` (no shift without a taller candidate). A SAIN defect fix, no setting.

Ported from COMET 1.3.0 into zzap Remake8.2 on 2026-12-04 (the author gave standing permission for COMET ports). COMET's policy
code was adapted to zzap's own classes; settings are zzap switches. COMET's wounded-state withdrawal conditions were left out.

16. Release a contact whose search never starts moving (COMET 1.3.0 P09, `Client/SearchAbandonmentAdapter.cs`) —
    `SAIN/Classes/Bot/EnemyClasses/Checkers/EnemyKnownChecker.cs`, `UnreachableContactWatch.cs`.
17. Stop repeated first aid on a limb that needs nothing more, swap a bleed kit that cannot pay for the bleed (COMET 1.3.0 H01,
    `Client/MedicalChoiceAdapter.cs`) — `SAIN/Patches/FirstAidRepeatPatch.cs`.
18. A PMC hit from 80 m+ by a shooter it never saw prefers cover for 3 s (COMET 1.3.0 A15, `Client/IncomingFireCoverAdapter.cs`) —
    `SAIN/Classes/Bot/Tactics/DistantHitCover.cs`, `BotHitByEnemyClass`.
19. Indoors an assault rifle with 10+ usable rounds over a bolt-action (COMET 1.3.0 W05, `Client/WeaponRangeAdapter.cs`) —
    `CombatWeaponClass`, `SAIN/Classes/Bot/Tactics/WeaponLog.cs`.
20. Withdraw after a setback in a fight and avoid contacts worth avoiding, by personality (COMET 1.3.0 A14,
    `Client/FightWithdrawalAdapter.cs`, `Client/ConflictAvoidanceAdapter.cs`) — `SAIN/Classes/Bot/Tactics/ContactAvoidance.cs`,
    `ContactAvoidanceSettings`. zzap additions: a withdrawal hold in cover breaks on incoming fire; a bot ORBIT is walking out of
    the raid counts as leaving (read-only, `ExtractOrbitBridge.cs`).

```
MIT License

Copyright (c) 2026 Chazut

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## liquidwarp's SAIN fixes (liquidwarp) — https://github.com/liquidwarp/SPT-SAIN

liquidwarp/SPT-SAIN is a fork of SAIN under SAIN's own MIT license (Copyright (c) 2026 Solarint, the same text as this repository's
`LICENSE`). Fixes to inherited SAIN code, ported into zzap on 2026-11-30 (COMET by Chazut uses the same fixes and pointed to them).
Credit for the original fixes belongs to liquidwarp:

1. Raycasts that only checked the first metre: path-visibility rays normalized over the whole segment, and the grenade landing
   check's second leg cast from the arc's top toward the target — [`0eec6371`](https://github.com/liquidwarp/SPT-SAIN/commit/0eec6371e7fe78b3c17b89abb79e44ade015c4f8),
   `SAIN/Types/Jobs/RaycastJob.cs` (`PathVisionJob`), `SAIN/Helpers/Vector.cs`.
2. Enemy-active check read the observing bot's own component; the same-profile check was unreachable —
   [`fc38b64a`](https://github.com/liquidwarp/SPT-SAIN/commit/fc38b64ac6a871031328aa4465d1bc8c57a97a23), `Enemy.IsEnemyActive` / `IsEnemyValid`.
3. A cleared enemy path forgets the last checked position — [`2a402ece`](https://github.com/liquidwarp/SPT-SAIN/commit/2a402ece56bde6bbc20c79212eff1705bad42e9e)
   (zzap already cached only after the throttle), `SAINEnemyPath.Clear`.
4. Recoil decay by elapsed time instead of once per bot tick, signed angles — [`8bc11748`](https://github.com/liquidwarp/SPT-SAIN/commit/8bc11748db7a1b1d775edce32ddb9a221bec01b0),
   `Recoil.CalcRecoilDecay` (zzap's marksman settle multiplier kept).
5. Pose and lean smoothing by elapsed time (0.25 s cap) — [`7563d1f5`](https://github.com/liquidwarp/SPT-SAIN/commit/7563d1f59f9adcd7f2dd272c2f6daca9b76a22a2),
   `SmoothDampenedFloat.GetSinceLastCall`, `PoseClass`, `LeanClass`.
6. A surgery started outside SAIN is kept or cancelled by SAIN's surgery rule — [`f2c4db5e`](https://github.com/liquidwarp/SPT-SAIN/commit/f2c4db5ee3c2a09328d80324a5bc5694eecc3616),
   `SelfActionDecisionClass.CheckContinueSelfAction`.

Second set, also ported on 2026-11-30:

7. No weapon selection on a dead bot whose weapon manager was disposed — [`82d121c6`](https://github.com/liquidwarp/SPT-SAIN/commit/82d121c6af21ed22bcf2a3bbb9f97fe469bbcef7),
   `GenericPatches.WeaponTakenAfterDisposePatch`.
8. Group hostility for groups whose first bot is not active yet, and existing bots for a new group's first bot —
   [`2a71aa87`](https://github.com/liquidwarp/SPT-SAIN/commit/2a71aa874b84796d429f28be2e3c098ba644dac4), [`9197fca6`](https://github.com/liquidwarp/SPT-SAIN/commit/9197fca6f422f66b9266b7e3f348333aaf01855a), `FixPatches.GroupHostilityPatch`.
9. A stuck reload is cleared with or without an enemy — [`683c8a9c`](https://github.com/liquidwarp/SPT-SAIN/commit/683c8a9c1ac78350cf54a68f600ad520c5cf5782),
   `SelfActionDecisionClass.ManualUpdate` (zzap keeps its own reload code; only the clearing is taken).
10. Switching between SeekCover and Retreat no longer restarts the shared cover action — same commit, `CombatSoloLayer.IsCurrentActionEnding`.
11. Paths checked with the mover's full corner read and retried when unusable — [`adc097e4`](https://github.com/liquidwarp/SPT-SAIN/commit/adc097e41ef2c46df9934d7e2b5369323ead428a),
   [`8d651957`](https://github.com/liquidwarp/SPT-SAIN/commit/8d6519577aad946e9f867ae3f08abc7d48d99dbf), `SAINEnemyPath.HasUsablePath`, `SearchPathFinder.CheckEnemyPath`.
12. Search stops when its path is lost and finishes at the end of a complete path — [`cfa278f5`](https://github.com/liquidwarp/SPT-SAIN/commit/cfa278f5c8698f4188972fa396e9496c57529718),
   [`c2b38dd1`](https://github.com/liquidwarp/SPT-SAIN/commit/c2b38dd1b8b4105ee61d9f8fdf03400df85a31eb), [`62e36a0b`](https://github.com/liquidwarp/SPT-SAIN/commit/62e36a0bb2cbd1ce142fa9c71b1836d708ef2041), `SearchPathFinder`, `SearchDecider`.
13. Sighting reports only reach squad members in communication range — [`379d6605`](https://github.com/liquidwarp/SPT-SAIN/commit/379d660500e05ea83eb7bdbd04b3e5be110a1f63),
   `Squad` sighting report.

## SAIN 5.0 RC2 (Chazut, ArchangelWTF) — https://github.com/ArchangelWTF/SAIN/tree/feat/SAIN-5

SAIN 5.0 RC2 merges COMET (Chazut) into ArchangelWTF's SAIN and is distributed under SAIN's MIT license (Copyright (c) 2026 Solarint, the
text in this repository's `LICENSE`) and COMET's MIT license (Copyright (c) 2026 Chazut, reproduced above). Its credits also thank ODT for
tracing why some bot behaviour depended on the frame rate, and liquidwarp for fixes. Reworked for zzap's own classes in Rebuild 1.0.0:

1. Spotting time from the real time between look checks (`8cc9506b`, `0e7bc6c2`) — `EnemyLookClock`.
2. Saved settings that never reached the bots (`3f8ce506`) — `SainSettingsExtensions`, hearing, mover and grenade settings.
3. Ray length and vision job faults, bot state and cleanup (`8b5ca791`, `8d3b5f84`) — raycast jobs, `Recoil`, `Squad`, `SAINEnemyStatus`.
4. Perception, reload, cover, foliage, zombie and recoil fixes (`9342ca02`, `faaa6898`, `2e8384f8`, `3e7a3736`, `f521909e`, `875210db`).
5. Bots stuck behind open door leaves or off the navmesh (`a24f30ac`, `f312ecad`) — `DoorDetour`, `DoorSwing`.
6. Movement and aiming timing across frame rates (part of `89aacba3`) — `MovementAimTimingPatch` (a prefix instead of a transpiler).
7. Finishing first aid before moving on, stale first-aid timers (`44743551`) — `BotSurgery`, `StaleFirstAidTimerPatch`.
8. Calm first shot, local light at first contact, grenade arc budget, door claims per squad — `CalmFirstShot`, `SceneExposure`,
   `GrenadeThrowDecider`, `DoorTacticClass`.

SAIN 5.0 RC3 (same authors, same licenses), reworked in Rebuild 1.0.1:

9. Sieges skip windows and accept doorways set deep in a wall — `SquadSiegeRooms`.
10. Loading round by round (SKS, tube shotguns, fixed magazines) is cut short when an enemy is in front of the bot — `CombatReload`.
11. Single shots that never finished, and surgery that was cancelled but kept the hands busy — `SingleShotRecovery`, `BotSurgery`.
12. Squad roles check distance, approach time and who is suppressing — `SquadCombatClass`.
13. Bullet drop is no longer added when a bot shoots at another bot — `AimClass`.
14. Smaller fixes: fewer allocations in cover paths and player data, sounds with empty hands, unknown map names logged once.

SAIN 5.0 RC4 (Chazut, https://github.com/Chazut/SAIN, with the SPT 5.0 port by Fums, https://github.com/MrFums, and ArchangelWTF; same
MIT license), reworked in Rebuild 1.1.3:

15. The first-contact aim delay is used up once, and a bot that joins a group is no longer its enemy (`5e729d44`) — `AimTimePatch`,
    `PmcSquadJoinPatch`.
16. Only the surgery kit restores health (`66fc280d`) — `DoSurgeryAction`, `BotSurgery`.
17. Reloads and weapon checks with the gun lowered (`aa542e1b`, `3e1b29c5`) — `SAINMoverClass`, `Firemode`, `SearchAction`,
    `WeaponCheckStancePatch`.
18. The game's grenade orders through doors and windows (`ba5135d0`) — `PortalGrenadeRequestPatch`.
19. Maps missing from older presets (`4aac4fa2`) — `SAINLocationSettingsClass`.
20. Late callbacks at raid end, removed bots, Partisan and cached grenade requests (`f3a0c3a9`, `8350ecae`, `4eb61d4a`, `865036e0`,
    `59650cbd`) — `LateCallbackPatches`.
21. Prefire at the last clear chest sample, last seen spot for the squad (`edcd60c1`) — `EnemyPartsClass`, `EnemyVisionClass`, `CornerChase`.
22. Fixes made by Fums in the SPT 5.0 port: dodging a grenade out to 23 m, stepping aside when a squadmate blocks the shot, forgetting a
    far enemy who stays away (`e329192b`) — `GrenadeReactionClass`, `StandAndShootAction`, `EnemyKnownChecker`.
23. Squadmates spread out from a grenade, sights down while running from one, optional fire at sounds in bushes —
    `AvoidGrenadeAction`, `AimDownSightsController`, `SAINBotSuppressClass.Foliage`.
24. Slowing down only for doors on the way, frag before flash in an attack, falling back with a wound that cannot be treated or without
    cover, avoiding contacts when badly hurt, PMC and cultist hostility, raider and Scourge hostility — `DoorOpener`, `BotPathData`,
    `GrenadeThrowDecider`, `ContactAvoidance`, `SquadHostilityPatches`.
25. The idea that bots fighting each other far from every human player skip their tactics (the zzap code and conditions are its own) —
    `FarFight`.

SAIN 5.0.0 RC5.2 (Chazut, https://github.com/Chazut/SAIN, commits `b23858fa`..`6016c850`, with work by Fums, Thuy Kobe and 糕; same MIT
license), reworked in Rebuild 1.2.0:

26. First aid that a hit interrupted (`71792fd8`, Thuy Kobe), a new path for a stuck sprinting bot (`948f6b43`, 糕), item extracts
    (`b23858fa`, 糕) — `FirstAidCost`, `SAINMoverClass`, the extract code.
27. Bots updated twice per frame after a hideout visit (`e743d8a3`) and repeated reads (`f1452071`) — `WorldTickPatch`, `GameWorldComponent`.
28. Shooting math: arm wounds, pose, moving targets, point-blank reaction time, flashlight and laser dazzle by distance, near misses,
    suppression strength and recoil (`e659232b`, Fums) — `CombatModifiers`, `BulletFlyBy`, `TargetMotion`, `AimClass`, `FlashLightDazzleClass`.
29. Searches that move on to a newer position, enemies known only by sound, giving up a far enemy (`e659232b`) — `FarEnemyGiveUp`,
    the search and decision code.
30. Covering a squadmate who reloads or heals, glancing around while hurt, keeping cover through a reload, and the long-range sidestep
    (`e659232b`) — `SquadDecisionClass`, `StandAndShootAction`, `LongRangeSidestep`, `SAINLayer`. Preset numbers are zzap's own.

## BigBrain and Waypoints (DrakiaXYZ) — https://github.com/DrakiaXYZ/SPT-BigBrain , https://github.com/DrakiaXYZ/SPT-Waypoints

The Rebuild 1.0.0 archive includes unofficial SPT 5.0 builds of both mods, because no official 5.0 versions existed when it was made.
The Rebuild 1.0.1 archive includes neither: the official BigBrain 2.0.0 for SPT 5.0 has to be installed separately
(https://sp-mod.com/mod/902/bigbrain), and Waypoints is not needed any more. One file of Waypoints is still in the archive, the Labs
navmesh (`BepInEx/plugins/SAIN/navmesh/laboratory-navmesh.bundle`), which SAIN loads on blackout Labs only.

The builds bundled with 1.0.0 were adapted by R_F and are not releases of DrakiaXYZ or rootdarkarchon; please do not contact them
about these builds.

- **BigBrain** (from 1.5.0, Rebuild 1.0.0 only): built for IL2CPP and .NET 10, custom layers and logics registered as game types, layer order and
  exclusion adapted to the bot brains of the 5.0 game.
- **Waypoints** (from 1.10.0, Rebuild 1.0.0 only): built for IL2CPP and .NET 10, navmesh loading, door links and door events adapted to the 5.0 game.
  The navmesh bundles are the originals. The one for Interchange is left out, because it does not cover the area added in
  SPT 5.0. Blackout Labs uses the Labs bundle.

In the 1.0.0 archive each folder holds the original `LICENSE` and a `NOTICE.txt` with the same information. Waypoints is based on
1.10.0 by rootdarkarchon (https://github.com/rootdarkarchon/SPT-Waypoints), which carves event props out of the navmesh and stops idle door
obstacles from costing frame time. Both are MIT:

```
MIT License

Copyright (c) 2023-2026 DrakiaXYZ

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## TwitchPlayers (harmony) — https://github.com/harmonyzt/TwitchPlayers

The bundled zzap presets (`SAINServerMod/Presets/`) use the shooting, aiming and reaction values of the TwitchPlayers (hardcore) preset.
License: MIT, as stated on its Forge mod page https://sp-mod.com/mod/1895/sain-twitch-players (the GitHub repository has no license file). Credited here and in README. Will be removed on the author's request.

## Advanced Movement (Sage) — https://github.com/SageSPT/Advanced-Movement

Optional link only. When Advanced Movement is installed separately, SAIN plays its slide and dive body animations on bots by calling the installed mod at runtime (`SAIN/Plugin/AdvancedMovementInterop.cs`); the bot's movement itself is SAIN's own code (`SAIN/Classes/Bot/Mover/BotAdvancedMoves.cs`).
License: All Rights Reserved (Copyright © 2026 Sage). The author allowed use as a dependency / soft dependency as long as their mod is not modified or merged. No code, data or files of Advanced Movement are copied, modified or shipped in this repository or its release archives. Without Advanced Movement installed, nothing changes.
