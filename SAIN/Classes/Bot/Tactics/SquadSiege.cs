using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>One way out of a siege building (a door or a walkable opening into an outdoor room).</summary>
public abstract class SiegeExit
{
    public readonly string Id;
    public readonly Vector3 Center;

    protected SiegeExit(string id, Vector3 center)
    {
        Id = id;
        Center = center;
    }

    /// <summary>Clear line from the eye to the exit within range (the exit's own door leaf doesn't block it).</summary>
    public abstract bool VisibleFrom(Vector3 eye, float range);

    /// <summary>The exit's door is still the one the building was read with.</summary>
    public virtual bool StillValid => true;
}

/// <summary>A building as EFT's acoustic rooms describe it: its indoor rooms and every exit into an outdoor room.</summary>
public abstract class SiegeHouse
{
    public readonly List<SiegeExit> Exits = new();

    public abstract bool Contains(Vector3 point);
}

/// <summary>Where the building data comes from: the game's SpatialAudioRoom catalog (SquadSiegeRooms) or the 1st stage's map pack.</summary>
public interface ISiegeMap
{
    /// <summary>The building around the point, or null with why ("outdoors" = the point is in no indoor room).</summary>
    SiegeHouse HouseAt(Vector3 point, out string reason);

    /// <summary>The bot stands outdoors (only bots outside can watch an exit).</summary>
    bool Outdoors(BotComponent bot);
}

/// <summary>COMET Shared/SiegeCoverage.cs: one distinct member per exit (augmenting-path matching), and the watch length.</summary>
public static class SiegeCoverage
{
    /// <summary>Rows are exits, columns members. The member index watching each exit, or null when some exit can't get its own.</summary>
    public static int[] Assign(bool[,] visible)
    {
        int exits = visible.GetLength(0),
            members = visible.GetLength(1);
        if (exits < 2 || exits > members)
        {
            return null;
        }
        var memberExit = new int[members];
        for (int i = 0; i < members; i++)
        {
            memberExit[i] = -1;
        }
        bool Match(int exit, bool[] visited)
        {
            for (int member = 0; member < members; member++)
            {
                if (visited[member] || !visible[exit, member])
                {
                    continue;
                }
                visited[member] = true;
                if (memberExit[member] >= 0 && !Match(memberExit[member], visited))
                {
                    continue;
                }
                memberExit[member] = exit;
                return true;
            }
            return false;
        }
        for (int exit = 0; exit < exits; exit++)
        {
            if (!Match(exit, new bool[members]))
            {
                return null;
            }
        }
        var watchers = new int[exits];
        for (int member = 0; member < members; member++)
        {
            if (memberExit[member] >= 0)
            {
                watchers[memberExit[member]] = member;
            }
        }
        return watchers;
    }

    /// <summary>COMET entry chance by personality: the bolder the leader, the shorter the squad waits.</summary>
    public static float EntryChance(EPersonality personality) =>
        personality switch
        {
            EPersonality.GigaChad or EPersonality.Chad or EPersonality.Wreckless => 100f,
            EPersonality.Normal => 60f,
            _ => 0f,
        };

    /// <summary>COMET WatchTime: min + patience x (max - min), patience = 1 - entry chance (Chad 10 s, Normal 18 s, Rat 30 s).</summary>
    public static float WatchTime(float min, float max, EPersonality leader)
    {
        float patience = 1f - EntryChance(leader) / 100f;
        return min + patience * (Mathf.Max(max, min) - min);
    }
}

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - "S11 squad siege", Client/SquadSiege.cs, SiegeBuilding.cs, SiegeRoomCatalog.cs,
/// Shared/SiegeCoverage.cs): the squad's latest sight of its enemy is inside a building. If every exit of that building (EFT's
/// acoustic rooms: indoor rooms linked by portals, the exits are the portals into an outdoor room - a door or a walkable opening) can
/// be seen by a different squad member standing outside within Siege Sight Range, each of them holds still on his exit (Freeze,
/// looking at it) and waits him out: 10-30 s by the leader's personality. Ends when the time is up, the enemy is seen anywhere,
/// leaves the building or is not seen by the squad for Siege Contact Age seconds, a watcher moves, loses sight of his exit, is shot
/// at or takes another job. Members not needed keep their own fight. zzap additions: a watcher shot at ends it (SAIN's freeze rule),
/// door tactics / squad storm keep their bots. F6 General > Squad Combat (zzap) > Squad Siege Building. Counters siege.*.
/// </summary>
public static class SquadSiege
{
    private const float PROBE_INTERVAL = 0.5f;

