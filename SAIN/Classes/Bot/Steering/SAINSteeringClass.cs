using EFT;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Mover;

public class SAINSteeringClass : BotComponentClassBase
{
    public SAINSteeringClass(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
        _randomLook = new RandomLookClass(this);
        _steerPriorityClass = new SteerPriorityClass(this);
        HeardSoundSteering = new HeardSoundSteeringClass(this);
    }

    public ESteerPriority CurrentSteerPriority
    {
        get { return _steerPriorityClass.CurrentSteerPriority; }
    }

    public ESteerPriority LastSteerPriority
    {
        get { return _steerPriorityClass.LastSteerPriority; }
    }

    public EEnemySteerDir EnemySteerDir { get; private set; }

    public Vector3 WeaponRootOffset
    {
        get { return Bot.Transform.WeaponRoot - Bot.Position; }
    }

    public bool SteerByPriority(Enemy enemy = null, bool lookRandom = true, bool ignoreRunningPath = false)
    {
        enemy ??= Bot.GoalEnemy;
        if (enemy != null && Bot.Suppression.TurningToBush(enemy, out Vector3 bush))
        {
            LookToPoint(bush);
            return true;
        }

        switch (_steerPriorityClass.GetCurrentSteerPriority(lookRandom, ignoreRunningPath, enemy))
        {
            case ESteerPriority.RunningPath:
                return true;

            case ESteerPriority.Aiming:
                //LookToPoint(Bot.Aim.EndTargetPoint());
                return true;

            case ESteerPriority.ManualShooting:
                LookToPoint(Bot.ManualShoot.ShootPosition);
                return true;

            case ESteerPriority.EnemyVisible:
                LookToEnemy(enemy);
                return true;

            case ESteerPriority.UnderFire:
                LookToUnderFirePos();
                return true;

            case ESteerPriority.LastHit:
                LookToLastHitPos();
                return true;

            case ESteerPriority.EnemyLastKnownLong when HurtAndWaiting(enemy) && _randomLook.TryGlance(out var glance):
                LookToPoint(glance);
                return true;

            case ESteerPriority.EnemyLastKnownLong:
            case ESteerPriority.EnemyLastKnown:
                if (!LookToLastKnownEnemyPosition(enemy))
                {
                    LookToRandomPosition();
                }
                return true;

            case ESteerPriority.HeardThreat:
                HeardSoundSteering.LookToHeardPosition();
                return true;

            case ESteerPriority.RandomLook:
                LookToRandomPosition();
                return true;

            default:
                return false;
        }
    }

    /// <summary>zzap (from SAIN 5.0.0 RC5.2, MIT): a hurt bot with nothing to heal with waits in cover for a long time. It stared at one spot all that time.</summary>
    private bool HurtAndWaiting(Enemy enemy)
    {
        return enemy != null
            && Bot.Decision.CurrentCombatDecision == SAIN.Preset.Shared.Enums.ECombatDecision.SeekCover
            && Bot.Decision.CurrentSelfDecision == SAIN.Preset.Shared.Enums.ESelfActionType.None
            && Bot.Memory.Health.HealthStatus != ETagStatus.Healthy
            && Bot.Cover.CoverInUse != null
            && !Bot.Mover.Moving
            && !Bot.Suppression.IsSuppressed
            && enemy.TimeSinceLastKnownUpdated > 8f;
    }

    public bool LookToLastKnownEnemyPosition(Enemy enemy)
    {
        if (FindLastKnownTarget(enemy, out Vector3 Position))
        {
            LookToPoint(Position);
            return true;
        }
        return false;
    }

