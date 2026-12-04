using EFT;
using EFT.Ballistics;
using SAIN.Components;
using SAIN.Models.Structs;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap 8.2 (from COMET 1.3.0 A15 by Chazut, MIT - "cover after a distant surprise hit", Client/IncomingFireCoverAdapter.cs): a
/// player reported near-instant return fire after hitting bots at range - SAIN records the attacker on impact and weighs shooting
/// before seeking cover. A PMC hit by a bullet from Cover.DistantHitCoverDistance (80 m) or more by a shooter it has never seen
/// itself now prefers SeekCover for 3 s after each hit, if it has cover to go to. Seeing the shooter, being in usable cover, any
/// visible enemy or the decisions checked before (out of ammo, door emergency, siege, squad grenade) take priority; SAIN still aims
/// and fires. With no contact at all the cover finder gets a rough incoming direction (the 90 degree sector of the wound, 30 m out).
/// </summary>
public sealed class DistantHitCover
{
    private string _shooter;
    private float _until;
    private bool _counted;
    private bool _skipCounted;

    /// <summary>Called from BotHitByEnemyClass.GetHit before SAIN handles the hit.</summary>
    public void Note(BotComponent bot, DamageInfo hit)
    {
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.Cover;
        float minimum = settings?.DistantHitCoverDistance ?? 0f;
        if (minimum <= 0f || bot == null || !bot.Info.Profile.IsPMC || hit.DamageType != EDamageType.Bullet || hit.DelayedDamage)
        {
            return;
        }
        var shooter = hit.Player?.iPlayer;
        if (shooter?.HealthController?.IsAlive != true || shooter.ProfileId == bot.ProfileId
            || (shooter.Position - bot.Position).sqrMagnitude < minimum * minimum)
        {
            return;
        }
        var group = bot.BotOwner.BotsGroup;
        if (group == null || group.IsAlly(shooter) || bot.Squad?.Members?.ContainsKey(shooter.ProfileId) == true)
        {
            return;
        }
        // CheckAddEnemy only accepts a player already hostile to this bot - friendly fire never makes a target.
        Enemy enemy = bot.EnemyController.CheckAddEnemy(shooter);
        if (enemy == null || PersonallySpotted(enemy))
        {
            return;
        }
        if (!enemy.LastKnownPosition.HasValue)
        {
            Vector3 dir = hit.Direction;
            float horizontal = new Vector2(dir.x, dir.z).magnitude;
            if (dir.magnitude < 0.0001f || horizontal / dir.magnitude < 0.25f)
            {
                return;
            }
            float angle = Mathf.Atan2(-dir.x, -dir.z) * Mathf.Rad2Deg;
            float yaw = Mathf.Repeat(Mathf.Floor((angle + 45f) / 90f) * 90f, 360f) * Mathf.Deg2Rad;
            enemy.KnownPlaces.UpdatePersonalHeardPosition(new SAINHearingReport
            {
                position = bot.Position + new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * 30f,
                placeType = EEnemyPlaceType.Injury,
                soundType = SAINSoundType.Shot,
                isDanger = true,
                shallReportToSquad = false,
            }, Time.time);
            TacticDiagnostics.Count("distantHit.sectorOnly");
        }
        if (_shooter != enemy.EnemyProfileId || Time.time >= _until)
        {
            _counted = false;
            _skipCounted = false;
        }
        _shooter = enemy.EnemyProfileId;
        _until = Time.time + 3f;
        TacticDiagnostics.Count("distantHit.noted");
        if (TacticDiagnostics.LogOn)
        {
            TacticDiagnostics.LogCloseCombat($"[DistantHit] [{bot.name}] hit from {Vector3.Distance(shooter.Position, bot.Position):0}m by [{enemy.EnemyName}] (unseen) - cover wanted for 3 s");
        }
    }

    /// <summary>True = seek cover from this enemy now (asked by EnemyDecisionClass for the goal enemy).</summary>
    public bool WantsCover(BotComponent bot, Enemy enemy)
    {
        if (_shooter == null)
        {
            return false;
        }
        if (Time.time >= _until)
        {
            _shooter = null;
            return false;
        }
        if (enemy == null || _shooter != enemy.EnemyProfileId)
        {
            return false;
        }
        var cover = bot.Cover;
        if (PersonallySpotted(enemy) || cover.CoverInUse?.BotInThisCover == true && Usable(cover.CoverInUse))
        {
            _shooter = null;
            TacticDiagnostics.Count(PersonallySpotted(enemy) ? "distantHit.end.spotted" : "distantHit.end.inCover");
            if (TacticDiagnostics.LogOn)
            {
                TacticDiagnostics.LogCloseCombat($"[DistantHit] [{bot.name}] end: {(PersonallySpotted(enemy) ? "spotted him" : "in cover")}");
            }
            return false;
        }
        if (bot.EnemyController.VisibleEnemies.Count > 0)
        {
            if (!_skipCounted)
            {
                // diagnostic only, once per hit: another enemy in view keeps the normal fight going
                _skipCounted = true;
                TacticDiagnostics.Count("distantHit.skip.otherVisible");
                if (TacticDiagnostics.LogOn)
                {
                    TacticDiagnostics.LogCloseCombat($"[DistantHit] [{bot.name}] skip: another enemy in view ({bot.EnemyController.VisibleEnemies.Count})");
                }
            }
            return false;
        }
        if (!Usable(cover.CoverPoint_MovingTo) && !Usable(cover.CoverInUse) && !cover.CoverPoints.Exists(Usable))
        {
            TacticDiagnostics.Count("distantHit.skip.noCover");
            if (TacticDiagnostics.LogOn && !_skipCounted)
            {
                _skipCounted = true;
                TacticDiagnostics.LogCloseCombat($"[DistantHit] [{bot.name}] skip: no usable cover");
            }
            return false;
        }
        if (!_counted)
        {
            _counted = true;
            TacticDiagnostics.Count("distantHit.cover");
            if (TacticDiagnostics.LogOn)
            {
                TacticDiagnostics.LogCloseCombat($"[DistantHit] [{bot.name}] -> SeekCover from [{enemy.EnemyName}]");
            }
        }
        return true;
    }

    private static bool PersonallySpotted(Enemy enemy) => enemy.IsVisible || enemy.KnownPlaces.LastSeenPlace != null;

    private static bool Usable(CoverPoint point) => point != null && !point.CoverData.IsBad && !point.Spotted;
}
