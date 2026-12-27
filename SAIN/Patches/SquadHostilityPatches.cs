#if SPT5
using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SAIN.Helpers;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;

namespace SAIN.Patches.SquadHostility;

/// <summary>
/// zzap 2026-12-25: PMCs of one spawn wave stay friends. EFT 1.3.5 only skips bots that are already in the group's member list when
/// it decides who is an enemy, and a bot gets on that list once it is active. A squadmate that comes in later than his leader was
/// judged like any other PMC of the same side (85% enemy in the server's table) and stayed an enemy after joining: seen in game on
/// the zombie Factory, where one was shot by his own squad 1.1 s after he joined.
/// Which waves belong to which group is noted here; the game's own choice of group is left alone.
/// </summary>
internal static class PmcSquads
{
    private sealed class Entry
    {
        public WildSpawnType Side;
        public BotsGroup Hold;
        public readonly Dictionary<IntPtr, ShallBeGroupParams> Waves = [];
    }

    // Keyed by native pointers. The entries hold the wrappers, so a pointer cannot be reused while it is in here.
    private static readonly Dictionary<IntPtr, Entry> _groups = [];
    private static readonly HashSet<int> _logged = [];

    /// <summary>Raid end and raid start: let go of the last raid.</summary>
    internal static void Release()
    {
        _groups.Clear();
        _logged.Clear();
    }

    internal static WildSpawnType? PmcRole(BotOwner bot)
    {
        WildSpawnType? role = bot?.Profile?.Info?.Settings?.Role;
        return role is WildSpawnType.pmcUSEC or WildSpawnType.pmcBEAR ? role : null;
    }

    internal static void Note(BotOwner bot, BotsGroup group)
    {
        WildSpawnType? role = PmcRole(bot);
        ShallBeGroupParams wave = bot?.SpawnProfileData?.SpawnParams?.ShallBeGroup;
        BotGroupInnerHostilityData data = group?.BotGroupHostility?.InnerHostilityData;
        if (role == null || wave == null || !wave.Group || data == null)
        {
            return;
        }
        if (!_groups.TryGetValue(data.Pointer, out Entry entry))
        {
            _groups[data.Pointer] = entry = new Entry { Side = role.Value, Hold = group };
        }
        if (entry.Side == role.Value)
        {
            entry.Waves[wave.Pointer] = wave;
        }
    }

    internal static bool IsMate(BotGroupInnerHostilityData data, BotOwner bot)
    {
        if (data == null || bot == null || _groups.Count == 0 || !_groups.TryGetValue(data.Pointer, out Entry entry))
        {
            return false;
        }
        ShallBeGroupParams wave = bot.SpawnProfileData?.SpawnParams?.ShallBeGroup;
        return wave != null && entry.Waves.ContainsKey(wave.Pointer) && PmcRole(bot) == entry.Side && !bot.IsDead;
    }

    internal static void LogOnce(BotOwner bot, string what)
    {
        if (_logged.Add(bot.Id))
        {
            Logger.LogInfo($"[Hostility] {bot.Profile?.Nickname} ({PmcRole(bot)}) {what}");
        }
    }
}