    public bool LookToMovingDirection(bool sprint = false)
    {
        var pathFollower = Bot.Mover;
        if (pathFollower.Moving)
        {
            LookToFloorPoint(pathFollower.ActivePath.GetCurrentCorner().Position);
            return true;
        }
        if (BotOwner?.Mover?.HasPathAndNoComplete == true)
        {
            LookToFloorPoint(BotOwner.Mover.CurrentCornerPoint);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Look Directly at point
    /// </summary>
    public void LookToPoint(Vector3 point)
    {
        Vector3 direction = point - Bot.Transform.WeaponRoot;
        _targetLookDirection = direction.normalized;
    }

    /// <summary>
    /// Adds the bots current height to the input position
    /// </summary>
    public void LookToFloorPoint(Vector3 point)
    {
        LookToPoint(point + WeaponRootOffset);
    }

    public void LookToEnemy(Enemy enemy)
    {
        if (enemy != null)
        {
            // In a sight blip, hold on where he was last seen instead of tracking his live position through the wall.
            Vector3? lastSeen = enemy.IsVisible ? null : enemy.KnownPlaces?.LastSeenPlace?.Position;
            LookToPoint((lastSeen ?? enemy.EnemyPosition) + WeaponRootOffset);
        }
    }

    // zzap (user 2026-10-12: "while peeking the muzzle still wobbles left-right-left-right"): when the enemy drops out of
    // sight for a moment mid-fight, the shoot decision is held for up to 1.5 s, but the look switched 2-3 times - his live
    // position, corner pre-aim (+lean to the corner side), last known / wall fix - then snapped back when he reappeared.
    // One window for all of them: shooting / dog-fighting, he was seen under 1.5 s ago -> keep looking where he was.
    public const float SIGHT_BLIP_HOLD = 1.5f;

    public static bool SightBlipHold(Enemy enemy)
    {
        if (enemy == null || enemy.IsVisible || !enemy.Seen || enemy.TimeSinceSeen >= SIGHT_BLIP_HOLD)
        {
            return false;
        }
        var bot = enemy.Bot;
        if (bot == null)
        {
            return false;
        }
        var decision = bot.Decision.CurrentCombatDecision;
        return decision == ECombatDecision.StandAndShoot || decision == ECombatDecision.DogFight
            || SAIN.SAINComponent.Classes.Mover.DiamondStepper.JiggleActive(bot.ProfileId);
    }

    public void LookToRandomPosition()
    {
        Vector3? point = _randomLook.UpdateRandomLook();
        if (point != null)
        {
            LookToPoint(point.Value);
        }
    }

    public float AngleToPointFromLookDir(Vector3 point)
    {
        Vector3 direction = (point - BotOwner.WeaponRoot.position).normalized;
        return Vector3.Angle(_lookDirection, direction);
    }

    public float AngleToDirectionFromLookDir(Vector3 direction)
    {
        return Vector3.Angle(_lookDirection, direction);
    }

    public override void Init()
    {
        HeardSoundSteering.Init();
        base.Init();
    }

    public override void ManualUpdate()
    {
        base.ManualUpdate();
        HeardSoundSteering.ManualUpdate();
    }

    public override void Dispose()
    {
        HeardSoundSteering.Dispose();
        base.Dispose();
    }

    public bool FindLastKnownTarget(Enemy enemy, out Vector3 Result)
    {
        if (enemy == null)
        {
            EnemySteerDir = EEnemySteerDir.NullEnemy_ERROR;
            Result = Vector3.zero;
            return false;
        }
        if (enemy.FindLookPoint(out Vector3 Position, out EEnemySteerDir EnumValue))
        {
            EnemySteerDir = EnumValue;
            Result = Position;
            return true;
        }
        EnemySteerDir = EEnemySteerDir.None;
        Result = Vector3.zero;
        return false;
    }

    private void LookToUnderFirePos()
    {
        if (LookToLastKnownEnemyPosition(Bot.Memory.LastUnderFireEnemy))
        {
            return;
        }
        LookToPoint(Bot.Memory.UnderFireFromPosition + WeaponRootOffset);
    }

    private void LookToLastHitPos()
    {
        var enemyWhoShotMe = _steerPriorityClass.EnemyWhoLastShotMe;
        if (LookToLastKnownEnemyPosition(enemyWhoShotMe))
        {
            return;
        }
        if (enemyWhoShotMe != null)
        {
            var lastShotPos = enemyWhoShotMe.Status.LastShotPosition;
            if (lastShotPos != null)
            {
                LookToPoint(lastShotPos.Value + WeaponRootOffset);
                return;
            }
        }
        LookToRandomPosition();
    }

    internal bool IsLookingAtPoint(Vector3 point, out float dotResult, float dotProductThreshold = 0.66f)
    {
        Vector3 lookDirection = Bot.PlayerComponent.CharacterController.CurrentControlLookDirection;
        Vector3 pointDirection = point - Bot.Transform.WeaponData.WeaponRoot;
        dotResult = Vector3.Dot(lookDirection, pointDirection.normalized);
        return dotResult >= dotProductThreshold;
    }

    internal void TickPlayerSteering()
    {
        // zzap 11-30 (Advanced Movement, optional): while sliding / diving, keep looking where the body faced at the start (the
        // clip was picked against it) - an upper body swung to the enemy mid-slide looked clumsy (user review of in-game GIFs).
        if (SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.TryGetMoveLook(Bot.Player, out Vector3 moveLook))
        {
            PlayerComponent.CharacterController.SetTargetLookDirection(moveLook, BotOwner, Bot);
            return;
        }
        Vector3 dir = _targetLookDirection;
        if (CornerPreAim(out Vector3 preAim))
        {
            dir = preAim;
            // 10/14 (user screenshots, Factory: a bot with the gun up, face on the door frame next to it): the corner it
            // pre-aims at was the frame edge right beside it. Aiming into a wall 0.8 m away is never the angle to hold.
            if (WallRightThere(preAim))
            {
                dir = AvoidWallStare(preAim, true);
            }
        }
        else
        {
            dir = AvoidWallStare(dir);
        }
        bool headDown = ShallHideHeadRunning(dir, out float pitch);
        if (!headDown)
        {
            dir = ClampLookPitch(dir);
        }
        if (headDown)
        {
            Vector3 flat = new(dir.x, 0f, dir.z);
            // Retreat weave: swing the view with the run, like a player moving the mouse left/right while sprinting.
            float yaw = SAIN.SAINComponent.Classes.Tactics.RetreatWeave.LookYaw(Bot);
            if (yaw != 0f)
            {
                flat = Quaternion.AngleAxis(yaw, Vector3.up) * flat;
            }
            if (flat.sqrMagnitude > 0.01f)
            {
                float rad = pitch * Mathf.Deg2Rad;
                dir = flat.normalized * Mathf.Cos(rad) + Vector3.down * Mathf.Sin(rad);
            }
        }
        PlayerComponent.CharacterController.SetTargetLookDirection(dir, BotOwner, Bot);
    }

    // zzap (user 2026-10-12, 15:34 sim screenshot: a bot aiming at the sky for a few seconds): the +-10 deg pitch clamp only
    // covered the tactical look points (pre-aim, wall look, ...). Last-known / heard / under-fire / path-corner looks had
    // none, so an enemy, a sound or a path node a floor up and close by could tilt the gun far up. While the bot isn't
    // aiming at a visible enemy, keep the pitch within +-25 deg; a steep look is logged once per bot per 10 s ([LookUp]).
    private const float MAX_LOOK_PITCH = 25f;
    private float _steepSince = -1f;
    private float _nextSteepLog;

    private Vector3 ClampLookPitch(Vector3 dir)
    {
        if (dir.sqrMagnitude < 0.0001f)
        {
            return dir;
        }
        Enemy enemy = Bot.GoalEnemy;
        if ((enemy != null && enemy.IsVisible) || Bot.Aim.AimStatus != AimStatus.NoTarget)
        {
            _steepSince = -1f;
            return dir;
        }
        Vector3 n = dir.normalized;
        float pitch = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg;
        if (pitch > 35f)
        {
            if (_steepSince < 0f)
            {
                _steepSince = Time.time;
            }
            else if (Time.time - _steepSince > 0.3f && Time.time > _nextSteepLog)
            {
                _nextSteepLog = Time.time + 10f;
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("look.steepUp");
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                    $"[LookUp] [{Bot.name}] look {pitch:0} deg up for 0.3 s+ (steer {CurrentSteerPriority}, decision {Bot.Decision.CurrentCombatDecision}) - clamped to {MAX_LOOK_PITCH:0}");
            }
        }
        else
        {
            _steepSince = -1f;
        }
        if (Mathf.Abs(pitch) <= MAX_LOOK_PITCH)
        {
            return dir;
        }
        Vector3 flat = new(n.x, 0f, n.z);
        if (flat.sqrMagnitude < 0.0001f)
        {
            flat = Bot.Transform.LookDirection;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f)
            {
                return dir;
            }
        }
        float rad = Mathf.Sign(pitch) * MAX_LOOK_PITCH * Mathf.Deg2Rad;
        return (flat.normalized * Mathf.Cos(rad) + Vector3.up * Mathf.Sin(rad)) * dir.magnitude;
    }