    private sealed class Observation
    {
        public float UsedAt = float.NegativeInfinity, NextProbe;
    }

    private sealed class Watch
    {
        public BotComponent Bot;
        public SiegeExit Exit;
        public Vector3 Position;
    }

    private sealed class Group
    {
        public readonly Dictionary<string, Observation> Contacts = new();
        public readonly List<Watch> Watches = new();
        public SiegeHouse House;
        public string Contact = string.Empty;
        public float Until, NextCheck, StartedAt;
    }

    /// <summary>Set by BotManagerComponent (game rooms) or the 1st stage (map pack). Null = no siege.</summary>
    public static ISiegeMap Map;

    private static ConditionalWeakTable<object, Group> _groups = new();
    private static readonly Dictionary<string, (Group group, Watch watch)> _watching = new();

    public static void Clear()
    {
        _groups = new ConditionalWeakTable<object, Group>();
        _watching.Clear();
    }

    private static SquadCombatSettings Settings => GlobalSettingsClass.Instance?.General?.SquadCombat;

    private static bool On(BotComponent bot, SquadCombatSettings s) =>
        s != null && s.SquadSiege && Map != null
        && SAINZzapBotSettings.Allows(bot.Info.Zzap?.SquadCombat ?? EZzapToggle.Global, s.Enabled);

    /// <summary>This bot is one of a siege's exit watchers.</summary>
    public static bool IsWatching(BotComponent bot) => bot != null && _watching.ContainsKey(bot.ProfileId);

    /// <summary>
    /// Called from the enemy decision before the visible-enemy utility. True = hold still on the assigned exit (Freeze). May start a
    /// siege for the whole squad (assigning other members too); they pick it up on their own next decision.
    /// </summary>
    public static bool Hold(BotComponent bot, Enemy enemy, out string reason)
    {
        reason = string.Empty;
        if (bot == null)
        {
            return false;
        }
        var s = Settings;
        var members = bot.Squad?.Members;
        _watching.TryGetValue(bot.ProfileId, out var mine);
        if (!On(bot, s) || members == null || members.Count < 2)
        {
            if (mine.group != null)
            {
                End(mine.group, "disabled");
            }
            return false;
        }
        // One group per EFT bots group (the squad's members share it; SAIN's Squad object can be rebuilt).
        object key = (object)bot.BotOwner?.BotsGroup ?? (object)bot.Squad.SquadInfo ?? bot.Squad;
        var group = _groups.GetValue(key, _ => new Group());
        if (mine.group != null && mine.group != group)
        {
            End(mine.group, "groupChanged");
        }
        float now = Time.time;
        if (group.House != null)
        {
            if (!Validate(group, members, s, now))
            {
                return false;
            }
        }
        else if (!TryStart(bot, enemy, group, members, s, now))
        {
            return false;
        }
        if (!_watching.TryGetValue(bot.ProfileId, out mine) || mine.group != group)
        {
            return false;
        }
        if (!Available(bot, group.Contact, out string why))
        {
            End(group, "memberUnavailable." + why);
            return false;
        }
        reason = "siegeWatchExit";
        return true;
    }