/// <summary>
/// zzap 1.1.3 (SAIN 5.0.0-rc4 by Chazut): the raid data says nothing about USEC / BEAR against cultists, so the two walk past each other,
/// and on Labs only the Scourge side lists raiders and Black Division as enemies, not the other way round. Added once per bot group,
/// after the game has read the map's table. Everything the table does decide (side against side, scavs) keeps its map value.
/// </summary>
internal class CultistScourgeHostilityPatch : ModulePatch
{
    private static bool _noted;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Constructor(
            typeof(BotGroupInnerHostilityData),
            [typeof(IBotsGroup), typeof(BotSettingsComponents), typeof(AdditionalHostilitySettings), typeof(int)]
        );
    }

    [PatchPostfix]
    public static void PatchPostfix(BotGroupInnerHostilityData __instance)
    {
        try
        {
            var settings = GlobalSettingsClass.Instance?.General;
            if (settings == null || __instance == null)
            {
                return;
            }
            switch (__instance.InitialBotRole)
            {
                case WildSpawnType.pmcBEAR or WildSpawnType.pmcUSEC when settings.PmcsFightCultists:
                    Add(__instance, WildSpawnType.sectantPriest, WildSpawnType.sectantWarrior);
                    break;
                case WildSpawnType.sectantPriest or WildSpawnType.sectantWarrior when settings.PmcsFightCultists:
                    Add(__instance, WildSpawnType.pmcBEAR, WildSpawnType.pmcUSEC);
                    break;
                case WildSpawnType.pmcBot or WildSpawnType.pmcBotBlackDiv when settings.RaidersFightScourge && OnLabs():
                    Add(__instance, WildSpawnType.bossScourgeEventLab, WildSpawnType.followerScourgeEventLab);
                    break;
                case WildSpawnType.bossScourgeEventLab or WildSpawnType.followerScourgeEventLab when settings.RaidersFightScourge && OnLabs():
                    Add(__instance, WildSpawnType.pmcBot, WildSpawnType.pmcBotBlackDiv);
                    break;
            }
        }
        catch (Exception exception)
        {
            if (!_noted)
            {
                _noted = true;
                Logger.LogError($"[Hostility] cultist and Scourge rules could not be added: {exception}");
            }
        }
    }

    private static bool OnLabs() =>
        string.Equals(Comfort.Common.Singleton<EFT.GameWorld>.Instance?.LocationId, "laboratory", StringComparison.OrdinalIgnoreCase);

    private static void Add(BotGroupInnerHostilityData group, WildSpawnType first, WildSpawnType second)
    {
        var enemies = group.EnemiesByBackendHostility;
        if (enemies == null)
        {
            return;
        }
        foreach (WildSpawnType role in new[] { first, second })
        {
            enemies.Add(role);
            group.AlwaysFriendsByBackendHostility?.Remove(role);
            group.WarnByBackendHostility?.Remove(role);
            group.ChancedEnemiesByBackendHostility?.Remove(role);
        }
        TacticDiagnostics.Count($"hostility.added.{group.InitialBotRole}");
    }
}

internal class PmcSquadNotePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotSpawner), nameof(BotSpawner.GetGroupAndSetEnemies));
    }

    [PatchPostfix]
    public static void PatchPostfix(BotOwner bot, BotsGroup __result)
    {
        try
        {
            PmcSquads.Note(bot, __result);
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] squad could not be noted: {exception}");
        }
    }
}

/// <summary>
/// The rules are asked in order and the first answer other than Undefined counts. This is the first rule (is the target dead), so
/// answering Ally here ends the question. The registration itself must not be skipped: its caller looks the bot up right after.
/// </summary>
internal class PmcSquadFriendlyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(CheckDeadTargetHostilityRule),
            nameof(CheckDeadTargetHostilityRule.EvaluateHostility),
            [typeof(BotGroupInnerHostilityData), typeof(BotHostilityData)]
        );
    }

    [PatchPostfix]
    public static void PatchPostfix(BotGroupInnerHostilityData __0, BotHostilityData __1, ref BotHostilityStatus __result)
    {
        try
        {
            if (__result != BotHostilityStatus.Undefined)
            {
                return;
            }
            BotOwner bot = (__1?.Player as Il2CppObjectBase)?.TryCast<Player>()?.AIData?.BotOwner;
            if (PmcSquads.IsMate(__0, bot))
            {
                __result = BotHostilityStatus.Ally;
                PmcSquads.LogOnce(bot, "is still on the way to his squad and counts as an ally");
            }
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] squadmate check failed: {exception}");
        }
    }
}