    // zzap: don't stare at a wall (field screenshot 2026-10-09: a bot crouched with its face on a flat wall, "peeking" at an
    // enemy behind it). Against an enemy it can't see, a bot turns to the enemy's last known position, straight through
    // whatever is in between. When that look ray hits something within 1.2m of the eyes, look instead at the corner the
    // enemy would come round (SAIN's blind corner on the path to him) if that is open, else at the open direction closest
    // to the enemy (+-20..90 deg, level). Re-checked every 0.25s; never while the enemy is visible or the bot is aiming.
    private const float WALL_STARE_DISTANCE = 1.2f;
    private const float WALL_STARE_DISTANCE_STILL = 4f;
    private static readonly float[] _wallYawSteps = { 20f, -20f, 40f, -40f, 60f, -60f, 90f, -90f };
    private float _nextWallCheck;
    private Vector3? _wallLook;
    private float _nextWallCount;
    // Sticky choice (user 2026-10-09: "while peeking, the muzzle keeps twitching left-right toward where it looks"): re-picking
    // every 0.25s flipped between +20 and -20 deg whenever the lean moved the eyes a little and the first ray got blocked.
    // A picked direction is kept while it stays open (and at least 1.2s); a new pick prefers the side of the last one.
    private Vector3? _wallKept;
    private float _wallKeptUntil;
    private float _wallKeptSide;
    private int _wallClearChecks;

