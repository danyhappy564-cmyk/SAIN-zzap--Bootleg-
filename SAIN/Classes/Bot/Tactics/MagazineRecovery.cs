using System.Collections.Generic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>A magazine this bot dropped in an emergency reload, lying in the world (game: the LootItem; 1st stage: its floor model).</summary>
public interface IDroppedMagazine
{
    string Id { get; }
    Vector3 Position { get; }
    bool InWorld { get; }

    /// <summary>Something solid between the head and the magazine (not the magazine itself): no picking it up through a wall or floor.</summary>
    bool Obstructed(Vector3 head);
}

public enum EMagazinePick
{
    Working,
    Done,
    Failed,
}

/// <summary>The pickup itself (game: EFT's pickup animation, then the inventory move of that same item).</summary>
public interface IMagazinePicker
{
    EMagazinePick Tick(BotComponent bot, IDroppedMagazine magazine, out string why);

    void Cancel(BotComponent bot);
}

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - W04 "recover the dropped magazine", Shared/MagazineRecovery.cs,
/// Client/MagazineRecoveryAdapter.cs, Client/MagazineRecoveryLayer.cs): an emergency reload throws the old magazine on the floor
/// (QuickReloadPatch) and the bot never got it back - with a few such reloads a PMC ran dry later in the raid. Only magazines this
/// bot really dropped are remembered (its own drop, the item EFT threw). When the fight is over (SAIN's post-combat tidy-up, after
/// healing) and nobody is shooting at it or in sight, the bot walks back - straight line and walked path both within Recovery
/// Distance (15 m) - stops by it, checks the line from its head (no picking up through a wall or floor), plays EFT's pickup and
/// moves that same item into its gear (no copy is made). Fails after 20 s without getting closer. Combat pauses it; the queue stays
/// until the raid or the bot ends. F6 Close Combat > Recover Dropped Magazine. Counters magRecovery.*.
/// </summary>
public static class MagazineRecovery
{
    private const float EXPECT_WINDOW = 3f;
    private const float PICKUP_RANGE = 1.5f;
    private const float NO_PROGRESS = 20f;

    private sealed class Runtime
    {
        public readonly List<IDroppedMagazine> Pending = new();
        public bool Active, Arrived;
        public float NextMove, ProgressAt, BestDistance;
        public Vector3 RouteGoal;
    }

    /// <summary>Set by the game (LootItem pickup) or the 1st stage.</summary>
    public static IMagazinePicker Picker;

    private static readonly Dictionary<string, Runtime> _bots = new();
    private static readonly Dictionary<string, (string magazine, float at)> _expected = new();

    public static void Clear()
    {
        _bots.Clear();
        _expected.Clear();
    }

    private static bool Enabled
    {
        get
        {
            var s = GlobalSettingsClass.Instance?.General?.CloseCombat;
            return s != null && s.QuickReload && s.RecoverDroppedMagazine && Picker != null;
        }
    }

    private static float MaxDistance => GlobalSettingsClass.Instance?.General?.CloseCombat?.MagazineRecoveryDistance ?? 15f;

    /// <summary>QuickReloadPatch, right before EFT drops the inserted magazine: the next throw of this magazine is this bot's drop.</summary>
    public static void ExpectDrop(string profileId, string magazineId)
    {
        if (!string.IsNullOrEmpty(profileId) && !string.IsNullOrEmpty(magazineId))
        {
            _expected[profileId] = (magazineId, Time.time);
        }
    }

    /// <summary>EFT threw an item for this player (GameWorld.ThrowItem): remember it when it is the magazine the bot just dropped.</summary>
    public static void OnThrown(string profileId, IDroppedMagazine magazine)
    {
        if (magazine == null || string.IsNullOrEmpty(profileId) || !_expected.TryGetValue(profileId, out var e)
            || e.magazine != magazine.Id || Time.time - e.at > EXPECT_WINDOW)
        {
            return;
        }
        _expected.Remove(profileId);
        if (!Enabled)
        {
            return;
        }
        if (!_bots.TryGetValue(profileId, out var r))
        {
            _bots[profileId] = r = new Runtime();
        }
        foreach (var p in r.Pending)
        {
            if (p.Id == magazine.Id)
            {
                return;
            }
        }
        r.Pending.Add(magazine);
        TacticDiagnostics.Count("magRecovery.queued");
    }

    /// <summary>Dropped magazines still waiting (PostCombatAction keeps the tidy-up going while there is one).</summary>
    public static bool HasWork(BotComponent bot) =>
        bot != null && Enabled && _bots.TryGetValue(bot.ProfileId, out var r) && r.Pending.Count > 0;

    /// <summary>The bot is walking to / picking up a magazine (steering: look ahead, then at it).</summary>
    public static bool Active(BotComponent bot, out Vector3 magazine, out bool arrived)
    {
        magazine = default;
        arrived = false;
        if (bot == null || !_bots.TryGetValue(bot.ProfileId, out var r) || !r.Active || r.Pending.Count == 0)
        {
            return false;
        }
        magazine = r.Pending[0].Position;
        arrived = r.Arrived;
        return true;
    }