    private static bool TryStart(BotComponent bot, Enemy target, Group group, Dictionary<string, BotComponent> members, SquadCombatSettings s, float now)
    {
        if (target == null || target.IsVisible || string.IsNullOrEmpty(target.EnemyProfileId))
        {
            return false;
        }
        string contact = target.EnemyProfileId;
        if (!group.Contacts.TryGetValue(contact, out var observation))
        {
            group.Contacts.Add(contact, observation = new Observation());
        }
        if (now < observation.NextProbe || !Available(bot, contact, out _))
        {
            return false;
        }
        observation.NextProbe = now + PROBE_INTERVAL;
        if (!Sighting(members, contact, s.SquadSiegeContactAge, now, out Vector3 position, out float at) || at <= observation.UsedAt + 0.001f)
        {
            return false;
        }
        var house = Map.HouseAt(position + Vector3.up, out string why);
        if (house == null)
        {
            if (why != "outdoors")
            {
                Gate(why);
            }
            return false;
        }
        TacticDiagnostics.Count("siege.contactIndoor");
        if (house.Exits.Count > members.Count)
        {
            Gate("tooFewMembers");
            return false;
        }
        var candidates = new List<BotComponent>();
        foreach (var member in members.Values)
        {
            if (member == null || member.IsDead || member.GoalEnemy?.EnemyProfileId != contact || _watching.ContainsKey(member.ProfileId))
            {
                continue;
            }
            if (Available(member, contact, out _))
            {
                candidates.Add(member);
            }
        }
        if (candidates.Count < house.Exits.Count)
        {
            Gate("tooFewAvailable");
            return false;
        }
        var coverage = new bool[house.Exits.Count, candidates.Count];
        for (int e = 0; e < house.Exits.Count; e++)
        {
            for (int m = 0; m < candidates.Count; m++)
            {
                coverage[e, m] = house.Exits[e].VisibleFrom(candidates[m].Transform.EyePosition, s.SquadSiegeSightRange);
            }
        }
        var watchers = SiegeCoverage.Assign(coverage);
        if (watchers == null)
        {
            Gate("incompleteCoverage");
            return false;
        }
        var leader = bot.Squad.LeaderComponent ?? bot;
        float watch = SiegeCoverage.WatchTime(s.SquadSiegeWatchMin, s.SquadSiegeWatchMax, leader.Info.Personality);
        group.Until = now + watch;
        group.StartedAt = now;
        group.Contact = contact;
        group.House = house;
        group.NextCheck = now + PROBE_INTERVAL;
        observation.UsedAt = at;
        for (int e = 0; e < watchers.Length; e++)
        {
            var w = new Watch { Bot = candidates[watchers[e]], Exit = house.Exits[e], Position = candidates[watchers[e]].Position };
            group.Watches.Add(w);
            _watching[w.Bot.ProfileId] = (group, w);
        }
        TacticDiagnostics.Count("siege.start");
        TacticDiagnostics.Count($"siege.start.exits{house.Exits.Count}");
        if (s.DiagnosticLogs)
        {
            Logger.LogWarning($"[Siege] [{bot.name}] START {house.Exits.Count} exits, {watch:0}s (leader {leader.Info.Personality}), watchers: {string.Join(", ", group.Watches.ConvertAll(x => $"{x.Bot.name}->{x.Exit.Id}"))}");
        }
        return true;
    }

    private static void Gate(string why) => TacticDiagnostics.Count("siege.gate." + why);

    /// <summary>
    /// COMET SiegeSighting: the enemy's position when a member sees him now, else the squad's freshest visual memory of him (own or
    /// shared last-seen place). False when that is older than maxAge.
    /// </summary>
    private static bool Sighting(Dictionary<string, BotComponent> members, string contact, float maxAge, float now, out Vector3 point, out float at)
    {
        point = default;
        at = float.NegativeInfinity;
        foreach (var member in members.Values)
        {
            if (member == null || member.IsDead || !member.BotActive
                || member.EnemyController.GetEnemy(contact, false) is not Enemy enemy || !enemy.EnemyKnown)
            {
                continue;
            }
            if (enemy.IsVisible)
            {
                point = enemy.EnemyPosition;
                at = now;
                return Finite(point);
            }
            var seen = enemy.KnownPlaces.LastSeenPlace;
            var shared = enemy.KnownPlaces.LastSquadSeenPlace;
            if (shared != null && (seen == null || shared.TimeSincePositionUpdated < seen.TimeSincePositionUpdated))
            {
                seen = shared;
            }
            if (seen == null || !Finite(seen.Position))
            {
                continue;
            }
            float stamp = now - seen.TimeSincePositionUpdated;
            if (stamp <= at || float.IsNaN(stamp) || float.IsInfinity(stamp))
            {
                continue;
            }
            point = seen.Position;
            at = stamp;
        }
        return now - at <= maxAge;
    }