    private const float WALL_IN_FACE = 0.8f;
    private float _nextCloseWallCheck;
    private bool _closeWall;

    /// <summary>The look / aim ray hits something within 0.8 m of the eyes (checked every 0.25 s).</summary>
    private bool WallRightThere(Vector3 dir)
    {
        if (Time.time >= _nextCloseWallCheck)
        {
            _nextCloseWallCheck = Time.time + 0.25f;
            _closeWall = dir.sqrMagnitude > 0.01f
                && Physics.Raycast(Bot.Transform.EyePosition, dir.normalized, WALL_IN_FACE, LayersMaskController.HighPolyWithTerrainMask);
        }
        return _closeWall;
    }

    /// <param name="force">10/14: also while pre-aiming a corner / aiming - only called when the wall is right in the face.</param>
    private Vector3 AvoidWallStare(Vector3 dir, bool force = false)
    {
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        Enemy enemy = Bot.GoalEnemy;
        // 10/14: aiming no longer blocks the fix when the aim line hits a wall right in the face (gun up into the frame)
        bool aimingBlocks = !force && Bot.Aim.AimStatus != AimStatus.NoTarget && !WallRightThere(dir);
        if (settings == null || !settings.WallLookFix || enemy == null || enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 0.5f)
            || SightBlipHold(enemy) || aimingBlocks || _headDown)
        {
            _wallLook = null;
            _wallKept = null;
            return dir;
        }
        if (Time.time < _nextWallCheck)
        {
            return _wallLook ?? dir;
        }
        _nextWallCheck = Time.time + 0.25f;
        _wallLook = null;
        Vector3 eye = Bot.Transform.EyePosition;
        int mask = LayersMaskController.HighPolyWithTerrainMask;
        // 10/14 sim F8 mark #9 (user: "facing a wall, aiming at whom?"): holding still in cover the bot stared at the enemy's
        // last known spot through a wall 3.7 m away. Standing still, a wall within 4 m counts too (moving: 1.2 m).
        float stareDist = Bot.Player.Velocity.magnitude < 0.5f ? WALL_STARE_DISTANCE_STILL : WALL_STARE_DISTANCE;
        if (dir.sqrMagnitude < 0.01f || !Physics.Raycast(eye, dir.normalized, stareDist, mask))
        {
            // A lean or a step moves the eyes ~0.3 m at a corner edge, so the straight ray clears for one check and is
            // blocked the next - the kept side look went off and on every 0.25 s (not counted as a flip). Drop it only
            // after two clear checks in a row.
            if (_wallKept != null && ++_wallClearChecks < 2)
            {
                _wallLook = _wallKept;
                return _wallLook.Value;
            }
            _wallKept = null;
            _wallClearChecks = 0;
            return dir;
        }
        _wallClearChecks = 0;
        // keep the last pick while it is still open - no re-pick, no flip
        if (_wallKept != null && (Time.time < _wallKeptUntil || !Physics.Raycast(eye, _wallKept.Value, 3f, mask)))
        {
            _wallLook = _wallKept;
            return _wallLook.Value;
        }
        string how = "none";
        // 1) the corner he'd appear from
        Vector3? corner = enemy.VisiblePathPoint;
        if (corner != null)
        {
            Vector3 toCorner = corner.Value + Vector3.up * 1.3f - eye;
            float dist = toCorner.magnitude;
            if (dist > 1.5f && !Physics.Raycast(eye, toCorner / dist, Mathf.Min(dist, 4f), mask))
            {
                _wallLook = (ClampPitch(eye, eye + toCorner, dir) - eye).normalized; // ClampPitch returns a point
                how = "corner";
            }
        }
        // 2) nearest open direction toward the enemy, level
        if (_wallLook == null)
        {
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude > 0.01f)
            {
                flat.Normalize();
                foreach (float step in _wallYawSteps)
                {
                    // same side as the last pick first (steps come in +/- pairs)
                    float yaw = _wallKeptSide < 0f ? -step : step;
                    Vector3 test = Quaternion.AngleAxis(yaw, Vector3.up) * flat;
                    if (!Physics.Raycast(eye, test, 3f, mask))
                    {
                        _wallLook = test;
                        how = "open";
                        break;
                    }
                }
            }
        }
        if (_wallLook != null)
        {
            float side = Vector3.SignedAngle(new Vector3(dir.x, 0f, dir.z), new Vector3(_wallLook.Value.x, 0f, _wallLook.Value.z), Vector3.up);
            if (_wallKept != null && _wallKeptSide != 0f && Mathf.Sign(side) != Mathf.Sign(_wallKeptSide))
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("look.wallFix.flip"); // should stay rare now
            }
            _wallKept = _wallLook;
            _wallKeptUntil = Time.time + 1.2f;
            _wallKeptSide = side == 0f ? 1f : side;
        }
        if (Time.time > _nextWallCount && SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
        {
            _nextWallCount = Time.time + 3f;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"look.wallFix.{how}");
        }
        return _wallLook ?? dir;
    }

    // zzap: corner pre-aim (2026-09-29 field report: bots opened a door / rounded a corner with half the body out and only
    // then turned toward the player - an easy kill for someone holding it). Moving toward a known enemy out of sight:
    // within 6m of the corner/doorway he'd appear from (SAIN's blind corner on the path to him), stop sprinting, aim at
    // that corner at chest height and hold the lean to its side, so the first thing out is the muzzle on the angle and as
    // little body as possible.
    private float _nextPreAimLog;

    private bool CornerPreAim(out Vector3 direction)
    {
        direction = default;
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        Enemy enemy = Bot.GoalEnemy;
        if (settings == null || !settings.CornerPreAim || enemy == null || enemy.IsVisible || !(enemy.Seen || enemy.Heard))
        {
            return false;
        }
        // Not for a sight blip mid-fight (that's the look hold above), and not again within 1 s of seeing him - pre-aim is
        // for walking up on a hidden enemy (10/12 sim: 56 of 58 pre-aims in shoot / dog-fight came 0-1 s after losing sight).
        if (SightBlipHold(enemy) || (enemy.Seen && enemy.TimeSinceSeen < 1f))
        {
            return false;
        }
        if (enemy.TimeSinceLastKnownUpdated > 30f || _headDown || Bot.BotOwner.Medecine?.Using == true)
        {
            return false;
        }
        var decision = Bot.Decision.CurrentCombatDecision;
        if (decision == ECombatDecision.AvoidGrenade || decision == ECombatDecision.Retreat || decision == ECombatDecision.RunAway
            || decision == ECombatDecision.DoorTactic)
        {
            return false;
        }
        if (Bot.Player.Velocity.magnitude < 0.5f)
        {
            return false;
        }
        Vector3? cornerOpt = enemy.VisiblePathPoint;
        if (cornerOpt == null)
        {
            return false;
        }
        Vector3 corner = cornerOpt.Value;
        float dist = (corner - Bot.Position).magnitude;
        if (dist > 6f || dist < 0.6f)
        {
            return false;
        }
        if (Bot.Mover.Running)
        {
            Bot.Mover.ActivePath?.RequestEndSprint(ESprintUrgency.None, "corner pre-aim");
        }
        var side = Bot.Mover.Lean.FindLeanFromBlindCornerAngle(enemy);
        if (side != SAIN.Preset.Shared.Enums.LeanSetting.None)
        {
            Bot.Mover.Lean.FastLean(side);
            Bot.Mover.Lean.HoldLean(0.3f);
        }
        Vector3 target = PastCorner(Bot.Transform.WeaponRoot, corner, enemy.KnownPlaces.LastKnownPosition, Bot.Transform.LookDirection);
        direction = (target - Bot.Transform.WeaponRoot).normalized;
        if (Time.time > _nextPreAimLog)
        {
            _nextPreAimLog = Time.time + 5f;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("corner.preAim");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                $"[PreAim] [{Bot.name}] {decision}: corner {dist:0.0}m toward {enemy.EnemyPlayer?.Profile?.Nickname} (known {enemy.TimeSinceLastKnownUpdated:0}s ago) -> aim at it, lean {side}");
        }
        return true;
    }

    /// <summary>
    /// zzap: keep a tactical look point (corner pre-aim, freeze corner watch, prefire) within +-25 deg of level. The
    /// enemy's next path corner is often on a staircase or a platform right next to the bot, and aiming at "corner +
    /// 1.3m" from 1-2m away made bots stare at the ceiling / sky while clearing (field 2026-09-29, Factory ground floor).
    /// A player checks a corner at head height; to cover a staircase he tilts a little, never straight up.
    /// 10 deg (was 25 - 3rd sim screenshots: crouched bots entering corners/doors with the muzzle pointing up).
    /// </summary>
    public static Vector3 ClampPitch(Vector3 from, Vector3 target, Vector3 forward, float maxDeg = 10f)
    {
        Vector3 d = target - from;
        Vector3 flat = new(d.x, 0f, d.z);
        float h = flat.magnitude;
        if (h < 0.3f)
        {
            // Right under / over the point: nothing sensible to aim at up there - keep looking ahead, level.
            Vector3 f = new(forward.x, 0f, forward.z);
            return from + (f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward) * 2f;
        }
        float maxRise = Mathf.Max(h, 1.5f) * Mathf.Tan(maxDeg * Mathf.Deg2Rad);
        return new Vector3(target.x, from.y + Mathf.Clamp(d.y, -maxRise, maxRise), target.z);
    }

    /// <summary>
    /// zzap: where to hold the gun when checking a corner - not the corner point itself (that is the wall edge: 3rd sim
    /// screenshot, a bot aiming into the wall from 1m) but the space just past it, toward where the enemy was: corner +
    /// up to 2m toward his last known position, at chest height, then kept level (ClampPitch).
    /// </summary>
    public static Vector3 PastCorner(Vector3 weaponRoot, Vector3 corner, Vector3? enemyPos, Vector3 forward)
    {
        Vector3 p = corner;
        if (enemyPos != null)
        {
            Vector3 d = enemyPos.Value - corner;
            d.y = 0f;
            float len = d.magnitude;
            if (len > 0.5f)
            {
                p = corner + d / len * Mathf.Min(1f, len);
            }

            // 9th sim, user: "holding a door/corner the muzzle hugs the wall". With the enemy behind the wall, corner ->
            // enemy runs ALONG the wall, so the aim line grazed the wall edge. A player holds the angle a little off the
            // edge, into the open side the enemy steps out to: push the point sideways from the bot->corner line, toward
            // the enemy's side, by ~30% of the distance to the corner (0.6-1.5m) - about 17 degrees off the edge.
            Vector3 v = corner - weaponRoot;
            v.y = 0f;
            Vector3 e = enemyPos.Value - weaponRoot;
            e.y = 0f;
            float dist = v.magnitude;
            if (dist > 0.5f)
            {
                float cross = v.x * e.z - v.z * e.x;
                if (Mathf.Abs(cross) > 0.01f)
                {
                    Vector3 left = new Vector3(-v.z, 0f, v.x) / dist;
                    Vector3 open = cross > 0f ? left : -left;
                    float ratio = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat?.CornerHoldAimOffset ?? 0.3f;
                    if (ratio > 0.001f)
                    {
                        p += open * Mathf.Clamp(dist * ratio, 0.6f, 1.5f);
                    }
                }
            }
        }
        return ClampPitch(weaponRoot, p + Vector3.up * 1.3f, forward);
    }

    public bool HeadDownActive
    {
        get { return _headDown; }
    }

    // zzap: players running away under fire (back to the enemy) look at the floor while they sprint - the head drops and
    // is a much smaller target from behind (user tip, live servers). Bots now do the same while sprinting away from an
    // enemy that sees them or shot at them in the last 3s. F6: General > Close Combat (zzap) > Retreat Head Down.
    private bool _headDown;
    private float _headDownUntil;

    // zzap (2026-10-04, user: the head nodded in time with the retreat zig-zag - the point of Head Down is that the
    // shooter behind never gets the head while the bot shows him its back). Two things blinked it off on every swing:
    // the "back to the enemy" angle was measured on the bearing to the next path corner, which swings 15-20 deg when the
    // weave carries the bot 1-2m sideways near a corner, and the path's own corner check (45 deg between view and
    // corner; the weave already turns the view 30) can cancel the sprint for a few frames. Measure on the straight path
    // leg instead (it doesn't move with the weave), keep a 10 deg margin once down (never past side-on), and ride out
    // sprint gaps of up to 0.3s inside a run to cover while still moving at running speed. A real stop (cover reached,
    // door slowdown, stamina, stopping to fight back) still lifts the head.
    private const float HEAD_DOWN_ANGLE_MARGIN = 10f;
    private const float HEAD_DOWN_SPRINT_GAP = 0.3f;
    private const float HEAD_DOWN_GAP_MIN_SPEED = 2.5f;
    private Vector3 _runHeading;
    private float _runHeadingTime = -1f;
    private float _lastSprintTime = -1f;
    private bool _steadiedThisRun;
    private bool _sprintGapThisRun;

    /// <summary>Direction of the path leg being sprinted (previous corner -> current corner), set by
    /// BotPathData right before it ticks the steering.</summary>
    public void SetRunHeading(Vector3 heading)
    {
        _runHeading = heading;
        _runHeadingTime = Time.time;
    }

    private bool ShallHideHeadRunning(Vector3 lookDir, out float pitch)
    {
        pitch = 0f;
        bool result = false;
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        Enemy enemy = Bot.GoalEnemy;
        float now = Time.time;
        bool sprinting = Bot.Player.IsSprintEnabled;
        if (sprinting)
        {
            _lastSprintTime = now;
        }
        // Only a blink inside a run away: still a cover/retreat decision and the sprint path steered within 0.15s. A bot
        // that stops to fight back lifts the head at once (no aim delay).
        bool sprintGap = !sprinting && _headDown && now - _lastSprintTime < HEAD_DOWN_SPRINT_GAP
            && now - _runHeadingTime < 0.15f
            && Bot.Decision?.CurrentCombatDecision is ECombatDecision.SeekCover or ECombatDecision.Retreat or ECombatDecision.RunAway
            && Bot.Player.Velocity.sqrMagnitude > HEAD_DOWN_GAP_MIN_SPEED * HEAD_DOWN_GAP_MIN_SPEED;
        bool running = sprinting || sprintGap;
        if (settings != null && settings.RetreatHeadDown && enemy != null && running)
        {
            float lastShot = enemy.Status.TimeLastShotAtMe;
            bool exposed = enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 2f) || (lastShot > 0f && Time.time - lastShot < 3f);
            // User: keep it up the whole way to cover, not just the moment he's shooting. Once started, a run to cover /
            // retreat keeps it until the bot gets there (enemy seen or shooting in the last 10s).
            var decision = Bot.Decision.CurrentCombatDecision;
            bool runningToCover = (decision == ECombatDecision.SeekCover || decision == ECombatDecision.Retreat || decision == ECombatDecision.RunAway)
                && Bot.Cover.CoverInUse == null
                && ((enemy.Seen && enemy.TimeSinceSeen < 10f) || (lastShot > 0f && Time.time - lastShot < 10f));
            if ((exposed || (runningToCover && _headDown)) && enemy.RealDistance < settings.RetreatHeadDownMaxDistance)
            {
                Vector3 toEnemy = enemy.EnemyPosition - Bot.Position;
                toEnemy.y = 0f;
                Vector3 heading = now - _runHeadingTime < 0.25f && _runHeading.sqrMagnitude > 0.01f ? _runHeading : lookDir;
                Vector3 flatLook = new(heading.x, 0f, heading.z);
                float baseLimit = runningToCover ? 90f : 110f;
                // The margin never goes past side-on (90): with the enemy ahead of the shoulder line the back isn't shown.
                float limit = _headDown ? Mathf.Max(90f, baseLimit - HEAD_DOWN_ANGLE_MARGIN) : baseLimit;
                result = toEnemy.sqrMagnitude > 0.01f && flatLook.sqrMagnitude > 0.01f && Vector3.Angle(flatLook, toEnemy) > limit;
                if (result && _headDown && !_steadiedThisRun && SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
                {
                    // The old check (bearing to the corner, no margin) would have lifted the head here.
                    Vector3 bearing = new(lookDir.x, 0f, lookDir.z);
                    if (bearing.sqrMagnitude > 0.01f && Vector3.Angle(bearing, toEnemy) <= baseLimit)
                    {
                        _steadiedThisRun = true;
                        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("retreat.headDownSteadied");
                    }
                }
            }
        }
        // Keep it at least 0.8s once started - at 40 deg for a split second it wasn't noticeable (field report).
        if (!result && _headDown && now < _headDownUntil && running && settings != null)
        {
            result = true;
        }
        if (result && sprintGap && !_sprintGapThisRun)
        {
            _sprintGapThisRun = true;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("retreat.headDownSprintGap");
        }
        if (result)
        {
            pitch = settings.RetreatHeadDownPitch;
            if (!_headDown)
            {
                _headDownUntil = now + 0.8f;
                _steadiedThisRun = false;
                _sprintGapThisRun = false;
            }
        }
        if (result != _headDown)
        {
            _headDown = result;
            if (result)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("retreat.headDown");
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                    $"[HeadDown] [{Bot.name}] sprinting away from {enemy.EnemyPlayer?.Profile?.Nickname} ({enemy.RealDistance:0}m) -> looking {pitch:0} deg down"
                );
            }
        }
        return result;
    }

    private Vector3 _targetLookDirection = Vector3.forward;

    public HeardSoundSteeringClass HeardSoundSteering { get; }
    private readonly RandomLookClass _randomLook;
    private readonly SteerPriorityClass _steerPriorityClass;

    private Vector3 _lookDirection
    {
        get { return Bot.LookDirection; }
    }
}
