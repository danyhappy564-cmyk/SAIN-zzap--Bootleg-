using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SAIN.Extensions;
using SAIN.Models.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Generic.Fixes;

internal class RunToEnemyUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMeleeWeaponData), nameof(BotMeleeWeaponData.RunToEnemyUpdate));
    }

    [PatchPrefix]
    public static bool Patch(BotMeleeWeaponData __instance)
    {
        bool hasSain = SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out BotComponent bot);
        if (hasSain && bot.SAINLayersActive)
        {
            Enemy enemy = bot.GoalEnemy;
            if (enemy == null)
            {
                return false;
            }
            __instance.ShallEndRun = false;
            if (!__instance._owner.WeaponManager.IsMelee)
            {
                if (!__instance._owner.WeaponManager.Selector.CanChangeToMeleeWeapons)
                {
                    __instance.ShallEndRun = true;
                    return false;
                }
                __instance._owner.WeaponManager.Selector.ChangeToMelee();
            }
            if (__instance._owner.BotLay.IsLay)
            {
                __instance._owner.BotLay.GetUp(false);
            }
            bot.Mover.SetTargetPose(1f);
            EnemyInfo goalEnemy = enemy.EnemyInfo;
            bool flag;
            if (flag = (goalEnemy.Distance < __instance.DIST_TO_HIT))
            {
                bot.Steering.LookToPoint(goalEnemy.GetBodyPartPosition());
                if (goalEnemy.Person.AIData.Player.MovementContext.IsInPronePose)
                {
                    bot.Mover.SetTargetPose(0f);
                }
            }
            else
            {
                bot.Steering.LookToMovingDirection(true);
            }

            if (__instance.Running && goalEnemy.Distance > __instance.DIST_TO_STOP_SPRINT)
            {
                bot.Mover.ActivePath?.RequestStartSprint(ESprintUrgency.High, "melee");
            }
            if (__instance._nextTryHitTime < Time.time)
            {
                __instance.ResetHitTime((flag && __instance.TryHit(goalEnemy)) ? 10f : __instance.TRY_HIT_PERIOD_FALSE);
            }
            if (bot.Mover.Running)
            {
                if (__instance._runPathCheck < Time.time)
                {
                    float num;
                    if (__instance._useZigZag)
                    {
                        num = (
                            (goalEnemy.Distance > __instance.FAR_DIST)
                                ? __instance.farRecalc
                                : ((goalEnemy.Distance > __instance.MID_DIST) ? __instance.midRecalcZZ : __instance.closeRecalcZZ)
                        );
                    }
                    else
                    {
                        num =
                            (goalEnemy.Distance > __instance.FAR_DIST)
                                ? __instance.farRecalc
                                : ((goalEnemy.Distance > __instance.MID_DIST) ? __instance.midRecalc : __instance.closeRecalc);
                    }
                    __instance._runPathCheck = Time.time + num;
                    if (!__instance.CanRunToEnemyToHit(goalEnemy, out var way))
                    {
                        __instance.ShallEndRun = true;
                        return false;
                    }
                    if (goalEnemy.Distance < __instance._owner.Settings.FileSettings.Shoot.MELEE_STOP_MOVE_DISTANCE)
                    {
                        bot.Mover.ActivePath.Cancel(0.1f);
                    }
                    else
                    {
                        bot.Mover.RunToPoint(goalEnemy.CurrPosition, true, -1, ESprintUrgency.High, true);
                    }
                }
            }
            else
            {
                if (!__instance.CanRunToEnemyToHit(goalEnemy, out var way2))
                {
                    __instance.ShallEndRun = true;
                    return false;
                }
                if (goalEnemy.Distance < __instance._owner.Settings.FileSettings.Shoot.MELEE_STOP_MOVE_DISTANCE)
                {
                    bot.Mover.ActivePath?.Cancel(0.1f);
                }
                else
                {
                    bot.Mover.RunToPoint(goalEnemy.CurrPosition, true, -1, ESprintUrgency.High, true);
                }
            }
            return false;
        }
        // zzap (2026-11-07): a bot SAIN doesn't run (zombies, vanilla types) has no component and keeps EFT's own melee.
        // Skipping it left zombies standing next to the player without swinging. Same regression as dada1728, lost in 45b4e9b0.
        return !hasSain;
    }
}

internal class EnableVaultPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.InitVaultingComponent));
    }

    [PatchPrefix]
    public static void Patch(Player __instance, ref bool aiControlled)
    {
        if (__instance.UsedSimplifiedSkeleton)
        {
            return;
        }

        aiControlled = false;
    }
}

