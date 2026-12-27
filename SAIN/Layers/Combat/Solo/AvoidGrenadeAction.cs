using DrakiaXYZ.BigBrain.Brains;
using EFT;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.Classes.Tactics;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.Layers.Combat.Solo;

internal class AvoidGrenadeAction(BotOwner bot) : BotAction(bot, "Avoid Grenade"), IBotAction
{
    private const float RETREAT_DISTANCE = 22f;
    private const float SCATTER_DISTANCE = 14f;
    private const float COVER_DOT_THRESHOLD = 0.25f;
    private const int ESCAPE_DISTANCE_STEPS = 3;
    private const float BLAST_URGENT_DISTANCE = 8f;
    private const float FAIL_LOG_INTERVAL = 2f;

    /// <summary>
    /// Rough sprint speed, used only to decide whether an escape is worth attempting at all.
    /// </summary>
    private const float SPRINT_SPEED_ESTIMATE = 5f;

    /// <summary>
    /// Ceiling on how long one escape destination is committed to.
    /// </summary>
    private const float DESTINATION_COMMIT_TIME = 1.5f;

    /// <summary>
    /// Distance from the committed destination that counts as arrived.
    /// </summary>
    private const float ARRIVED_DISTANCE = 2f;

    /// <summary>
    /// How far the grenade must move before an escape already underway is worth abandoning.
    /// </summary>
    private const float DANGER_MOVED_DISTANCE = 4f;

    /// <summary>
    /// Bearings tried either side of the escape vector, since the ideal one often faces a wall.
    /// </summary>
    private static readonly float[] ESCAPE_ANGLES = [0f, 40f, -40f, 80f, -80f, 130f, -130f];

    public override void Update(CustomLayer.ActionData data)
    {
        // zzap: mid-dive (Advanced Movement installed) - SAIN moves the body, nothing to decide until it lands.
        if (BotAdvancedMoves.IsMoving(Bot.Player))
        {
            return;
        }
        var reactions = Bot.Grenade.GrenadeReactionClass;
        Vector3? dangerPoint = reactions.GrenadeDangerPoint;
        if (dangerPoint == null)
        {
            return;
        }

        if (!ShallPickNewDestination(dangerPoint.Value))
        {
            return;
        }

        _committedDanger = dangerPoint.Value;
        _nextRepathTime = Time.time + DESTINATION_COMMIT_TIME;

        EGrenadeReaction reaction = reactions.Reaction;
        Vector3 escapeDirection = reactions.GetEscapeDirection();
        float distanceToBlast = (Bot.Position - dangerPoint.Value).magnitude;
        bool blastIsImminent = distanceToBlast < BLAST_URGENT_DISTANCE;

        // EstimatedTimeRemaining counts down a frag-tuned fuse constant (~3.5s) that has nothing to do
        // with a CS gas canister, which has no real fuse to run out - it reads 0 within a few seconds
        // of any gas throw, which made every bot within BLAST_URGENT_DISTANCE drop prone almost
        // immediately instead of visibly scattering during its dodge window (2026-09-21 field report).
        // Skip this fallback entirely for gas; there is no blast to fail to outrun.
        float metresStillNeeded = BLAST_URGENT_DISTANCE - distanceToBlast;
        if (!reactions.DangerIsCsGas && metresStillNeeded > 0f && reactions.EstimatedTimeRemaining * SPRINT_SPEED_ESTIMATE < metresStillNeeded)
        {
            // zzap (2026-11-30): with Advanced Movement installed a bot that is already moving dives away first and
            // lands prone (BotAdvancedMoves); without it, or when no lane is open, it drops prone as before.
            Grenade liveGrenade = reactions.DangerGrenade?.Grenade;
            // Our own grenade (a short throw that bounced back): no dive right after throwing - it read as the thrower
            // flopping down for no reason (user review 11-30). It still drops prone below as before.
            if (liveGrenade != null && liveGrenade.ProfileId == Bot.ProfileId)
            {
                TacticDiagnostics.Count("advmove.dive.ownGrenade");
                liveGrenade = null;
            }
            if (!BotAdvancedMoves.TryGrenadeDive(Bot, escapeDirection, liveGrenade != null ? (Vector3?)liveGrenade.transform.position : null))
            {
                Bot.Mover.Prone.SetProne(true);
            }
            _destination = null;
            return;
        }

        bool sprint = blastIsImminent || reaction == EGrenadeReaction.Retreat || reaction == EGrenadeReaction.Scatter;
        bool spread = GlobalSettingsClass.Instance?.General?.SquadCombat?.SpreadGrenadeEscapes == true;
        bool sawShared = false;
        Vector3? sharedExit = null;

        if (!blastIsImminent)
        {
            float minDistance = reaction == EGrenadeReaction.Relocate ? 4f : 8f;
            CoverPoint point = Bot.Cover.FindPointInDirection(-escapeDirection, COVER_DOT_THRESHOLD, minDistance);
            if (point != null && spread && reactions.SharesDestination(point.Position))
            {
                sawShared = true;
                point = null;
            }
            if (point != null && Bot.Mover.GoToCoverPoint(point, sprint, sprint ? ESprintUrgency.High : ESprintUrgency.Low))
            {
                Commit(reactions, point.Position, sawShared);
                return;
            }
        }

        float baseDistance = reaction == EGrenadeReaction.Retreat ? RETREAT_DISTANCE : SCATTER_DISTANCE;
        for (int step = 0; step < ESCAPE_DISTANCE_STEPS; step++)
        {
            float distance = baseDistance * (1f - (step * 0.33f));
            for (int i = 0; i < ESCAPE_ANGLES.Length; i++)
            {
                Vector3 direction = Quaternion.Euler(0f, ESCAPE_ANGLES[i], 0f) * escapeDirection;
                Vector3? sampled = NavMeshHelpers.GetNearbyNavMeshPoint(Bot.Position + (direction * distance), 3f);
                if (sampled == null)
                {
                    continue;
                }

                // zzap 1.1.3: in a corridor the wide bearings land back at the grenade. Never run to a spot nearer to it than here.
                if ((sampled.Value - dangerPoint.Value).sqrMagnitude < (Bot.Position - dangerPoint.Value).sqrMagnitude)
                {
                    TacticDiagnostics.Count("grenade.escape.towardBlastRefused");
                    continue;
                }

                if (spread && reactions.SharesDestination(sampled.Value))
                {
                    sawShared = true;
                    sharedExit ??= sampled.Value;
                    continue;
                }

                if (GoTo(sampled.Value, sprint))
                {
                    Commit(reactions, sampled.Value, sawShared);
                    return;
                }
            }
        }

        // One way out for everybody: getting away matters more than spacing.
        if (sharedExit != null && GoTo(sharedExit.Value, sprint))
        {
            TacticDiagnostics.Count("grenade.spread.onlyOneExit");
            Commit(reactions, sharedExit.Value, false);
            return;
        }

        _destination = null;
#if DEBUG
        if (SAINPlugin.DebugMode && _nextFailLogTime < Time.time)
        {
            _nextFailLogTime = Time.time + FAIL_LOG_INTERVAL;
            Logger.LogWarning($"[{Bot.name}] could not find anywhere to go to avoid grenade");
        }
#endif
    }

