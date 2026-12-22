using SAIN.Helpers;
using System;
using System.Collections.Generic;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

public enum EContactRole
{
    Unknown,
    Scav,
    Boss,
    Guard,
    Soldier,
}

public enum EContactFaction
{
    None,
    RUAF,
    UNTAR,
    ISB,
    BlackDivision,
    ChaosInsurgency,
    Combine,
    Rogue,
    Raider,
    Bloodhound,
    Cultist,
    OtherFaction,
}

/// <summary>COMET Shared/EnemyRoleAssessment.cs EnemyIdentity: who an AI enemy is from his spawn role (and its bot-type section).</summary>
public readonly struct EnemyIdentity
{
    public readonly EContactRole Role;
    public readonly EContactFaction Faction;

    public EnemyIdentity(EContactRole role, EContactFaction faction = EContactFaction.None)
    {
        Role = role;
        Faction = faction;
    }

    /// <summary>A boss, a guard or a faction soldier rarely walks alone.</summary>
    public bool ExpectsGroup => Role is EContactRole.Boss or EContactRole.Guard or EContactRole.Soldier;

    public static EnemyIdentity Identify(string role, string section = null)
    {
        if (string.IsNullOrEmpty(role) || role is "pmcBEAR" or "pmcUSEC" or "sptBear" or "sptUsec")
        {
            return default;
        }
        if (role is "assault" or "assaultGroup" or "marksman" or "cursedAssault" or "crazyAssaultEvent")
        {
            return new EnemyIdentity(EContactRole.Scav);
        }
        var faction = FactionOf(role);
        if (faction == EContactFaction.None && !string.IsNullOrEmpty(section))
        {
            faction = FactionOf(section);
        }
        EContactRole rank = role switch
        {
            "bossBoarSniper" or "tagillaHelperAgro" or "wedgeguard" or "sectantWarrior" => EContactRole.Guard,
            "wedge" or "sectantPriest" => EContactRole.Boss,
            _ when Starts(role, "boss") || Starts(role, "ISBBoss") => EContactRole.Boss,
            _ when Starts(role, "follower") || Starts(role, "ISBFollower") => EContactRole.Guard,
            _ when string.Equals(section, "Bosses", StringComparison.OrdinalIgnoreCase) => EContactRole.Boss,
            _ when string.Equals(section, "Followers", StringComparison.OrdinalIgnoreCase) => EContactRole.Guard,
            _ when faction != EContactFaction.None => EContactRole.Soldier,
            _ => EContactRole.Unknown,
        };
        return new EnemyIdentity(rank, faction);
    }

    private static EContactFaction FactionOf(string role)
    {
        if (Starts(role, "ruaf") || Starts(role, "remnant")) return EContactFaction.RUAF;
        if (Starts(role, "untar") || Starts(role, "bossuntar") || Starts(role, "followeruntar")) return EContactFaction.UNTAR;
        if (Starts(role, "ISB")) return EContactFaction.ISB;
        if (Starts(role, "blackDiv") || Starts(role, "Black Division")) return EContactFaction.BlackDivision;
        if (Starts(role, "Combine")) return EContactFaction.Combine;
        if (Starts(role, "sectant")) return EContactFaction.Cultist;
        if (Starts(role, "chaosInsurgency") || Starts(role, "Chaos Insurgency")) return EContactFaction.ChaosInsurgency;
        return role switch
        {
            "exUsec" or "exUsecFree" => EContactFaction.Rogue,
            "vsRF" or "vsRFSniper" or "vsRFFight" => EContactFaction.RUAF,
            "peacemaker" => EContactFaction.UNTAR,
            "pmcBotBlackDiv" or "pmcBotBlackDivSeason" or "bossWedge" or "bossWedgeLab" or "followerWedgeLab" => EContactFaction.BlackDivision,
            "pmcBot" => EContactFaction.Raider,
            "arenaFighterEvent" => EContactFaction.Bloodhound,
            "Faction" or "Factions" => EContactFaction.OtherFaction,
            _ => EContactFaction.None,
        };
    }

    private static bool Starts(string role, string prefix) => role.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}

/// <summary>COMET EscortSighting: the last boss / guard / soldier this bot saw and where - a contact within 35 m of it in the next
/// 30 s is taken as one of his group, even when that contact himself is not recognized.</summary>
public sealed class EscortSighting
{
    private EnemyIdentity _identity;
    private Vector3 _position;
    private float _lastSeen = float.NegativeInfinity;

    public void Observe(EnemyIdentity observed, Vector3 point, float when)
    {
        if (!observed.ExpectsGroup || when < _lastSeen)
        {
            return;
        }
        _identity = observed;
        _position = point;
        _lastSeen = when;
    }