/// <summary>
/// zzap 2026-12-27: the game reads the inserted magazine without checking that there is one. A quick reload drops it, so a bot
/// whose fight ended in the middle of one went back to patrol with an empty magazine well, and PatrolAssaultLayer threw every
/// frame until the next fight: the bot stood still and never reloaded (Customs, Reshala guard, 336 times in 5 s). Any size
/// above zero makes the game see a gun that needs a reload.
/// </summary>
internal class NoMagazineSizePatch : ModulePatch
{
    private const int AssumedSize = 30;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertyGetter(typeof(BotReload), nameof(BotReload.MaxBulletCount));
    }

    [PatchPrefix]
    public static bool Patch(BotReload __instance, ref int __result)
    {
        var weapon = __instance.ShootController?.Item;
        if (weapon == null || weapon.ReloadMode == EFT.InventoryLogic.Weapon.EReloadMode.OnlyBarrel || weapon.GetCurrentMagazine() != null)
        {
            return true;
        }
        __result = AssumedSize;
        return false;
    }
}

internal class FightShallReloadFixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotReload), nameof(BotReload.FightShallReload));
    }

    [PatchPrefix]
    public static bool Patch(BotReload __instance, ref bool __result)
    {
        if (SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            __result = true;
            return false;
        }
        return true;
    }
}

//Todo: Still necessary?
internal class FixItemTakerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotItemTaker), nameof(BotItemTaker.OnThrowItem));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotItemTaker __instance)
    {
        return __instance._owner.IsBotNotNullOrDead();
    }
}

//Todo: Still necessary?
internal class FixItemTakerPatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotItemTaker), nameof(BotItemTaker.RefreshClosestItems));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotItemTaker __instance)
    {
        return __instance._owner.IsBotNotNullOrDead();
    }
}

internal class RotateClampPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.Rotate));
    }

    [PatchPrefix]
    public static void PatchPrefix(Player __instance, ref bool ignoreClamp)
    {
        if (__instance?.IsAI == true && __instance.IsSprintEnabled && SAINEnableClass.IsBotInCombat(__instance))
        {
            ignoreClamp = true;
        }
    }
}

internal class BotGroupAddEnemyPatch : ModulePatch
{
#if SPT5
    // EFT 1.3.5: a group's enemies are added by BotGroupHostility.AddEnemyAction(player, info). IL2CPP Harmony needs the
    // original argument name, so the prefix takes "player" there.
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotGroupHostility), nameof(BotGroupHostility.AddEnemyAction));
    }

    [PatchPrefix]
    public static bool PatchPrefix(IPlayer player)
    {
        return !(player == null || player.IsAI && player.AIData?.BotOwner?.GetPlayer == null);
    }
#else
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddEnemy));
    }

    [PatchPrefix]
    public static bool PatchPrefix(IPlayer person)
    {
        if (person == null || person.IsAI && person.AIData?.BotOwner?.GetPlayer == null)
        {
            return false;
        }

        return true;
    }
#endif
}

/// <summary>
/// zzap (from liquidwarp/SPT-SAIN 2a71aa87 + 9197fca6, MIT): EFT only tells a bot group about a new bot once that group has an
/// active member. A group whose first bot is spawned but not active yet never got bots that spawned in between as enemies, and
/// a new group's first bot did not get the bots already in the raid. When a bot activates, it is added (if hostile) to those
/// waiting groups, and the first bot of a new group adds the bots already alive. Humans are handled by EFT at group creation.
/// SPT 5.0: off - EFT 1.3.5 rebuilt group hostility (BotGroupHostility + rule service; _isFirstMemberAdded and
/// _recheckPersonsAfterInit are gone). Checked in game 2026-12-23: every squad, late ones too, holds every other bot (as enemy
/// or neutral), so the gap is gone. PMCs ignored each other for another reason: ServerHostilityPatch below.
/// </summary>
#if !SPT5
internal class GroupHostilityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.PreActivate));
    }

    [PatchPostfix]
    public static void PatchPostfix(BotOwner __instance)
    {
        BotsGroup ownGroup = __instance?.BotsGroup;
        if (ownGroup == null)
        {
            return;
        }
        try
        {
            AddToInactiveGroups(__instance, ownGroup);
            if (ownGroup._initialBot == __instance)
            {
                AddExistingBots(__instance, ownGroup);
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] could not check {__instance.Profile?.Info?.Nickname}: {exception}");
        }
    }

    private static void AddToInactiveGroups(BotOwner bot, BotsGroup ownGroup)
    {
        foreach (BotZoneGroups zoneGroups in bot.BotsController.Groups().Values)
        {
            foreach (BotsGroup group in zoneGroups._bossGroup)
            {
                CheckInactiveGroup(group, ownGroup, bot);
            }
            foreach (BotsGroup group in zoneGroups.data.Values)
            {
                CheckInactiveGroup(group, ownGroup, bot);
            }
            List<BotsGroup> noConnectionGroups = zoneGroups._noConnectionGroups;
            for (int i = 0; i < noConnectionGroups.Count; i++)
            {
                CheckInactiveGroup(noConnectionGroups[i], ownGroup, bot);
            }
        }
    }

    private static void CheckInactiveGroup(BotsGroup group, BotsGroup ownGroup, BotOwner bot)
    {
        // Groups that had an active member got the bot from the game, or have all died
        if (group == null || group == ownGroup || group._isFirstMemberAdded)
        {
            return;
        }
        // The group's first bot never finished spawning
        if (group._initialBot == null || group._initialBot.BotsGroup == null)
        {
            return;
        }
        TryAddEnemy(group, bot);
    }

    private static void AddExistingBots(BotOwner bot, BotsGroup ownGroup)
    {
        List<Player> players = Singleton<EFT.GameWorld>.Instance?.AllAlivePlayersList;
        if (players == null)
        {
            return;
        }
        for (int i = 0; i < players.Count; i++)
        {
            Player player = players[i];
            if (player == null || !player.IsAI || player.AIData == null)
            {
                continue;
            }
            BotOwner other = player.AIData.BotOwner;
            // A bot without a group yet checks this one itself once it gets its own
            if (other == null || other == bot || other.BotsGroup == null || other.BotsGroup == ownGroup)
            {
                continue;
            }
            TryAddEnemy(ownGroup, other);
        }
    }

    private static void TryAddEnemy(BotsGroup group, BotOwner bot)
    {
        Player player = bot.GetPlayer;
        if (player == null)
        {
            return;
        }
        string profileId = bot.ProfileId;
        // Enemies a group gets before its first member activates wait in the recheck list
        if (Contains(group._recheckPersonsAfterInit, profileId) || Contains(group.Enemies, profileId) || Contains(group.Allies, profileId))
        {
            return;
        }
        try
        {
            if (group.IsPlayerEnemy(player))
            {
                group.AddEnemy(player, EBotEnemyCause.initial);
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] could not check {bot.Profile?.Info?.Nickname} against group {group.Id}: {exception}");
        }
    }

    private static bool Contains(Dictionary<IPlayer, BotGroupEnemyInfo> players, string profileId)
    {
        foreach (KeyValuePair<IPlayer, BotGroupEnemyInfo> entry in players)
        {
            if (entry.Key != null && entry.Key.ProfileId == profileId)
            {
                return true;
            }
        }
        return false;
    }

    private static bool Contains(List<IPlayer> players, string profileId)
    {
        for (int i = 0; i < players.Count; i++)
        {
            if (players[i] != null && players[i].ProfileId == profileId)
            {
                return true;
            }
        }
        return false;
    }
}
#endif