    private bool GoTo(Vector3 point, bool sprint) =>
        sprint ? Bot.Mover.RunToPoint(point, false, -1, ESprintUrgency.High) : Bot.Mover.WalkToPoint(point, false);

    private void Commit(SAIN.SAINComponent.Classes.WeaponFunction.GrenadeReactionClass reactions, Vector3 point, bool avoidedMate)
    {
        _destination = point;
        reactions.RecordEscape(point, _nextRepathTime);
        if (avoidedMate)
        {
            TacticDiagnostics.Count("grenade.spread.otherWay");
        }
    }

    private bool ShallPickNewDestination(Vector3 dangerPoint)
    {
        if (_destination == null)
        {
            return true;
        }
        if ((dangerPoint - _committedDanger).sqrMagnitude > DANGER_MOVED_DISTANCE * DANGER_MOVED_DISTANCE)
        {
            return true;
        }
        if ((Bot.Position - _destination.Value).sqrMagnitude < ARRIVED_DISTANCE * ARRIVED_DISTANCE)
        {
            return true;
        }
        return _nextRepathTime < Time.time;
    }

    public override void OnSteeringTicked()
    {
        var reactions = Bot.Grenade.GrenadeReactionClass;
        Vector3? danger = reactions.GrenadeDangerPoint;

        if (danger != null && (Bot.Position - danger.Value).sqrMagnitude < BLAST_URGENT_DISTANCE * BLAST_URGENT_DISTANCE)
        {
            Bot.Steering.LookToMovingDirection();
            return;
        }

        Enemy enemy = Bot.GoalEnemy;

        if (Shoot.ShootAnyVisibleEnemies(enemy))
        {
            return;
        }

        if (reactions.Reaction == EGrenadeReaction.Push && Bot.Steering.SteerByPriority(enemy, false))
        {
            return;
        }

        Bot.Steering.LookToMovingDirection();
    }

    public override void Start()
    {
        base.Start();
        _nextRepathTime = 0f;
        _destination = null;
    }

    public override void Stop()
    {
        base.Stop();
        Bot.Grenade.GrenadeReactionClass.ReleaseEscape();
        _destination = null;
        Bot.Mover.Prone.SetProne(false);
        Bot.Mover.SetTargetMoveSpeed(1f);
    }

    private float _nextFailLogTime;
    private float _nextRepathTime;
    private Vector3? _destination;
    private Vector3 _committedDanger;
}
