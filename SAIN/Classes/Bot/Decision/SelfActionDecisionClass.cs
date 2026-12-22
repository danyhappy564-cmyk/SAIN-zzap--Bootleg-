using SAIN.Helpers;
using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Decision;

public class SelfActionDecisionClass : BotBase
{
    public SelfActionDecisionClass(BotComponent sain)
        : base(sain) { }

    public ESelfActionType CurrentSelfAction
    {
        get { return Bot.Decision.CurrentSelfDecision; }
    }

    public bool GetDecision(out ESelfActionType Decision, Enemy enemy)
    {
        if (enemy == null)
        {
            Decision = ESelfActionType.None;
            return false;
        }

        BotOwner botOwner = BotOwner;
        if (botOwner.WeaponManager?.Reload.Reloading == true)
        {
            _lastReloadTime = Time.time;
        }
        if (CheckContinueSelfAction(out Decision, enemy))
        {
            return true;
        }
        if (botOwner.ShootData.Shooting)
        {
            Decision = ESelfActionType.None;
            return false;
        }
        if (CheckDoReload(enemy, Bot))
        {
            //botOwner.ShootData.BlockFor(1.0f);
            Decision = ESelfActionType.Reload;
            return true;
        }
        return StartBotHeal(ref Decision);
    }

    private float _lastReloadTime;

    public override void ManualUpdate()
    {
        // zzap (from liquidwarp/SPT-SAIN 683c8a9c, MIT): runs whether or not the bot has an enemy, so a stuck reload can't block
        // patrolling either.
        BotReload reload = BotOwner?.WeaponManager?.Reload;
        if (reload?.Reloading == true)
        {
            ClearStuckReload(reload);
        }
        base.ManualUpdate();
    }

