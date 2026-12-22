using SAIN.Helpers;
using System;
using System.Collections.Generic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - S10 "grenade suppression", Client/SquadGrenadeSuppression.cs): the player shoots
/// at a squad from cover and the bots that can't see him just waited. Now when he has shot at / hit a squad member recently, a
/// member who has him as goal enemy but no line of sight asks SAIN's own grenade decision (equipment, range and approval as
/// usual) and, when it throws, the nearest squadmate within 35 m on the same enemy holds the angle for that throw: Freeze while
/// he is hidden, StandAndShoot when he shows. The pair lasts one throw. Human enemies only, as COMET (bots don't grenade each
/// other more because of it). The holder lets go the moment it is shot at (and one being shot at is never picked).
/// F6 Squad Combat > Grenade Suppression. Counters squad.grenade.*.
/// </summary>
public static class SquadGrenade
{
    private const float SQUAD_DISTANCE = 35f;

    private sealed class Plan
    {
        public string Thrower, Holder, Contact;
        public int StartFrame;
        public float StartTime;
        public bool Ended;
    }

    private static readonly Dictionary<string, Plan> _plans = new();

    /// <summary>COMET: human players only. The 1st stage turns it off to exercise the pair between bots.</summary>
    public static bool HumanOnly = true;

    // SAIN's grenade decision rolls its dice and starts its own cooldowns each time it is asked: ask it at most every 2.5 s per bot
    // for this, or the extra asks eat the ordinary throws (1st stage: ordinary throws 280 -> 171 before this limit).
    private const float ASK_INTERVAL = 2.5f;
    private static readonly Dictionary<string, float> _nextAsk = new();

    public static void Clear()
    {
        _plans.Clear();
        _nextAsk.Clear();
    }

    private static bool On(BotComponent bot)
    {
        var s = GlobalSettingsClass.Instance?.General?.SquadCombat;
        return s != null && s.SquadGrenadeSuppression
            && SAINZzapBotSettings.Allows(bot.Info.Zzap?.SquadCombat ?? EZzapToggle.Global, s.Enabled);
    }

    private static bool SameContact(BotComponent bot, string contact) =>
        bot != null && !bot.IsDead && bot.GoalEnemy is { } enemy && enemy.EnemyProfileId == contact && (!HumanOnly || !enemy.IsAI);

    private static bool HolderAvailable(BotComponent bot) =>
        bot.Decision.CurrentSelfDecision == ESelfActionType.None
        && bot.Decision.CurrentSquadDecision == ESquadDecision.None
        && !bot.DoorTactic.Active
        && !SquadSiege.IsWatching(bot)
        && bot.BotOwner?.Memory?.IsUnderFire != true
        && bot.BotOwner?.WeaponManager?.HaveBullets == true
        && bot.BotOwner.WeaponManager.Reload?.Reloading != true;

    private static bool Active(Plan plan, Dictionary<string, BotComponent> members)
    {
        if (plan == null || plan.Ended)
        {
            return false;
        }
        if (members != null && members.TryGetValue(plan.Thrower, out var thrower) && members.TryGetValue(plan.Holder, out var holder)
            && SameContact(thrower, plan.Contact) && SameContact(holder, plan.Contact) && HolderAvailable(holder)
            && (plan.StartFrame == Time.frameCount || Time.time - plan.StartTime < 0.5f || thrower.BotOwner.WeaponManager.Grenades.ThrowindNow))
        {
            return true;
        }
        End(plan);
        return false;
    }

    private static void End(Plan plan, string why = null)
    {
        if (plan.Ended)
        {
            return;
        }
        plan.Ended = true;
        _plans.Remove(plan.Thrower);
        _plans.Remove(plan.Holder);
        TacticDiagnostics.Count("squad.grenade.end");
        if (why != null)
        {
            TacticDiagnostics.Count("squad.grenade.end." + why);
        }
    }