internal class BotMemoryAddEnemyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // EFT 1.3.5: BotMemory.AddEnemy -> AddEnemyInfo(IPlayer enemy, BotGroupEnemyInfo groupInfo, bool onActivation)
        return AccessTools.Method(typeof(BotMemory), nameof(BotMemory.AddEnemyInfo));
#else
        return AccessTools.Method(typeof(BotMemory), nameof(BotMemory.AddEnemy));
#endif
    }

    [PatchPrefix]
    public static bool PatchPrefix(IPlayer enemy)
    {
        if (enemy == null || enemy.IsAI && enemy.AIData?.BotOwner?.GetPlayer == null)
        {
            return false;
        }

        return true;
    }
}

public class StopSetToNavMeshPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.SetPosition));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        if (SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            __instance.PositionOnWayInner = __instance._owner.Position;
            __instance._owner.Mover.LocalAvoidance.DropOffset();
            return false;
        }
        return true;
    }
}

public class StopSetToNavMeshPatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMoverImpostor), nameof(BotMoverImpostor.OnMotionApplied));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMoverImpostor __instance)
    {
        if (SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return false;
        }
        return true;
    }
}

#if SPT5
/// <summary>
/// zzap 2026-12-23: EFT 1.3.5 builds the raid from the map data the menu got at login, not from the server's answer to the raid
/// start. SPT writes its bot hostility (pmc.json: USEC against BEAR 100%, own side 85%) only into that answer, so squads used
/// BSG's raw table instead (25% against the other side, never the own side) and most PMC squads ignored each other.
/// SPT 4.1 swapped the map data itself (MatchStartServerLocationPatch), its successor does not. The hostility table is taken
/// over right before the raid is created. A SimLab raid also takes the waves and bot caps the server set for it.
/// </summary>
internal class ServerHostilityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(LocalGame), nameof(LocalGame.Create));
    }

    [PatchPrefix]
    public static void PatchPrefix(JsonType.LocationSettings.Location location, LocalRaidSettings raidSettings)
    {
        SquadHostility.PmcSquads.Release();
        try
        {
            var answer = raidSettings?.selectedLocation;
            if (location == null || answer == null || answer.Pointer == location.Pointer)
            {
                return;
            }
            var table = answer.BotLocationModifier?.AdditionalHostilitySettings;
            if (table != null && table.Length > 0 && location.BotLocationModifier != null)
            {
                location.BotLocationModifier.AdditionalHostilitySettings = table;
                Logger.LogInfo($"[Hostility] {location.Id}: bot hostility taken from the server's raid answer ({table.Length} roles)");
            }
            if (SimLab.SimLab.Active)
            {
                location.waves = answer.waves ?? location.waves;
                location.BossLocationSpawn = answer.BossLocationSpawn ?? location.BossLocationSpawn;
                location.MinMaxBots = answer.MinMaxBots ?? location.MinMaxBots;
                location.BotMax = answer.BotMax;
                location.MaxBotPerZone = answer.MaxBotPerZone;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] the server's bot hostility could not be used: {exception}");
        }
    }
}
#endif