    private static bool Danger(BotComponent bot)
    {
        if (bot.BotOwner?.Memory?.IsUnderFire == true || bot.GoalEnemy?.IsVisible == true)
        {
            return true;
        }
        foreach (var e in bot.EnemyController.KnownEnemies)
        {
            if (e != null && e.IsVisible)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>PostCombatAction.Update after healing: true while this takes the bot (walking back or picking up).</summary>
    public static bool Tick(BotComponent bot)
    {
        if (bot == null || bot.IsDead || !_bots.TryGetValue(bot.ProfileId, out var r) || r.Pending.Count == 0)
        {
            return false;
        }
        if (!Enabled)
        {
            Pause(bot, r);
            r.Pending.Clear();
            return false;
        }
        if (Danger(bot))
        {
            Pause(bot, r);
            return false;
        }
        var mag = r.Pending[0];
        float now = Time.time;
        if (r.Active && r.Arrived)
        {
            // Picking up: the item leaves the world when it goes into the gear - the picker confirms it.
            return Pick(bot, r, mag, now);
        }
        if (!mag.InWorld)
        {
            Finish(bot, r, "unavailable");
            return false;
        }
        Vector3 goal = mag.Position;
        float distance = (bot.Position - goal).magnitude;
        if (distance > MaxDistance)
        {
            Finish(bot, r, "tooFar");
            return false;
        }
        if (!r.Active)
        {
            r.Active = true;
            r.Arrived = false;
            r.ProgressAt = now;
            r.BestDistance = distance;
            r.NextMove = 0f;
            TacticDiagnostics.Count("magRecovery.started");
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[MagRecovery] [{bot.name}] fight over -> back for the dropped magazine {distance:0.0}m away");
        }
        if (distance < r.BestDistance - 0.2f)
        {
            r.BestDistance = distance;
            r.ProgressAt = now;
        }
        if (!r.Arrived && now - r.ProgressAt > NO_PROGRESS)
        {
            Finish(bot, r, "noProgress");
            return false;
        }
        if (distance > PICKUP_RANGE)
        {
            if (now >= r.NextMove)
            {
                r.NextMove = now + 1f;
                if (!bot.Mover.Moving || (goal - r.RouteGoal).sqrMagnitude > 0.04f)
                {
                    if (!bot.Mover.CanGoToPoint(goal, out var path, true) || path.corners.Length < 2)
                    {
                        Finish(bot, r, "noRoute");
                        return false;
                    }
                    var corners = path.corners;
                    float walk = (bot.Position - corners[0]).magnitude + (corners[corners.Length - 1] - goal).magnitude;
                    for (int i = 1; i < corners.Length; i++)
                    {
                        walk += (corners[i] - corners[i - 1]).magnitude;
                    }
                    if (walk > MaxDistance)
                    {
                        Finish(bot, r, "routeTooLong");
                        return false;
                    }
                    if (!bot.Mover.WalkToPoint(goal))
                    {
                        Finish(bot, r, "moveDeclined");
                        return false;
                    }
                    r.RouteGoal = goal;
                }
            }
            bot.Mover.SetTargetMoveSpeed(0.8f);
            bot.Mover.SetTargetPose(1f);
            return true;
        }
        bot.Mover.Stop();
        if (!r.Arrived)
        {
            if (mag.Obstructed(bot.Position + Vector3.up * 1.4f))
            {
                Finish(bot, r, "obstructed");
                return false;
            }
            r.Arrived = true;
            r.ProgressAt = now;
        }
        return Pick(bot, r, mag, now);
    }

    private static bool Pick(BotComponent bot, Runtime r, IDroppedMagazine mag, float now)
    {
        bot.Mover.Stop();
        switch (Picker.Tick(bot, mag, out string why))
        {
            case EMagazinePick.Done:
                Finish(bot, r, "completed");
                return false;
            case EMagazinePick.Failed:
                Finish(bot, r, "failed." + why);
                return false;
            default:
                if (now - r.ProgressAt > 10f)
                {
                    Finish(bot, r, "pickupTimeout");
                    return false;
                }
                return true;
        }
    }

    /// <summary>PostCombatAction.Stop / combat came back: let go of the move and the animation, keep the queue.</summary>
    public static void Pause(BotComponent bot)
    {
        if (bot != null && _bots.TryGetValue(bot.ProfileId, out var r))
        {
            Pause(bot, r);
        }
    }

    private static void Pause(BotComponent bot, Runtime r)
    {
        if (!r.Active)
        {
            return;
        }
        r.Active = false;
        r.Arrived = false;
        Picker?.Cancel(bot);
        TacticDiagnostics.Count("magRecovery.paused");
    }

    private static void Finish(BotComponent bot, Runtime r, string how)
    {
        bool wasActive = r.Active;
        r.Active = false;
        r.Arrived = false;
        if (wasActive && how != "completed")
        {
            Picker?.Cancel(bot);
        }
        if (r.Pending.Count > 0)
        {
            r.Pending.RemoveAt(0);
        }
        TacticDiagnostics.Count("magRecovery." + how);
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[MagRecovery] [{bot.name}] {how}");
    }

    /// <summary>The bot is gone (dead / despawned): forget its magazines.</summary>
    public static void Forget(string profileId)
    {
        if (profileId != null)
        {
            _bots.Remove(profileId);
            _expected.Remove(profileId);
        }
    }
}
