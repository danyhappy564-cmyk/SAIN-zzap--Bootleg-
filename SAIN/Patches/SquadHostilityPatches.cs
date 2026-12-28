#if SPT5
using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SAIN.Helpers;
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
/// zzap 1.1.3: lets the relations set on the web page win over a bot's built-in enemy list. The game never reads a table entry's
/// "neutral" list and a failed enemy chance gives no answer either, so it falls back to the bot's own list: scavs and Russian
/// soldiers set to neutral still shot each other. The server puts WildSpawnType.test into the neutral list of the entries the
/// user decided (FactionHostility.Marker), and only those groups are touched. The lists belong to one group each.
/// A percentage is rolled anew for every group: the game uses (group seed + bot seed) % 100, but in 5.0 both seeds are the same for
/// every bot (309 of 309 groups had 86620), so anything above 78% was always an enemy and anything below never was.
/// Groups without a percentage of the user's own keep the game's seed.
/// </summary>
internal class OwnRelationsPatch : ModulePatch
{
    private static readonly System.Random _dice = new();
    private static bool _noted;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Constructor(
            typeof(BotGroupInnerHostilityData),
            [typeof(IBotsGroup), typeof(BotSettingsComponents), typeof(AdditionalHostilitySettings), typeof(int)]
        );
    }

    [PatchPostfix]
    public static void PatchPostfix(BotGroupInnerHostilityData __instance, AdditionalHostilitySettings __2)
    {
        try
        {
            var neutral = __2?.Neutral;
            if (__instance == null || neutral == null)
            {
                return;
            }
            bool own = false;
            for (int i = 0; i < neutral.Length && !own; i++)
            {
                own = neutral[i] == WildSpawnType.test;
            }
            if (!own)
            {
                return;
            }
            for (int i = 0; i < neutral.Length; i++)
            {
                __instance.EnemiesByDefault?.Remove(neutral[i]);
                __instance.WarnByDefault?.Remove(neutral[i]);
            }
            var chances = __2.ChancedEnemies;
            bool roll = false;
            for (int i = 0; chances != null && i < chances.Length; i++)
            {
                if (chances[i] == null)
                {
                    continue;
                }
                __instance.EnemiesByDefault?.Remove(chances[i].Role);
                for (int n = 0; n < neutral.Length && !roll; n++)
                {
                    roll = chances[i].EnemyChance > 0 && neutral[n] == chances[i].Role;
                }
            }
            if (roll)
            {
                __instance._seed = _dice.Next(100, 100000);
            }
            TacticDiagnostics.Count($"hostility.own.{__instance.InitialBotRole}");
        }
        catch (Exception exception)
        {
            if (!_noted)
            {
                _noted = true;
                Logger.LogError($"[Hostility] the relations set on the web page could not be applied to a group: {exception}");
            }
        }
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