/// <summary>
/// A second wave of the same side can be put into a group that already listed its men as enemies. Once a PMC is a member, take him
/// off the enemy list of his own group. Any other bot SAIN runs (SAIN 5.0.0-rc4 by Chazut) is taken off the list too, but not made
/// an ally for good: the game goes on deciding that itself.
/// </summary>
internal class PmcSquadJoinPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddMember), [typeof(BotOwner), typeof(bool)]);
    }

    [PatchPostfix]
    public static void PatchPostfix(BotsGroup __instance, BotOwner member)
    {
        try
        {
            if (member == null || __instance?.BotGroupHostility == null)
            {
                return;
            }
            if (PmcSquads.PmcRole(member) == null)
            {
                DropStaleEnemy(__instance, member);
                return;
            }
            IPlayer me = member.GetPlayer?.TryCast<IPlayer>();
            if (me == null || !__instance.Enemies.ContainsKey(me))
            {
                return;
            }
            __instance.BotGroupHostility.UpdatePlayerHostilityCollection(me, new HostilityEvaluationResult(BotHostilityStatus.Ally, "SAIN squad"));

            var members = __instance._members;
            for (int i = 0; members != null && i < members.Count; i++)
            {
                BotOwner other = members[i];
                if (other == null || other.Pointer == member.Pointer)
                {
                    continue;
                }
                other.Memory?.DeleteInfoAboutEnemy(me);
                IPlayer otherPlayer = other.GetPlayer?.TryCast<IPlayer>();
                if (otherPlayer != null)
                {
                    member.Memory?.DeleteInfoAboutEnemy(otherPlayer);
                }
            }
            PmcSquads.LogOnce(member, "joined a group that listed him as an enemy, now an ally");
        }
        catch (Exception exception)
        {
            Logger.LogError($"[Hostility] squadmate could not be taken off the enemy list: {exception}");
        }
    }

    private static void DropStaleEnemy(BotsGroup group, BotOwner joining)
    {
        IPlayer me = joining.GetPlayer?.TryCast<IPlayer>();
        var members = group._members;
        if (me == null || members == null || members.Count < 2)
        {
            return;
        }
        // The game may refuse a join, and a group without a SAIN bot is none of our business.
        bool joined = false;
        bool managed = false;
        for (int i = 0; i < members.Count; i++)
        {
            BotOwner other = members[i];
            if (other == null)
            {
                continue;
            }
            joined |= other.Pointer == joining.Pointer;
            managed = managed || !SAINEnableClass.IsSAINDisabledForBot(other);
        }
        if (!joined || !managed)
        {
            return;
        }

        bool dropped = false;
        BotGroupHostility hostility = group.BotGroupHostility;
        if (hostility.Enemies?.ContainsKey(me) == true)
        {
            hostility.RemoveEnemyAction(me);
            hostility.Enemies.Remove(me);
            dropped = true;
        }
        for (int i = 0; i < members.Count; i++)
        {
            BotOwner other = members[i];
            IPlayer otherPlayer = other?.GetPlayer?.TryCast<IPlayer>();
            if (otherPlayer == null || other.Pointer == joining.Pointer)
            {
                continue;
            }
            dropped |= Forget(other, me);
            dropped |= Forget(joining, otherPlayer);
        }
        if (dropped)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("squad.join.staleEnemyDropped");
            PmcSquads.LogOnce(joining, "joined a group that listed him as an enemy, taken off the list");
        }
    }

    private static bool Forget(BotOwner owner, IPlayer player)
    {
        string id = player.ProfileId;
        if (string.IsNullOrEmpty(id) || owner.EnemiesController?.EnemyInfos?.ContainsKey(player) != true)
        {
            return false;
        }
        if (SAINEnableClass.GetSAIN(owner.ProfileId, out var bot))
        {
            bot.EnemyController?.RemoveEnemy(id);
        }
        BotMemory memory = owner.Memory;
        if (memory?.GoalEnemy?.ProfileId == id)
        {
            memory.GoalEnemy = null;
        }
        if (memory?.LastEnemy?.ProfileId == id)
        {
            memory.LastEnemy = null;
        }
        owner.EnemiesController.Remove(player);
        return true;
    }
}
#endif