    private static bool Finite(Vector3 v) =>
        !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

    /// <summary>COMET SiegeAvailable plus zzap's freeze rule (shot at = no holding still).</summary>
    private static bool Available(BotComponent b, string contact, out string why)
    {
        why = string.Empty;
        if (b == null || b.IsDead || !b.BotActive || !b.SAINLayersActive)
        {
            why = "inactive";
            return false;
        }
        var enemy = b.GoalEnemy;
        if (enemy == null || !enemy.EnemyKnown || enemy.EnemyProfileId != contact)
        {
            why = "otherTarget";
            return false;
        }
        if (!Map.Outdoors(b))
        {
            why = "indoors";
            return false;
        }
        if (b.BotOwner?.Memory?.IsUnderFire == true || enemy.Status.ShotAtMeRecently)
        {
            why = "underFire";
            return false;
        }
        if (b.DoorTactic.Active || SquadStorm.IsStorming(b, enemy))
        {
            why = "otherTactic";
            return false;
        }
        foreach (var other in b.EnemyController.KnownEnemies)
        {
            if (other != null && other.IsVisible)
            {
                why = "enemyVisible";
                return false;
            }
        }
        return true;
    }

    private static bool Validate(Group group, Dictionary<string, BotComponent> members, SquadCombatSettings s, float now)
    {
        if (now >= group.Until)
        {
            End(group, "watchExpired");
            return false;
        }
        if (now < group.NextCheck)
        {
            return true;
        }
        group.NextCheck = now + PROBE_INTERVAL;
        if (!Sighting(members, group.Contact, s.SquadSiegeContactAge, now, out Vector3 position, out _))
        {
            End(group, "contactLost");
            return false;
        }
        if (!group.House.Contains(position + Vector3.up))
        {
            End(group, "contactLeftBuilding");
            return false;
        }
        foreach (var watch in group.Watches)
        {
            var b = watch.Bot;
            if (!watch.Exit.StillValid)
            {
                End(group, "exitDoorLost");
                return false;
            }
            if (b == null || !members.TryGetValue(b.ProfileId, out var current) || current != b)
            {
                End(group, "memberUnavailable.gone");
                return false;
            }
            if (!Available(b, group.Contact, out string why))
            {
                End(group, "memberUnavailable." + why);
                return false;
            }
            if ((b.Position - watch.Position).sqrMagnitude > 1f || !watch.Exit.VisibleFrom(b.Transform.EyePosition, s.SquadSiegeSightRange))
            {
                End(group, "coverageLost");
                return false;
            }
        }
        return true;
    }

    private static void End(Group group, string reason)
    {
        if (group.House == null)
        {
            return;
        }
        float now = Time.time;
        group.House = null;
        if (group.Contacts.TryGetValue(group.Contact, out var observation))
        {
            observation.UsedAt = now;
            observation.NextProbe = now + PROBE_INTERVAL;
        }
        foreach (var watch in group.Watches)
        {
            if (watch.Bot != null && _watching.TryGetValue(watch.Bot.ProfileId, out var w) && w.group == group)
            {
                _watching.Remove(watch.Bot.ProfileId);
            }
        }
        TacticDiagnostics.Count("siege.end." + reason);
        if (Settings?.DiagnosticLogs == true)
        {
            Logger.LogWarning($"[Siege] END {reason} after {now - group.StartedAt:0.0}s ({group.Watches.Count} watchers)");
        }
        group.Watches.Clear();
    }

    /// <summary>FreezeAction: a watcher holding still with no enemy in sight looks at his exit.</summary>
    public static bool Gaze(BotComponent bot, out Vector3 point)
    {
        point = default;
        if (bot == null || !_watching.TryGetValue(bot.ProfileId, out var w) || w.group.House == null
            || bot.Decision.CurrentSelfDecision != ESelfActionType.None || bot.Decision.CurrentCombatDecision != ECombatDecision.Freeze)
        {
            return false;
        }
        foreach (var contact in bot.EnemyController.KnownEnemies)
        {
            if (contact != null && contact.IsVisible)
            {
                return false;
            }
        }
        point = w.watch.Exit.Center;
        return true;
    }
}
