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

## TwitchPlayers (harmony) — https://github.com/harmonyzt/TwitchPlayers

The bundled zzap presets (`SAINServerMod/Presets/`) use the shooting, aiming and reaction values of the TwitchPlayers (hardcore) preset.
License: MIT, as stated on its Forge mod page https://sp-mod.com/mod/1895/sain-twitch-players (the GitHub repository has no license file). Credited here and in README. Will be removed on the author's request.