    private void ClearStuckReload(BotReload reload)
    {
        // EFT's CheckReloadLongTime clears a reload stuck for 16 s (magazine) or 40 s (loose ammo), but only once per weapon
        // (_reloadFailDebug), and SAIN otherwise only calls it during the 8 s reload decision.
        reload._reloadFailDebug = false;
        reload.CheckReloadLongTime();
        if (!reload.Reloading)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.stuckCleared");
            Logger.LogWarning($"[{Bot.name}] Reload of [{BotOwner.WeaponManager.CurrentWeapon?.Name}] stuck for {Time.time - reload._reloadStartTime:F1}s, cleared reload state");
        }
    }

    private bool CheckDoReload(Enemy enemy, BotComponent bot)
    {
        const float RELOAD_AMMORATIO_MIN_PEACE = 0.7f;
        const float RELOAD_AMMORATIO_MAX = 0.8f;

        if (Time.time - _lastReloadTime < 1f)
        {
            return false;
        }

        if (
            Il2.Is<Player.FirearmController>(Player.HandsController, out var firearmController)
            && (firearmController.IsInReloadOperation() || firearmController.IsInInteraction())
        )
        {
            return false;
        }

        BotOwner botOwner = bot.BotOwner;
        if (botOwner.Medecine?.Using == true)
        {
            return false;
        }

        var weaponManager = botOwner.WeaponManager;
        if (weaponManager == null)
        {
            return false;
        }

        if (weaponManager.IsMelee)
        {
            if (!weaponManager.Melee.ShallEndRun)
            {
                return false;
            }
            //bool holsterRefilled = ReloadClass.RefillMagsInSlot(EquipmentSlot.Holster, bot, weaponManager, 1, true);
            //bool secondRefilled = ReloadClass.RefillMagsInSlot(EquipmentSlot.SecondPrimaryWeapon, bot, weaponManager, 1, true);
            //bool primaryRefilled = ReloadClass.RefillMagsInSlot(EquipmentSlot.FirstPrimaryWeapon, bot, weaponManager, 1, true);
            //if (!holsterRefilled &&
            //    !secondRefilled &&
            //    !primaryRefilled)
            //{
            //    Logger.LogWarning("Cant refill weapons!");
            //    return false;
            //}
            if (weaponManager.Reload?.Reloading != true)
            {
                weaponManager.Selector.TryChangeWeapon(true);
            }

            return false;
        }

        var reload = weaponManager.Reload;
        if (reload == null)
        {
            return false;
        }

        if (reload.Reloading)
        {
            return false;
        }

        if (!weaponManager.IsReady)
        {
            return false;
        }

        if (weaponManager.ShootController?.CanStartReload() != true)
        {
            return false;
        }

        if (
            botOwner.WeaponManager.Malfunctions.HaveMalfunction()
            && botOwner.WeaponManager.Malfunctions.MalfunctionType() != Weapon.EMalfunctionState.Misfire
        )
        {
            return false;
        }

        // zzap (SAIN rc3 54c05ae2): don't open the bolt with a live round and the enemy in the sights, or right after breaking off a reload
        if (enemy != null
            && Il2.Is<Weapon>(Player.HandsController?.Item, out var ready)
            && (CombatReload.KeepReady(ready, enemy.IsVisible, enemy.CanShoot, bot.Decision.CurrentCombatDecision == ECombatDecision.RushEnemy)
                || (bot.SelfActions.InterruptedReload.Active
                    && bot.SelfActions.InterruptedReload.Hold(
                        ready,
                        botOwner.Memory.IsUnderFire
                            || bot.Medical.TimeSinceShot < 3f
                            || (enemy.Seen && enemy.TimeSinceSeen < 5f)
                            || (enemy.Heard && enemy.TimeSinceHeard < 3f)))))
        {
            return false;
        }

        _nextGetRatioTime = Time.time + 0.025f;
        _ammoRatio = getAmmoRatio(reload);

        // zzap: reload timing by expected gain in a fight (reload now / keep shooting / pistol).
        if (SAIN.SAINComponent.Classes.Tactics.ReloadUtility.Applies(enemy, _ammoRatio) && Bot.CombatWeapon != null)
        {
            bool pistolReady = Bot.CombatWeapon.PistolReady();
            foreach (var (choice, score) in SAIN.SAINComponent.Classes.Tactics.ReloadUtility.Rank(Bot, enemy, _ammoRatio, pistolReady))
            {
                switch (choice)
                {
                    case SAIN.SAINComponent.Classes.Tactics.ReloadUtility.EChoice.Hold:
                        // Hold is always in the list, so an empty gun whose Reload/Pistol both failed lands here
                        // (7th sim: the fallback after the loop never ran - a bot sat 5 min with an empty gun).
                        OutOfAmmoFallback(weaponManager, reload, enemy);
                        return false;

                    case SAIN.SAINComponent.Classes.Tactics.ReloadUtility.EChoice.Pistol:
                        // zzap (10/6 sim: 301 "refused" in 300s from one Rat with an empty gun, no reload ammo and no pistol):
                        // Pistol is always in the ranked list (score 0 when no pistol is ready), so a failed reload fell through
                        // to SwapToPistol every tick, counted a refusal and pushed its 3s backoff forward forever. Only ask when
                        // a loaded pistol is actually ready.
                        // 2026-10-21 sim (Bot1 MP7 0/40 +3 mags, enemy hidden 35m, 2 PING-PONG lines): Reload ranked first but
                        // couldn't start, so this drew the pistol at score 0 (= no enemy in sight within 30m) and the weapon
                        // class put the main gun back 2s later (enemy gone). Only when the pistol scored at all.
                        if (score > 0f && pistolReady && Bot.CombatWeapon.SwapToPistol(enemy, _ammoRatio))
                        {
                            _lastReloadTime = Time.time;
                            return false;
                        }
                        break;

                    case SAIN.SAINComponent.Classes.Tactics.ReloadUtility.EChoice.Reload:
                        if (TryReload(botOwner, reload))
                        {
                            return true;
                        }
                        if (_heldCurrentMag)
                        {
                            return false; // the gun holds more than any spare: keep shooting, no pistol
                        }
                        break;
                }
            }
            OutOfAmmoFallback(weaponManager, reload, enemy);
            return false;
        }

        if (CheckReloadRatiosCanReload(enemy, RELOAD_AMMORATIO_MIN_PEACE, RELOAD_AMMORATIO_MAX, _ammoRatio))
        {
            // zzap: dry mid-fight with the enemy close -> pistol instead of a reload.
            if (Bot.CombatWeapon != null && Bot.CombatWeapon.TrySwapInsteadOfReload(enemy))
            {
                _lastReloadTime = Time.time;
                return false;
            }
            if (TryReload(botOwner, reload))
            {
                return true;
            }
            if (
                !_heldCurrentMag
                && enemy != null
                && enemy.IsVisible
                && enemy.RealDistance < 10f
                && !weaponManager.Selector.TryChangeWeapon(true)
                && weaponManager.Selector.CanChangeToMeleeWeapons
            )
            {
                weaponManager.Selector.ChangeToMelee();
            }
        }
        return false;
    }

    private float _nextOutOfAmmoSwap;
    private float _inHandReloadFailSince = -1f;
    private float _inHandReloadLastFail;

    /// <summary>
    /// zzap: the reload utility picked Reload but there is nothing to reload with (6th sim: bots with an empty gun asked
    /// "Reload" every 3s for minutes and never switched). Do what SAIN's own branch does after a failed reload - another
    /// gun with ammo, or the knife when the enemy is close - which the utility branch used to skip.
    /// </summary>
    private void OutOfAmmoFallback(BotWeaponManager weaponManager, BotReload reload, Enemy enemy)
    {
        if (reload == null || weaponManager.HaveBullets || Time.time < _nextOutOfAmmoSwap)
        {
            return;
        }
        _nextOutOfAmmoSwap = Time.time + 2f;

        // 15:34 sim (Bot1: AKM 0/30 with 4 magazines <-> empty pistol): the gun in hand is empty but has ammo to reload -
        // reload it instead of swapping to another gun.
        if (Il2.Is<Weapon>(Player.HandsController?.Item, out var inHand) && SAIN.SAINComponent.Classes.Tactics.WeaponLog.HasAmmoFor(Player, inHand))
        {
            if (!reload.Reloading && Time.time >= _reloadCheckBlockedUntil && TryReload(BotOwner, reload))
            {
                _inHandReloadFailSince = -1f;
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.noAmmo.reloadInstead");
                return;
            }
            // 10/13 21:47 sim (Bot79 AKMS 0/30 +2 mags, Bot161 MCX 0/30 +3, Bot200 T-5000M 0/5 +3; 11 PING-PONG lines): the
            // reload check said "not now" (EFT's 0.5s reload period, hands busy, a heal) and this went on to draw the pistol -
            // then EFT's own reload (TryChangeToMain, enemy far) put the empty main gun back, and round it went. A gun in hand
            // with ammo to reload is reloaded, not swapped: wait for the next check. Only after 6s of failed checks in a row
            // is another gun allowed (never sit on an empty gun).
            // a run of failures: the fallback is asked every 2s while the gun is dry - a gap means a new run
            if (_inHandReloadFailSince < 0f || Time.time - _inHandReloadLastFail > 4f)
            {
                _inHandReloadFailSince = Time.time;
            }
            _inHandReloadLastFail = Time.time;
            if (Time.time - _inHandReloadFailSince < 6f)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.noAmmo.waitReloadInHand");
                return;
            }
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.noAmmo.reloadStuckSwap");
        }
        _inHandReloadFailSince = -1f;

        // Pick a gun that actually has ammo, main first (BSG's TryChangeWeapon toggles without looking at ammo).
        var selector = weaponManager.Selector;
        if (SAIN.SAINComponent.Classes.Tactics.WeaponLog.PickGunWithAmmo(weaponManager, selector.EquipmentSlot, out EquipmentSlot slot))
        {
            selector._nextChangeTime = 0f;
            if (selector.TryChangeToSlot(slot, true))
            {
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"reload.noAmmo.to{slot}");
                return;
            }
        }
        if (enemy != null && enemy.IsVisible && enemy.RealDistance < 10f && weaponManager.Selector.CanChangeToMeleeWeapons)
        {
            weaponManager.Selector.ChangeToMelee();
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.noAmmo.melee");
            return;
        }
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.noAmmo.nothing");
    }

    // How long to stop asking a bot whose inventory BSG cannot walk. Long enough that the
    // cost is negligible, short enough that a bot which recovers (loots a mag, drops the
    // bad item) starts reloading again within a few seconds.
    private const float RELOAD_FAULT_BACKOFF = 10f;

    /// <summary>The last TryReload kept the inserted magazine on purpose (more or as many rounds as the one offered).</summary>
    private bool _heldCurrentMag;

    private float _reloadCheckBlockedUntil;
    private int _reloadFaults;
    private static bool _loggedReloadFault;

    /// <summary>zzap: post-combat top-up (no enemy around, so the normal reload decision never runs).</summary>
    public bool ReloadNow()
    {
        var reload = BotOwner?.WeaponManager?.Reload;
        if (reload == null || reload.Reloading || Time.time < _reloadCheckBlockedUntil)
        {
            return false;
        }
        return TryReload(BotOwner, reload);
    }

    private static bool HasRoomForLooseAmmo(Weapon weapon) =>
        weapon != null
        && (weapon.ChamberAmmoCount == 0 || (weapon.GetCurrentMagazine() is { } magazine && magazine.MaxCount > magazine.Count));

    private bool TryReload(BotOwner botOwner, BotReload reload)
    {
        // 2026-09-15 raid log: 901 identical exceptions in seven minutes, roughly two a
        // second, every one of them this exact stack:
        //
        //   IndexOutOfRangeException
        //     InventoryController.GetAcceptableItemsNonAlloc<T>(EquipmentSlot[], ...)
        //     InventoryController.GetReachableItemsOfTypeNonAlloc<T>
        //     BotReload.GetMagazineForReload(Weapon)
        //     BotReloadMagazine.CanReload(...)
        //     SelfActionDecisionClass.TryReload            <- us
        //     ... BotDecisionManager.ManualUpdate -> GameWorldUnityTickListener.Update
        //
        // 2026-09-19 update: root cause found (see README section 9), and it was never
        // BSG's inventory code or a mismatch in these bots' equipment. Use Items Anywhere
        // 2.1.4's Plugin.cs.ExtendFastAccessSlots() writes to BSG's STATIC field
        // Inventory.FastAccessSlots by merging into it instead of replacing it (2.1.3
        // replaced; 2.1.4 unions), so the array only ever grows and every inventory in the
        // game - players and bots alike - shares the same, ever-longer array. That's what
        // GetReachableItemsOfTypeNonAlloc walks into at IL offset 0. Downgrading to UIA
        // 2.1.3 makes this exception stop entirely; nothing here needed to change for it.
        //
        // The backoff below stays regardless: a mod mutating a BSG static is not a one-off,
        // and throwing an exception with a full managed stack capture twice a second is not
        // free even when rare - it lands on the main thread inside the world tick, which is
        // where the raid's frame time comes from. When the check faults, stop asking that
        // bot for a few seconds; the decision simply reads as "cannot reload right now," and
        // the log says it once instead of 901 times.
        if (Time.time < _reloadCheckBlockedUntil)
        {
            return false; // _heldCurrentMag stays as the last real check left it
        }
        _heldCurrentMag = false;

        Magazine magazine;
#if SPT5
        Il2CppSystem.Collections.Generic.List<Ammo> list; // EFT 1.3.5 interop list
#else
        List<Ammo> list;
#endif
        bool canReload;

        try
        {
            canReload = reload.CanReload(true, out magazine, out list);
        }
        catch (Exception error)
        {
            _reloadFaults++;
            // zzap (2026-10-11 sim, Labs 1.8 min, rogue Bot125): CanReload threw a StackOverflowException deep in EFT's
            // inventory code (InventoryController.CheckOverLimit), the 10 s backoff asked again, and the game died ~25 s
            // later. A stack overflow leaves Mono barely alive - never walk that bot's inventory again this raid. Any third
            // fault of another kind does the same.
            bool permanent = error is StackOverflowException || _reloadFaults >= 3;
            _reloadCheckBlockedUntil = permanent ? float.MaxValue : Time.time + RELOAD_FAULT_BACKOFF;
            if (permanent)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"reload.faultPermanent.{error.GetType().Name}");
                Logger.LogError($"[{Bot?.name}] [role {botOwner?.Profile?.Info?.Settings?.Role}] reload check off for the rest of the raid after {error.GetType().Name} (fault {_reloadFaults})");
            }

            if (!_loggedReloadFault)
            {
                _loggedReloadFault = true;
                var role = botOwner?.Profile?.Info?.Settings?.Role;
                Logger.LogError(
                    $"[{Bot?.name}] [role {role}] BotReload.CanReload threw walking this bot's inventory - "
                    + $"skipping its reload check for {RELOAD_FAULT_BACKOFF}s at a time. Root cause (as of "
                    + $"2026-09-19): Use Items Anywhere 2.1.4 merges into BSG's static "
                    + $"Inventory.FastAccessSlots instead of replacing it (README section 9) - downgrade to "
                    + $"2.1.3, or suspect a different mod mutating that static if this recurs. "
                    + $"Logged once per session. {error}");
            }

            return false;
        }

        // zzap Rebuild (SAIN rc2 faaa6898): EFT's loose ammo reload starts nothing and calls nothing back when the gun has no room.
        if (canReload && magazine == null && !HasRoomForLooseAmmo(botOwner.WeaponManager?.CurrentWeapon))
        {
            canReload = false;
        }

        if (!canReload)
        {
            // zzap: nothing to load (no spare mag / loose rounds for this gun). The reload utility asked again every tick
            // (one machine-gunner with 45% in the box: 5139 "reload" picks in a raid, each walking the whole inventory).
            // Rounds still in the gun -> ask again in 5s; dry -> 1s (the out-of-ammo fallback swaps guns meanwhile).
            _reloadCheckBlockedUntil = Time.time + (botOwner.WeaponManager?.HaveBullets == true ? 5f : 1f);
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.cantReload");
            return false;
        }

        // zzap (2026-11-29, from COMET by Chazut, MIT): EFT offers its fullest spare without looking at the inserted magazine -
        // a tie or a loss keeps the magazine in the gun (WeaponLog.KeepsCurrentMagazine). Not a failed reload: the callers
        // don't swap guns or draw the knife for it (_heldCurrentMag).
        if (magazine != null && (list == null || list.Count == 0)
            && SAIN.SAINComponent.Classes.Tactics.WeaponLog.KeepsCurrentMagazine(botOwner.WeaponManager?.CurrentWeapon, magazine, out int loadedNow, out int offered))
        {
            _heldCurrentMag = true;
            _reloadCheckBlockedUntil = Time.time + 2f;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("reload.keptCurrentMag");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat($"[Reload] [{Bot?.name}] kept the inserted magazine - {loadedNow} rounds vs {offered} in the one offered");
            }
            return false;
        }

        botOwner.ShootData.EndShoot();
        reload.Reloading = true;
        _lastReloadTime = Time.time;
        if (magazine != null)
        {
            reload.ReloadMagazine(magazine);
        }
        else if (list != null && list.Count > 0)
        {
            reload.ReloadAmmo(list);
        }
        return true;
    }

    private static bool CheckReloadRatiosCanReload(
        Enemy enemy,
        float RELOAD_AMMORATIO_MIN_PEACE,
        float RELOAD_AMMORATIO_MAX,
        float ammoRatio
    )
    {
        if (ammoRatio > 0f)
        {
            if (ammoRatio >= RELOAD_AMMORATIO_MAX)
            {
                return false;
            }
            if (enemy == null)
            {
                if (ammoRatio < RELOAD_AMMORATIO_MIN_PEACE)
                {
                    return true;
                }
                return false;
            }

            if (enemy.Events.OnSearch.Value)
            {
                if (ammoRatio < 0.2f)
                {
                    return true;
                }
                if (ammoRatio > 0.5f)
                {
                    return false;
                }
            }

            //if (!CheckReloadByAmmoRemaining(enemy, ammoRatio))
            //{
            //    return false;
            //}
            // TODO: Test to see if this is too much and makes bots not reload often enough
            foreach (var knownEnemy in enemy.Bot.EnemyController.KnownEnemies)
            {
                if (!CheckReloadByAmmoRemaining(knownEnemy, ammoRatio))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool StartBotHeal(ref ESelfActionType Decision)
    {
        if (_nextCheckHealTime < Time.time)
        {
            const float TimeSinceShotToBlockHeal = 0.5f;
            float TimeSinceShot = Bot.Medical.TimeSinceShot;
            if (TimeSinceShot < TimeSinceShotToBlockHeal)
            {
                _nextCheckHealTime = Time.time + 0.2f;
                return false;
            }
            _nextCheckHealTime = Time.time + 2f;
            // 15:34 sim (user: "some bots heal while rushing"): 4 pushes turned into first aid on the run. While pushing an
            // enemy with fresh info (under 5 s), only a dying bot may pop a stim - no first aid / surgery mid-push.
            // zzap (user 2026-10-20: "healing while running toward the enemy"): 2nd sim Bot12 pushed an enemy last known 19 s
            // before, 15 m off, switched to first aid and walked on toward him. A push is a push while he is that close and that
            // fresh: 30 s and 40 m (was 5 s, any distance).
            var pushed = Bot.GoalEnemy;
            if (Bot.Decision.CurrentCombatDecision == ECombatDecision.RushEnemy
                && pushed != null && (pushed.TimeSinceLastKnownUpdated < 5f
                    || (pushed.TimeSinceLastKnownUpdated < 30f && Mathf.Min(pushed.Path.PathLength, pushed.KnownPlaces.BotDistanceFromLastKnown * 1.3f) < 40f)))
            {
                if (Bot.Memory.Health.HealthStatus == ETagStatus.Dying && GetCanUseStims())
                {
                    Decision = ESelfActionType.Stims;
                    return true;
                }
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("heal.skippedPushing");
                return false;
            }
            // zzap: heal timing by expected gain while enemies are around (first aid / stim / surgery / wait).
            if (SAIN.SAINComponent.Classes.Tactics.HealUtility.Applies(Bot))
            {
                bool canFirstAid = TimeSinceShot >= 0.66f && CanUseFirstAid;
                bool canStim = GetCanUseStims();
                // Only offer surgery when the same rule that keeps it going (checkContinueSurgery) passes, or it starts and
                // is cancelled at once.
                bool canSurgery = Bot.Medical.Surgery.CheckAreaClearForSurgery();
                if (!canFirstAid && !canStim && !canSurgery)
                {
                    return false;
                }
                foreach (var (choice, score) in SAIN.SAINComponent.Classes.Tactics.HealUtility.Rank(Bot, canFirstAid, canStim, canSurgery))
                {
                    if (score < 0f)
                    {
                        continue;
                    }
                    switch (choice)
                    {
                        case SAIN.SAINComponent.Classes.Tactics.HealUtility.EChoice.Wait:
                            return false;
                        case SAIN.SAINComponent.Classes.Tactics.HealUtility.EChoice.Stim:
                            Decision = ESelfActionType.Stims;
                            return true;
                        case SAIN.SAINComponent.Classes.Tactics.HealUtility.EChoice.FirstAid:
                            Decision = ESelfActionType.FirstAid;
                            return true;
                        case SAIN.SAINComponent.Classes.Tactics.HealUtility.EChoice.Surgery:
                            Decision = ESelfActionType.Surgery;
                            return true;
                    }
                }
                return false;
            }
            if (startUseStims())
            {
                Decision = ESelfActionType.Stims;
                return true;
            }
            if (startFirstAid())
            {
                Decision = ESelfActionType.FirstAid;
                return true;
            }
            //if (Bot.Medical.TryUseMedItem())
            //{
            //    Decision = ESelfActionType.FirstAid;
            //    return true;
            //}
            if (Bot.Medical.Surgery.CheckAreaClearForSurgery())
            {
                Decision = ESelfActionType.Surgery;
                return true;
            }
        }
        return false;
    }

    private float _nextCheckHealTime;

    private bool CheckContinueSelfAction(out ESelfActionType Decision, Enemy enemy)
    {
        Decision = ESelfActionType.None;
        switch (CurrentSelfAction)
        {
            case ESelfActionType.FirstAid:
                return checkContinueFirstAid(_timeSinceChangeDecision, out Decision, enemy);

            case ESelfActionType.Reload:
                if (checkContinueReload(_timeSinceChangeDecision, enemy))
                {
                    Decision = ESelfActionType.Reload;
                    //BotOwner.ShootData.BlockFor(0.05f);
                    return true;
                }
                return false;

            case ESelfActionType.Surgery:
                return checkContinueSurgery(out Decision);

            case ESelfActionType.Stims:
                return checkContinueStims(_timeSinceChangeDecision, out Decision);

            default:
                // zzap (from liquidwarp/SPT-SAIN f2c4db5e, MIT): a surgery started outside SAIN (EFT's own heal node before the
                // fight) is still SAIN's to keep or cancel once it fights - it used to run on untouched. EFT's ShallStartUse
                // refuses while the kit is in use, so no second surgery starts.
                if (BotOwner.Medecine?.SurgicalKit?.Using == true)
                {
                    return checkContinueSurgery(out Decision);
                }
                Decision = ESelfActionType.None;
                return false;
        }
    }

    private bool checkContinueReload(float timeSinceChange, Enemy enemy)
    {
        BotComponent bot = Bot;
        if (bot.Decision.CurrentSelfDecision != ESelfActionType.Reload)
        {
            return false;
        }

        if (timeSinceChange < 0.5f)
        {
            return true;
        }

        BotWeaponManager weaponManager = bot.BotOwner.WeaponManager;
        if (weaponManager == null)
        {
            return false;
        }

        BotReload reload = weaponManager.Reload;
        if (reload == null)
        {
            return false;
        }

        bool reloading = reload.Reloading;
        if (!reloading)
        {
            return false;
        }

        Weapon currentWeapon = weaponManager.CurrentWeapon;
        if (currentWeapon == null)
        {
            return false;
        }

        reload.CheckReloadLongTime();
        if (!reload.Reloading)
        {
            return false;
        }

        // zzap (SAIN rc3 54c05ae2): a gun loaded round by round needs longer than the 8 s below - the bot went on fighting with its hands
        // still busy. It keeps the reload (and its cover) to the end, and breaks it off to shoot back.
        if (Il2.Is<Player.FirearmController>(Player.HandsController, out var firearm) && CombatReload.LoadsOneAtATime(firearm))
        {
            if (enemy != null && CombatReload.NeedToDefend(enemy.IsVisible, enemy.CanShoot, Bot.Medical.TimeSinceShot))
            {
                Bot.SelfActions.BotCancelReload();
            }
            return true;
        }
        return timeSinceChange <= 8f;
    }

    private bool checkContinueSurgery(out ESelfActionType Decision)
    {
        if (BotOwner?.Medecine == null)
        {
            Decision = ESelfActionType.None;
            return false;
        }
        var medical = Bot.Medical;
        medical.Surgery.CheckAreaClearForSurgery();
        if (medical.Surgery.AreaClearForSurgery && !checkDecisionTooLong())
        {
            Decision = ESelfActionType.Surgery;
            return true;
        }
        Bot.Medical.TryCancelHeal();
        Decision = ESelfActionType.None;
        return false;
    }

    private bool checkContinueFirstAid(float timeSinceChange, out ESelfActionType Decision, Enemy enemy)
    {
        if (BotOwner?.Medecine == null)
        {
            Decision = ESelfActionType.None;
            return false;
        }
        // zzap Rebuild (SAIN rc2 44743551): was a flat 6 s from the decision, which walked the bot out in the middle of a use or with
        // wounds left, only to come back for the next one seconds later.
        if (FirstAidDone(timeSinceChange))
        {
            Bot.Medical.TryCancelHeal();
            Decision = ESelfActionType.None;
            //TryFixBusyHands();
            return false;
        }
        // zzap: stop patching up when an enemy shows up within 40m or we get hit - a started first aid used to run on for up
        // to 6s regardless (sim 4: a bot healing with the player 9m away in plain sight).
        if (Bot.Medical.TimeSinceShot < 0.3f || EnemyInSightWithin(40f))
        {
            Bot.Medical.TryCancelHeal();
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("heal.cancel.threat");
            Decision = ESelfActionType.None;
            return false;
        }
        // zzap (user 2026-10-20: "they keep healing with footsteps right next to them"): an enemy's steps heard within 15 m in
        // the last 1.5 s, half a second into the heal (not the steps that were already priced in when it started).
        if (timeSinceChange > 0.5f && StepsHeardWithin(15f, 1.5f))
        {
            Bot.Medical.TryCancelHeal();
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("heal.cancel.footsteps");
            // no start -> cancel -> start loop while he walks around out there (P8): next heal check in 4 s
            _nextCheckHealTime = Time.time + 4f;
            Decision = ESelfActionType.None;
            return false;
        }
        Decision = ESelfActionType.FirstAid;
        return true;
    }

    private const float AID_START_LIMIT = 6f;
    private const float AID_USE_LIMIT = 30f;

    // The game waits five seconds between two uses
    private const float AID_PAUSE_LIMIT = 8f;
    private const float AID_CHAIN_LIMIT = 60f;

    private float _aidDecisionTime = -1f;
    private float _aidUseStart = -1f;
    private float _lastAidUse = -1f;

    private bool FirstAidDone(float timeSinceChange)
    {
        float now = Time.time;
        if (_aidDecisionTime != Bot.Decision.ChangeDecisionTime)
        {
            _aidDecisionTime = Bot.Decision.ChangeDecisionTime;
            _aidUseStart = _lastAidUse = -1f;
        }
        if (BotOwner.Medecine.Using)
        {
            if (_aidUseStart < 0f)
            {
                _aidUseStart = now;
            }
            _lastAidUse = now;
            return now - _aidUseStart > AID_USE_LIMIT;
        }
        _aidUseStart = -1f;
        if (_lastAidUse < 0f)
        {
            return timeSinceChange > AID_START_LIMIT;
        }
        bool more = BotOwner.Medecine.FirstAid?.Have2Do == true && now - _lastAidUse < AID_PAUSE_LIMIT && timeSinceChange < AID_CHAIN_LIMIT;
        if (more && !_aidChainCounted)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("heal.nextPart");
        }
        _aidChainCounted = more;
        return !more;
    }

    private bool _aidChainCounted;

    private bool StepsHeardWithin(float meters, float seconds)
    {
        foreach (Enemy e in Bot.EnemyController.KnownEnemies)
        {
            if (e != null && SAIN.SAINComponent.Classes.Tactics.HealUtility.HeardSteps(Bot, e, seconds, meters))
            {
                return true;
            }
        }
        return false;
    }

    private bool EnemyInSightWithin(float dist)
    {
        foreach (Enemy e in Bot.EnemyController.KnownEnemies)
        {
            if (e != null && e.IsVisible && e.RealDistance < dist)
            {
                return true;
            }
        }
        return false;
    }

    private bool checkContinueStims(float timeSinceChange, out ESelfActionType Decision)
    {
        if (BotOwner?.Medecine == null)
        {
            Decision = ESelfActionType.None;
            return false;
        }
        if (timeSinceChange > 3f)
        {
            Bot.Medical.TryCancelHeal();
            //TryFixBusyHands();
            Decision = ESelfActionType.None;
            return false;
        }
        Decision = ESelfActionType.Stims;
        return true;
    }

    private float _timeSinceChangeDecision
    {
        get { return Time.time - Bot.Decision.ChangeDecisionTime; }
    }

    private bool checkDecisionTooLong()
    {
        return Time.time - Bot.Decision.ChangeDecisionTime > 60f;
    }

    public bool GetCanUseStims()
    {
        var stims = BotOwner.Medecine?.Stimulators;
        return stims?.HaveSmt == true && Time.time - stims.LastEndUseTime > 3f && stims?.CanUseNow() == true;
    }

    public bool CanUseFirstAid
    {
        get { return BotOwner.Medecine?.FirstAid?.ShallStartUse() == true; }
    }

    private bool startUseStims()
    {
        if (!GetCanUseStims())
        {
            return false;
        }
        if (!Bot.Memory.Health.Dying && !Bot.Memory.Health.BadlyInjured)
        {
            return false;
        }
        if (Bot.EnemyController.AtPeace)
        {
            return true;
        }
        if (Bot.Decision.RunningToCover)
        {
            return true;
        }
        foreach (Enemy enemy in Bot.EnemyController.KnownEnemies)
        {
            if (!ShallUseStimsCheckEnemy(enemy))
            {
                return false;
            }
        }

        return true;
    }

    private bool startFirstAid()
    {
        if (Bot.Medical.TimeSinceShot < 0.66f)
        {
            return false;
        }
        if (!CanUseFirstAid)
        {
            return false;
        }
        foreach (Enemy enemy in Bot.EnemyController.KnownEnemies)
        {
            if (!ShallFirstAidCheckEnemy(enemy))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ShallUseStimsCheckEnemy(Enemy enemy)
    {
        if (enemy == null)
        {
            return true;
        }
        if (!enemy.Seen && !enemy.Heard)
        {
            return true;
        }
        if (enemy.InLineOfSight)
        {
            return false;
        }

        float timeSinceLastKnownUpdated = enemy.TimeSinceLastKnownUpdated;
        if (!enemy.Seen && timeSinceLastKnownUpdated > 3f)
        {
            return true;
        }

        return enemy.EPathDistance switch
        {
            EPathDistance.VeryClose => timeSinceLastKnownUpdated > 6f,
            EPathDistance.Close => timeSinceLastKnownUpdated > 3f,
            EPathDistance.Mid => enemy.TimeSinceSeen > 2f,
            EPathDistance.Far => true,
            EPathDistance.VeryFar => true,
            _ => false,
        };
    }

    private bool ShallFirstAidCheckEnemy(Enemy enemy)
    {
        if (enemy == null || !enemy.CheckValid())
        {
            return true;
        }
        if (!enemy.Seen && !enemy.Heard)
        {
            return true;
        }
        if (enemy.InLineOfSight)
        {
            return false;
        }
        float timeSinceLastKnownUpdated = enemy.TimeSinceLastKnownUpdated;
        ETagStatus healthStatus = Bot.Memory.Health.HealthStatus;
        if (healthStatus != ETagStatus.BadlyInjured && healthStatus != ETagStatus.Dying && !enemy.Seen && timeSinceLastKnownUpdated > 8f)
        {
            return true;
        }

        return healthStatus switch
        {
            ETagStatus.Injured => enemy.EPathDistance switch
            {
                EPathDistance.VeryClose => timeSinceLastKnownUpdated > 20f && (!enemy.Seen || enemy.TimeSinceSeen > 20f),
                EPathDistance.Close => timeSinceLastKnownUpdated > 15f && (!enemy.Seen || enemy.TimeSinceSeen > 15f),
                EPathDistance.Mid => enemy.TimeSinceSeen > 8f && (!enemy.Seen || enemy.TimeSinceSeen > 8f),
                EPathDistance.Far => enemy.TimeSinceSeen > 5f && (!enemy.Seen || enemy.TimeSinceSeen > 5f),
                EPathDistance.VeryFar => enemy.TimeSinceSeen > 3f && (!enemy.Seen || enemy.TimeSinceSeen > 3f),
                _ => false,
            },
            ETagStatus.BadlyInjured => enemy.EPathDistance switch
            {
                EPathDistance.VeryClose => timeSinceLastKnownUpdated > 18 && (!enemy.Seen || enemy.TimeSinceSeen > 18),
                EPathDistance.Close => timeSinceLastKnownUpdated > 12 && (!enemy.Seen || enemy.TimeSinceSeen > 12),
                EPathDistance.Mid => timeSinceLastKnownUpdated > 6 && (!enemy.Seen || enemy.TimeSinceSeen > 6),
                EPathDistance.Far => timeSinceLastKnownUpdated > 4 && (!enemy.Seen || enemy.TimeSinceSeen > 4),
                EPathDistance.VeryFar => timeSinceLastKnownUpdated > 2 && (!enemy.Seen || enemy.TimeSinceSeen > 2),
                _ => false,
            },
            ETagStatus.Dying => enemy.EPathDistance switch
            {
                EPathDistance.VeryClose => timeSinceLastKnownUpdated > 15 && (!enemy.Seen || enemy.TimeSinceSeen > 15),
                EPathDistance.Close => timeSinceLastKnownUpdated > 10 && (!enemy.Seen || enemy.TimeSinceSeen > 10),
                EPathDistance.Mid => timeSinceLastKnownUpdated > 4 && (!enemy.Seen || enemy.TimeSinceSeen > 4),
                EPathDistance.Far => timeSinceLastKnownUpdated > 3 && (!enemy.Seen || enemy.TimeSinceSeen > 3),
                EPathDistance.VeryFar => timeSinceLastKnownUpdated > 2 && (!enemy.Seen || enemy.TimeSinceSeen > 2),
                _ => false,
            },
            _ => false,
        };
    }

    private static bool CheckReloadByAmmoRemaining(Enemy enemy, float ammoRatio)
    {
        const float RELOAD_AMMORATIO_UPPER = 0.66f;
        //const float RELOAD_AMMORATIO_UPPER_TimeSinceSeen = 15f;
        //const float RELOAD_AMMORATIO_UPPER_DIST_ENEMY_VeryClose = 90f;
        //const float RELOAD_AMMORATIO_UPPER_DIST_ENEMY_Close = 12f;
        //const float RELOAD_AMMORATIO_UPPER_DIST_ENEMY_Mid = 6f;
        const float RELOAD_AMMORATIO_UPPER_DIST_ENEMY_Far = 3f;
        const float RELOAD_AMMORATIO_UPPER_DIST_ENEMY_VeryFar = 3f;

        const float RELOAD_AMMORATIO_MID = 0.5f;
        //const float RELOAD_AMMORATIO_MID_TimeSinceSeen = 20f;
        //const float RELOAD_AMMORATIO_MID_DIST_ENEMY_VeryClose = 60;
        //const float RELOAD_AMMORATIO_MID_DIST_ENEMY_Close = 8f;
        const float RELOAD_AMMORATIO_MID_DIST_ENEMY_Mid = 4f;
        const float RELOAD_AMMORATIO_MID_DIST_ENEMY_Far = 2f;
        const float RELOAD_AMMORATIO_MID_DIST_ENEMY_VeryFar = 2f;

        const float RELOAD_AMMORATIO_LOW = 0.25f;
        //const float RELOAD_AMMORATIO_LOW_TimeSinceSeen = 4f;
        //const float RELOAD_AMMORATIO_LOW_DIST_ENEMY_VeryClose = 2f;
        const float RELOAD_AMMORATIO_LOW_DIST_ENEMY_Close = 2f;
        const float RELOAD_AMMORATIO_LOW_DIST_ENEMY_Mid = 1f;
        const float RELOAD_AMMORATIO_LOW_DIST_ENEMY_Far = 1f;
        const float RELOAD_AMMORATIO_LOW_DIST_ENEMY_VeryFar = 1f;

        const float RELOAD_AMMORATIO_MINIMUM_TIMESINCESEEN = 2f;

        if (enemy.Seen && enemy.TimeSinceSeen < 2f)
        {
            return false;
        }

        float timeSinceSeen = enemy.TimeSinceSeen;

        EPathDistance distance = enemy.EPathDistance;

        if (ammoRatio > RELOAD_AMMORATIO_UPPER)
        {
            switch (distance)
            {
                case EPathDistance.VeryClose:
                    return false;

                case EPathDistance.Close:
                    return false;

                case EPathDistance.Mid:
                    return false;

                case EPathDistance.Far:
                    if (timeSinceSeen > RELOAD_AMMORATIO_UPPER_DIST_ENEMY_Far)
                    {
                        return true;
                    }

                    break;

                case EPathDistance.VeryFar:
                    if (timeSinceSeen > RELOAD_AMMORATIO_UPPER_DIST_ENEMY_VeryFar)
                    {
                        return true;
                    }

                    break;
            }
            return false;
        }
        if (ammoRatio > RELOAD_AMMORATIO_MID)
        {
            return distance switch
            {
                EPathDistance.VeryClose => false,
                EPathDistance.Close => false,
                EPathDistance.Mid => timeSinceSeen > RELOAD_AMMORATIO_MID_DIST_ENEMY_Mid,
                EPathDistance.Far => timeSinceSeen > RELOAD_AMMORATIO_MID_DIST_ENEMY_Far,
                EPathDistance.VeryFar => timeSinceSeen > RELOAD_AMMORATIO_MID_DIST_ENEMY_VeryFar,
                _ => false,
            };
        }

        if (!enemy.Seen && !enemy.Status.ShotAtMe && !enemy.Status.ShotMe)
        {
            return true;
        }

        if (ammoRatio > RELOAD_AMMORATIO_LOW)
        {
            switch (distance)
            {
                case EPathDistance.VeryClose:
                    return false;

                case EPathDistance.Close:
                    if (timeSinceSeen > RELOAD_AMMORATIO_LOW_DIST_ENEMY_Close)
                    {
                        return true;
                    }

                    break;

                case EPathDistance.Mid:
                    if (timeSinceSeen > RELOAD_AMMORATIO_LOW_DIST_ENEMY_Mid)
                    {
                        return true;
                    }

                    break;

                case EPathDistance.Far:
                    if (timeSinceSeen > RELOAD_AMMORATIO_LOW_DIST_ENEMY_Far)
                    {
                        return true;
                    }

                    break;

                case EPathDistance.VeryFar:
                    if (timeSinceSeen > RELOAD_AMMORATIO_LOW_DIST_ENEMY_VeryFar)
                    {
                        return true;
                    }

                    break;
            }
            return false;
        }

        if (timeSinceSeen > RELOAD_AMMORATIO_MINIMUM_TIMESINCESEEN)
        {
            return true;
        }
        return false;
    }

    public bool LowOnAmmo(float ratio = 0.3f)
    {
        return AmmoRatio < ratio;
    }

    public float AmmoRatio
    {
        get
        {
            if (_nextGetRatioTime < Time.time)
            {
                _nextGetRatioTime = Time.time + 0.025f;
                _ammoRatio = getAmmoRatio(BotOwner.WeaponManager?.Reload);
            }
            return _ammoRatio;
        }
    }

    private float getAmmoRatio(BotReload reload)
    {
        float ratio = _ammoRatio;
        try
        {
            if (reload != null)
            {
                int currentAmmo = reload.BulletCount;
                int maxAmmo = reload.MaxBulletCount;
                // The game reports a capacity of 0 when no firearm is in the hands
                ratio = maxAmmo > 0 ? (float)currentAmmo / maxAmmo : 0f;
            }
        }
        catch
        {
            // I HATE THIS STUPID BUG
        }
        return ratio;
    }

    private float _ammoRatio;
    private float _nextGetRatioTime;
}