    /// <summary>
    /// EnemyDecisionClass, enemy hidden: true = this bot throws now (the grenade decision accepted); its holder is set. 'throwNow'
    /// is SAIN's own grenade decision (it starts the throw when it says yes - called at most once).
    /// </summary>
    public static bool TryThrow(BotComponent bot, Enemy enemy, Func<bool> throwNow)
    {
        if (bot == null || enemy == null || !On(bot) || enemy.IsVisible || enemy.InLineOfSight || (HumanOnly && enemy.IsAI)
            || !SameContact(bot, enemy.EnemyProfileId) || bot.BotOwner.WeaponManager.Grenades.ThrowindNow)
        {
            return false;
        }
        var members = bot.Squad?.Members;
        if (members == null || members.Count < 2 || _plans.ContainsKey(bot.ProfileId))
        {
            return false;
        }
        BotComponent partner = null;
        float best = SQUAD_DISTANCE * SQUAD_DISTANCE;
        bool attacked = false;
        foreach (var member in members.Values)
        {
            if (member == null || member.IsDead || !member.BotActive)
            {
                continue;
            }
            var theirs = member.EnemyController.GetEnemy(enemy.EnemyProfileId, false);
            if (!attacked && theirs != null)
            {
                attacked = theirs.Status.ShotAtMeRecently || theirs.Status.ShotMeRecently;
            }
            if (_plans.TryGetValue(member.ProfileId, out var running) && Active(running, members))
            {
                return false;
            }
            if (Il2.Same(member, bot) || !SameContact(member, enemy.EnemyProfileId))
            {
                continue;
            }
            float d = (bot.Position - member.Position).sqrMagnitude;
            // a member he is shooting at doesn't stand still holding an angle for someone else (REGRESSIONS P10)
            if (d > best || !HolderAvailable(member) || theirs == null || theirs.Status.ShotAtMeRecently)
            {
                continue;
            }
            best = d;
            partner = member;
        }
        if (!attacked || partner == null)
        {
            return false;
        }
        float now = Time.time;
        if (_nextAsk.TryGetValue(bot.ProfileId, out float next) && now < next)
        {
            return false;
        }
        _nextAsk[bot.ProfileId] = now + ASK_INTERVAL;
        if (!throwNow())
        {
            TacticDiagnostics.Count("squad.grenade.refused");
            return false;
        }
        var plan = new Plan
        {
            Thrower = bot.ProfileId, Holder = partner.ProfileId, Contact = enemy.EnemyProfileId, StartFrame = Time.frameCount, StartTime = Time.time,
        };
        _plans[plan.Thrower] = plan;
        _plans[plan.Holder] = plan;
        TacticDiagnostics.Count("squad.grenade.start");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[SquadGrenade] [{bot.name}] he shot at the squad from cover -> grenade, {partner.name} holds the angle ({Mathf.Sqrt(best):0}m away)");
        return true;
    }

    /// <summary>EnemyDecisionClass: this bot holds the angle for a squadmate's throw. Freeze while hidden, StandAndShoot on sight.</summary>
    public static bool Hold(BotComponent bot, Enemy enemy, out ECombatDecision decision)
    {
        decision = ECombatDecision.None;
        if (bot == null || enemy == null || !_plans.TryGetValue(bot.ProfileId, out var plan) || plan.Holder != bot.ProfileId
            || plan.Contact != enemy.EnemyProfileId || !Active(plan, bot.Squad?.Members))
        {
            return false;
        }
        // Shot at while holding: let go at once - SAIN's own decision answers the fire (REGRESSIONS P10, "stands and dies").
        if (bot.BotOwner?.Memory?.IsUnderFire == true || enemy.Status.ShotAtMeRecently)
        {
            End(plan, "underFire");
            return false;
        }
        if (!enemy.IsVisible)
        {
            foreach (var other in bot.EnemyController.KnownEnemies)
            {
                if (other != null && other.IsVisible)
                {
                    return false;
                }
            }
        }
        decision = enemy.IsVisible ? ECombatDecision.StandAndShoot : ECombatDecision.Freeze;
        TacticDiagnostics.Count(enemy.IsVisible ? "squad.grenade.holdShoot" : "squad.grenade.holdTick");
        return true;
    }
}