    public EnemyIdentity Near(Vector3 contact, float now)
    {
        if (now < _lastSeen || now - _lastSeen > 30f)
        {
            return default;
        }
        return (contact - _position).sqrMagnitude <= 35f * 35f ? _identity : default;
    }
}

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - "enemy role assessment", Shared/EnemyRoleAssessment.cs, Client/EnemyRoleCapture.cs):
/// a PMC treated a boss, his guards or a RUAF / UNTAR / ISB / Black Division / rogue / raider soldier like any lone enemy and pushed
/// him alone. Seeing one (or a contact within 35 m of one seen in the last 30 s) means "there are more near him": expected support
/// is full in the first 15% of the raid and falls to 15% by 85% (a lone survivor late is plausible; no raid clock = half), raised
/// by other recent contacts near his spot; danger = boss 0.16 + 0.84 x support, others 0.08 + 0.85 x support, lowered by the bot's
/// aggression (personality) and squadmates within 30 m on the same enemy. The utilities then push less (more so in the open), hold
/// more in cover or fall back more out of it, and fewer join a squad storm. PMCs only. F6 Close Combat > Respect Boss / Faction
/// Groups. Counters role.*.
/// </summary>
public static class EnemyRoles
{
    /// <summary>The enemy's spawn role and bot-type section (game: Profile.Info.Settings.Role + BotTypeDefinitions; 1st stage: its own).</summary>
    public static Func<Enemy, (string role, string section)> RoleOf;

    /// <summary>Raid time passed, 0-1 (game: GameTimer); null = unknown.</summary>
    public static Func<float?> RaidProgress;

    private static readonly Dictionary<string, EscortSighting> _sightings = new();

    public static void Clear() => _sightings.Clear();

    private static bool On => GlobalSettingsClass.Instance?.General?.CloseCombat?.RespectGroupRoles == true;

    public static float Aggression(EPersonality p) =>
        p switch
        {
            EPersonality.GigaChad or EPersonality.Wreckless => 1f,
            EPersonality.Chad => 0.8f,
            EPersonality.Normal => 0.5f,
            EPersonality.Timmy => 0.4f,
            EPersonality.SnappingTurtle => 0.3f,
            EPersonality.Rat => 0.2f,
            EPersonality.Coward => 0f,
            _ => 0.5f,
        };

    /// <summary>COMET EnemyRoleAssessment: expected support around the group cue, then the caution for this bot (0 = none).</summary>
    public static float Caution(EnemyIdentity cue, float? raidProgress, int otherContacts, int nearbyAllies, float aggression)
    {
        if (!cue.ExpectsGroup)
        {
            return 0f;
        }
        float expected = raidProgress.HasValue
            ? 1f - 0.85f * Mathf.Clamp01((Mathf.Clamp01(raidProgress.Value) - 0.15f) / 0.70f)
            : 0.5f;
        float support = Mathf.Max(expected, Mathf.Min(2, otherContacts) * 0.5f);
        float danger = cue.Role == EContactRole.Boss ? 0.16f + 0.84f * support : 0.08f + 0.85f * support;
        return danger * (1f - 0.55f * Mathf.Clamp01(aggression)) * (1f - 0.15f * Mathf.Min(2, nearbyAllies));
    }

    /// <summary>The caution against this enemy right now (hidden and visible utilities, squad storm). Also records a sighting.</summary>
    public static float CautionFor(BotComponent bot, Enemy enemy, out string why)
    {
        why = string.Empty;
        if (!On || bot == null || enemy == null || RoleOf == null || !bot.Info.Profile.IsPMC)
        {
            return 0f;
        }
        float now = Time.time;
        EnemyIdentity identity = default;
        if (enemy.IsAI)
        {
            var (role, section) = RoleOf(enemy);
            identity = EnemyIdentity.Identify(role, section);
        }
        if (!_sightings.TryGetValue(bot.ProfileId, out var sighting))
        {
            _sightings[bot.ProfileId] = sighting = new EscortSighting();
        }
        var seen = enemy.KnownPlaces.LastSeenPlace;
        if (enemy.IsVisible)
        {
            sighting.Observe(identity, enemy.EnemyPosition, now);
        }
        else if (seen != null)
        {
            sighting.Observe(identity, seen.Position, now - seen.TimeSincePositionUpdated);
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        EnemyIdentity cue = identity.ExpectsGroup ? identity : known.HasValue ? sighting.Near(known.Value, now) : default;
        if (!cue.ExpectsGroup)
        {
            return 0f;
        }
        int contacts = 0;
        if (known.HasValue)
        {
            foreach (var e in bot.EnemyController.KnownEnemies)
            {
                if (e == null || ReferenceEquals(e, enemy) || e.TimeSinceLastKnownUpdated >= 20f)
                {
                    continue;
                }
                Vector3? k = e.KnownPlaces.LastKnownPosition;
                if (k.HasValue && (k.Value - known.Value).sqrMagnitude <= 35f * 35f)
                {
                    contacts++;
                }
            }
        }
        int mates = 0;
        var members = bot.Squad?.Members;
        if (members != null)
        {
            foreach (var m in members.Values)
            {
                if (m == null || Il2.Same(m, bot) || m.IsDead || m.GoalEnemy?.EnemyProfileId != enemy.EnemyProfileId)
                {
                    continue;
                }
                if ((m.Position - bot.Position).sqrMagnitude <= 900f)
                {
                    mates++;
                }
            }
        }
        float caution = Caution(cue, RaidProgress?.Invoke(), contacts, mates, Aggression(bot.Info.Personality));
        if (caution > 0f)
        {
            why = $"{(identity.ExpectsGroup ? "" : "near ")}{cue.Role}{(cue.Faction != EContactFaction.None ? " " + cue.Faction : "")} - expect his group (caution {caution:0.00})";
        }
        return caution;
    }
}
