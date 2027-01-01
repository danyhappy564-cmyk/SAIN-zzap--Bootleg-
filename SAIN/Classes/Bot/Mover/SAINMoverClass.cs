using SAIN.Helpers;
using System;
using EFT;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Models.PlayerData;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Mover;

public class SAINMoverClass : BotComponentClassBase, IBotPathFinder
{
    public IBotPathData ActivePath
    {
        get { return _activePath; }
    }

    public bool Moving
    {
        get { return _activePath != null && _activePath.Moving; }
    }

    public bool Running
    {
        get { return _activePath != null && _activePath.Running; }
    }

    public bool Crawling
    {
        get { return _activePath != null && _activePath.Crawling; }
    }

    public event Action<OperationResult, IBotPathData> OnPathComplete;

    public event Action<BotPathCorner, int, int> OnPathCornerSet;

    public event Action<BotPathCorner, int, int> OnPathCornerComplete;

    public SAINMoverClass(BotComponent bot)
        : base(bot)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
        BlindFire = new BlindFireController(bot);
        Lean = new LeanClass(bot);
        Prone = new ProneClass(bot);
        Pose = new PoseClass(bot);
        DogFight = new DogFight(bot);
        _preparedPath1 = new BotPathDataManual(bot, this);
        _preparedPath2 = new BotPathDataManual(bot, this);
    }

    public override void ManualUpdate()
    {
        Pose.ManualUpdate();
        Lean.ManualUpdate();
        BlindFire.ManualUpdate();

        if (!Bot.SAINLayersActive)
        {
            DropLeftoverPath();
        }
        else
        {
            _layersOffSince = -1f;
#if DEBUG
            if (Bot.CurrentAction == null)
            {
                Logger.LogWarning($"[{Bot.name}] No current action set, cannot update movement and steering!.");
            }
#endif
            Bot.CurrentAction?.UpdateMovement();
            if (ReturnToNavMesh() || Bot.DoorOpener.Detour.Tick(Time.time) || !CheckTickPath())
            {
                Bot.CurrentAction?.OnSteeringTicked();
                Bot.Steering.TickPlayerSteering();
            }
        }
        UpdateStance(Time.time);
        base.ManualUpdate();
    }

    private const float LEFTOVER_PATH_TIME = 0.5f;
    private float _layersOffSince = -1f;

    // Stop() only asks for a cancel, and the cancel is carried out while the path is ticked. Nothing ticks it once no SAIN
    // layer is active, so the path of the last fight stayed "Moving" for as long as the bot patrolled: the stuck watchdog
    // took a bot resting at a patrol point for a stuck one and made it jump or hop along the old path (12-22 game sim,
    // Lighthouse: 12 times in 4 min, all "0m to go (bsg)"). The short wait keeps a path alive while SAIN swaps layers.
    private void DropLeftoverPath()
    {
        float time = Time.time;
        if (_layersOffSince < 0f)
        {
            _layersOffSince = time;
        }
        if (_activePath == null || time - _layersOffSince < LEFTOVER_PATH_TIME || time - _activePath.TimeStarted < LEFTOVER_PATH_TIME)
        {
            return;
        }
        _activePath.End("no SAIN layer");
    }

    private const float OFF_NAVMESH_GRACE_TIME = 0.5f;
    private const float OFF_NAVMESH_DIRECT_TIME = 1.75f;
    private const float OFF_NAVMESH_GIVE_UP_TIME = 3f;
    private const float OFF_NAVMESH_MIN_PROGRESS = 0.2f;

    // zzap Rebuild (SAIN rc2 a24f30ac)
    // A bot that has left the navmesh cannot get a path, so it walks straight back
    private bool ReturnToNavMesh()
    {
        var navData = Bot.Transform.NavData;
        if (navData.IsOnNavMesh)
        {
            _offNavMeshSince = -1f;
            return false;
        }

        float time = Time.time;
        if (_offNavMeshSince < 0f)
        {
            _offNavMeshSince = time;
            _returnStartDistance = -1f;
            _returnToLastSpot = false;
        }

        float offFor = time - _offNavMeshSince;
        if (offFor > OFF_NAVMESH_GIVE_UP_TIME)
        {
            // The way back can be blocked. The bot's action gets a moment, then the walk back starts over.
            _offNavMeshSince = -1f;
            return false;
        }

        if (offFor < OFF_NAVMESH_GRACE_TIME)
        {
            return false;
        }

        Vector3 target = navData.PathStart;
        Vector3 toTarget = target - Bot.Position;
        toTarget.y = 0f;
        float distance = toTarget.magnitude;
        if (_returnStartDistance < 0f)
        {
            _returnStartDistance = distance;
        }

        // The closest navmesh can be up a ledge or behind a rail, so the spot the bot left it from is tried next
        if (
            offFor > OFF_NAVMESH_DIRECT_TIME
            && _returnStartDistance - distance < OFF_NAVMESH_MIN_PROGRESS
            && navData.TimeLastOnNavMesh > 0f
        )
        {
            _returnToLastSpot = true;
        }

        if (_returnToLastSpot)
        {
            target = navData.LastOnNavMeshPosition;
        }

        Bot.PlayerComponent.CharacterController.SetTargetMoveDirection(target - Bot.Position, target, Bot.PlayerComponent, 0.33f, 1.33f);
        return true;
    }

    private float _offNavMeshSince = -1f;
    private float _returnStartDistance = -1f;
    private bool _returnToLastSpot;

    private bool CheckTickPath()
    {
        if (_activePath == null)
        {
            return false;
        }
        if (_activePath.PathRecalcRequested && !_activePath.CancelRequested)
        {
            _activePath.PathRecalcRequested = false;
            if (!TriggerRecalcPath())
            {
#if DEBUG
                Logger.LogWarning("Failed to recalculate path, cancelling active path.");
#endif
                _activePath.Cancel();
                return false;
            }
        }
        _activePath.TickPath(Time.fixedDeltaTime, Time.time);
        return true;
    }

    public DogFight DogFight { get; private set; }

    public void PathComplete(OperationResult result, IBotPathData pathData)
    {
        OnPathComplete?.Invoke(result, pathData);

        // We are swapping between two preallocated paths, so we need to check which one is active and check if the other one is prepared.
        if (pathData == _preparedPath1)
        {
            //Logger.LogDebug($"[{Bot.name}] Path 1 Completed");
            if (!_disposing && _preparedPath2.Status == EBotMoveStatus.ReadyToMove)
            {
                //Logger.LogDebug($"[{Bot.name}] Path 2 Started");
                _activePath = _preparedPath2;
                _activePath.Start();
            }
            else
            {
                _activePath = null;
            }
        }
        else if (pathData == _preparedPath2)
        {
            //Logger.LogDebug($"[{Bot.name}] Path 2 Completed");
            if (!_disposing && _preparedPath1.Status == EBotMoveStatus.ReadyToMove)
            {
                //Logger.LogDebug($"[{Bot.name}] Path 1 Started");
                _activePath = _preparedPath1;
                _activePath.Start();
            }
            else
            {
                _activePath = null;
            }
        }
        else
        {
            Logger.LogError($"[{Bot.name}] what"); // This should never happen, but if it does...
        }
    }

    private BotPathDataManual _activePath;
    private readonly BotPathDataManual _preparedPath1;
    private readonly BotPathDataManual _preparedPath2;

    public bool RunToPoint(
        Vector3 point,
        bool mustHaveCompletePath = true,
        float reachDist = -1,
        ESprintUrgency urgency = ESprintUrgency.Low,
        bool checkSameWay = true
    )
    {
        if (reachDist <= 0)
        {
            reachDist = BASE_DESTINATION_REACH_DIST;
        }

        if ((point - Bot.Transform.NavData.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if ((point - Bot.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if (checkSameWay && TryUpdatePath(point))
        {
            if (!_activePath.WantToSprint)
            {
                _activePath.RequestStartSprint(urgency, "path updated");
            }
            _activePath.SetDestinationReachDistance(reachDist);
            return true;
        }

        if (Bot.Mover.CanGoToPoint(point, out NavMeshPath path, mustHaveCompletePath))
        {
            TriggerNewMove(path.corners, point, true, urgency, path);
            _activePath.SetDestinationReachDistance(reachDist);
            _activePath.PathStatus = path.status;
            return true;
        }
        return false;
    }

    public bool RunToPointByWay(
        NavMeshPath path,
        bool mustHaveCompletePath = true,
        float reachDist = -1,
        ESprintUrgency urgency = ESprintUrgency.Low,
        bool checkSameWay = true
    )
    {
        if (path == null)
        {
            return false;
        }

        if (path.status == NavMeshPathStatus.PathInvalid)
        {
            return false;
        }

        if (mustHaveCompletePath && path.status != NavMeshPathStatus.PathComplete)
        {
            return false;
        }

        Vector3[] pathCorners = path.corners;
        if (pathCorners.Length <= 1)
        {
            return false;
        }

        Vector3 lastCorner = pathCorners[pathCorners.Length - 1];
        if (reachDist <= 0)
        {
            reachDist = BASE_DESTINATION_REACH_DIST;
        }

        if ((lastCorner - Bot.Transform.NavData.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if ((lastCorner - Bot.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if (checkSameWay && TryUpdatePath(lastCorner))
        {
            if (!_activePath.WantToSprint)
            {
                _activePath.RequestStartSprint(urgency, "path updated");
            }

            _activePath.SetDestinationReachDistance(reachDist);
            return true;
        }
        TriggerNewMove(path.corners, lastCorner, true, urgency, path);
        _activePath.SetDestinationReachDistance(reachDist);
        return true;
    }

    private const float BASE_DESTINATION_REACH_DIST = 0.5f;

    public bool WalkToPoint(Vector3 point, bool mustHaveCompletePath = true, float reachDist = -1, bool checkSameWay = true)
    {
        if (reachDist <= 0)
        {
            reachDist = BASE_DESTINATION_REACH_DIST;
        }

        if ((point - Bot.Transform.NavData.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if ((point - Bot.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if (checkSameWay && TryUpdatePath(point))
        {
            if (_activePath.WantToSprint)
            {
                _activePath.RequestEndSprint(ESprintUrgency.None, "path updated");
            }

            return true;
        }
        if (Bot.Mover.CanGoToPoint(point, out NavMeshPath path, mustHaveCompletePath))
        {
            TriggerNewMove(path.corners, point, false, ESprintUrgency.None, path);
            _activePath.SetDestinationReachDistance(reachDist);
            _activePath.PathStatus = path.status;
            return true;
        }
        return false;
    }

    public bool WalkToPointByWay(NavMeshPath path, bool mustHaveCompletePath = true, float reachDist = -1, bool checkSameWay = true)
    {
        if (path == null)
        {
            return false;
        }

        if (path.status == NavMeshPathStatus.PathInvalid)
        {
            return false;
        }

        if (mustHaveCompletePath && path.status == NavMeshPathStatus.PathPartial)
        {
            return false;
        }

        Vector3[] pathCorners = path.corners;
        if (pathCorners.Length <= 1)
        {
            return false;
        }

        Vector3 lastCorner = pathCorners[pathCorners.Length - 1];
        if (reachDist <= 0)
        {
            reachDist = BASE_DESTINATION_REACH_DIST;
        }

        if ((lastCorner - Bot.Transform.NavData.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if ((lastCorner - Bot.Position).sqrMagnitude <= reachDist * reachDist)
        {
            return true;
        }

        if (checkSameWay && TryUpdatePath(lastCorner))
        {
            if (_activePath.WantToSprint)
            {
                _activePath.RequestEndSprint(ESprintUrgency.None, "path updated");
            }
            return true;
        }

        TriggerNewMove(pathCorners, lastCorner, false, ESprintUrgency.None, path);
        _activePath.SetDestinationReachDistance(reachDist);
        return true;
    }

    private bool TryUpdatePath(Vector3 point)
    {
        return _preparedPath1.TryUpdatePath(point) || _preparedPath2.TryUpdatePath(point);
    }

    private void TriggerNewMove(Vector3[] pathCorners, Vector3 point, bool shallSprint, ESprintUrgency urgency, NavMeshPath path)
    {
        if (_activePath != null)
        {
            _activePath.Cancel();
            if (_activePath == _preparedPath1)
            {
                _preparedPath2.Initialize(Bot.NavMeshPosition, point, shallSprint, urgency, pathCorners, path);
            }
            else
            {
                _preparedPath1.Initialize(Bot.NavMeshPosition, point, shallSprint, urgency, pathCorners, path);
            }
            return;
        }
        _activePath = _preparedPath1;
        _activePath.Initialize(Bot.NavMeshPosition, point, shallSprint, urgency, pathCorners, path);
        _activePath.Start();
    }

    private bool TriggerRecalcPath()
    {
        if (_activePath == null)
        {
            return false;
        }

        if (_activePath.WantToSprint)
        {
            // zzap (SAIN 5.0.0 RC5.2 #84): the destination has not changed, so the same way check kept the very path it is stuck on.
            return RunToPoint(_activePath.Destination, true, -1, _activePath.SprintUrgency, false);
        }

        return WalkToPoint(_activePath.Destination, true, -1, false);
    }

    private bool WantsPatrolStance()
    {
        // zzap: not for 25s after a fight - SAIN lowered the gun the moment the goal enemy was gone (i.e. right after the kill),
        // so bots stood there gun down while his friends were still around (field 2026-09-29).
        return !Player.MovementContext.IsSprintEnabled
            && Bot.GoalEnemy == null
            && Bot.Decision.TimeSinceCombatLayer > 25f
            && (BotOwner.Mover.CurrentState != EBotMoverState.NearDoor && !BotOwner.DoorOpener.Interacting) // Door interact animations won't play
            && (Il2.Is<Player.FirearmController>(Player.HandsController, out var fireCont)
                && !fireCont.IsInRemoveOperation() // Gets stuck indefinitely in operation
                // zzap (SAIN 5.0.0-rc4 by Chazut): a reload or weapon check that began with the gun lowered cannot finish. Raise it.
                && !fireCont.IsInReloadOperation()
                && !InWeaponCheck(fireCont));
    }

    // zzap (SAIN 5.0.0-rc4 by Chazut and ArchangelWTF): a magazine or chamber check started with the gun lowered never gets the
    // animation event that ends it ("UtilityOperationEvent not found", 2.5 s of busy hands, again at every later check). So a
    // check waits until the gun is up and the animator has settled, and the gun stays up until it is over.
    private const float WEAPON_CHECK_SETTLE_TIME = 0.6f;
    private const float WEAPON_CHECK_HOLD_TIME = 2f;
    private static readonly int LeftActionStart = Animator.StringToHash("Hands.L ACTIONS START");
    private static readonly int ReloadIn = Animator.StringToHash("Hands.RELOAD IN");
    private float _nextWeaponCheckProbe;
    private float _holdPatrolStanceUntil;
    private float _patrolDroppedForCheckAt = -100f;

    /// <summary>True when a weapon check can start now. With the gun lowered it raises it first and answers false until settled.</summary>
    public bool ReadyForWeaponCheck()
    {
        float now = Time.time;
        if (now < _nextWeaponCheckProbe || now - _patrolDroppedForCheckAt < WEAPON_CHECK_SETTLE_TIME)
        {
            return false;
        }
        if (Il2.Is<Player.FirearmController>(Player.HandsController, out var gun))
        {
            var animator = gun._weaponPrefab?._animator;
            if (animator != null && animator.enabled && animator.layerCount > 0)
            {
                int state = animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
                if (state == LeftActionStart || state == ReloadIn)
                {
                    _nextWeaponCheckProbe = now + WEAPON_CHECK_SETTLE_TIME;
                    return false;
                }
            }
        }
        MovementContext movementContext = Player.MovementContext;
        if (movementContext == null)
        {
            return true;
        }
        _holdPatrolStanceUntil = now + WEAPON_CHECK_HOLD_TIME;
        if (movementContext._isInPatrol)
        {
            movementContext.SetPatrol(false);
            _patrolDroppedForCheckAt = now;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("weaponCheck.raisedGun");
            return false;
        }
        return true;
    }

    private static bool InWeaponCheck(Player.FirearmController firearm) =>
        Il2.Is<Player.FirearmController.UtilityOperation>(firearm.CurrentHandsOperation);

    private bool CanSetPatrol()
    {
        if (Time.time < _holdPatrolStanceUntil)
        {
            return false;
        }

        if (BotOwner.WeaponManager?.Reload?.Reloading == true)
        {
            return false;
        }

        if (BotOwner.Medecine?.Using == true)
        {
            return false;
        }

        // Credit to Fontaine, these checks are taken from realism mod's code.
        if (
            Il2.Is<Player.FirearmController>(Player.HandsController, out var firearmController)
            && !firearmController.IsAiming
            && !firearmController.IsInReloadOperation()
            && !firearmController.IsInventoryOpen()
            && !firearmController.IsInInteractionStrictCheck()
            && !firearmController.IsInSpawnOperation()
            && !firearmController.IsHandsProcessing()
        )
        {
            return true;
        }
        return false;
    }

    public override void Dispose()
    {
        _disposing = true;
        _preparedPath1?.Dispose();
        _preparedPath2?.Dispose();
        base.Dispose();
    }

    private bool _disposing;

    public BlindFireController BlindFire { get; private set; }
    public LeanClass Lean { get; private set; }
    public PoseClass Pose { get; private set; }
    public ProneClass Prone { get; private set; }

    public bool CrawlToPoint(Vector3 point, bool mustHaveCompletePath = true)
    {
        throw new NotImplementedException();
    }

    public bool CanGoToPoint(Vector3 point, out NavMeshPath path, bool mustHaveCompletePath = true, float navSampleRange = 0.5f)
    {
        var navData = Bot.Transform.NavData;
        if (!navData.IsOnNavMesh)
        {
            path = null;
            return false;
        }
        if (NavMesh.SamplePosition(point, out NavMeshHit targetHit, navSampleRange, -1))
        {
            path = new NavMeshPath();
            if (NavMesh.CalculatePath(navData.PathStart, targetHit.position, -1, path) && path.corners.Length > 1)
            {
                if (mustHaveCompletePath && path.status != NavMeshPathStatus.PathComplete)
                {
                    return false;
                }
                return true;
            }
        }
        path = null;
        return false;
    }

    public bool GoToCoverPoint(CoverPoint point, bool sprint, ESprintUrgency urgency = ESprintUrgency.Low)
    {
        if (CanGoToCoverPoint(point, Bot.Transform.NavData))
        {
            if (sprint)
            {
                return RunToPointByWay(point.PathData.Path, true, -1, urgency);
            }

            return WalkToPointByWay(point.PathData.Path);
        }
        else
        {
            //Logger.LogDebug("cant go to point");
        }
        return false;
    }

    private static bool CanGoToCoverPoint(CoverPoint point, PlayerNavData navData)
    {
        //if (point.GetDistance(navData.Position) < BASE_DESTINATION_REACH_DIST * BASE_DESTINATION_REACH_DIST) return false;
        if (navData.IsOnNavMesh)
        {
            PathData coverPathData = point.PathData;
            if (coverPathData.TimeSinceLastUpdated > 0.5f)
            {
                coverPathData.Path.ClearCorners();
                NavMesh.CalculatePath(navData.PathStart, point.Position, -1, coverPathData.Path);
            }
            if (coverPathData.Path.status == NavMeshPathStatus.PathComplete)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryRecalcCoverPointPath(CoverPoint point, PlayerNavData navData, PathData coverPathData)
    {
        coverPathData.Path.ClearCorners();
        if (
            NavMesh.CalculatePath(navData.PathStart, point.Position, -1, coverPathData.Path)
            && coverPathData.Path.status == NavMeshPathStatus.PathComplete
        )
        {
            return true;
        }
#if DEBUG
#endif
        Logger.LogDebug($"Failed to recalculate path to cover point, path status: {coverPathData.Path.status}");
        return false;
    }

    public bool SetTargetPose(float pose)
    {
        return Pose.SetTargetPose(pose);
    }

    public void SetTargetMoveSpeed(float speed)
    {
        PlayerComponent.CharacterController.SetTargetMoveSpeed(speed);
    }

    /// <summary>
    /// Door-proximity slowdown (BotPathData.TickPath). Tracked here, per bot, rather than on the path:
    /// the mover swaps between two preallocated paths, so a per-path flag could be left set on the
    /// inactive one. Only per-tick actions (Rush, MoveToEngage, Search...) re-set their speed every
    /// Update(); SeekCoverAction sets 1f once in Start() and AvoidGrenadeAction only in Stop(), so
    /// without an explicit release a bot that walked past a door kept crawling at the door speed
    /// until its action ended (2026-09-24 code review). 1f on release matches every start-only
    /// caller; per-tick actions that want something lower overwrite it again next Update().
    /// </summary>
    public void ApplyDoorSlow(float speed)
    {
        _doorSlowActive = true;
        SetTargetMoveSpeed(speed);
    }

    public void ReleaseDoorSlow()
    {
        if (!_doorSlowActive)
        {
            return;
        }
        _doorSlowActive = false;
        SetTargetMoveSpeed(1f);
    }

    private bool _doorSlowActive;

    /// <summary>The 0.25 door-nearby crawl is on (journal scene lines).</summary>
    public bool DoorSlowActive => _doorSlowActive;

    /// <summary>
    /// Set by DoorTacticAction only while crossing an open doorway for a jump peek, so the
    /// door-proximity sprint block/slowdown in BotPathData.TickPath doesn't smother the peek.
    /// </summary>
    public bool IgnoreDoorSlow { get; set; }

    public void Stop()
    {
        BotOwner?.Mover?.Stop();
        _activePath?.Cancel();
    }

    public void PauseMovement(float forDuration)
    {
        _activePath?.Pause(forDuration);
    }

    public void RecalcPath()
    {
        if (_activePath != null)
        {
            _activePath.PathRecalcRequested = true;
        }
    }

    /// <summary>
    /// remake5 measurement (user 2026-10-11: "did the jump-shot accuracy get fixed?"): what the last jump was for, so the first hit
    /// on the enemy within 2.5 s after it can be booked per kind: jump.{kind}.made / jump.{kind}.hit.{air|landed}.{fast|slow}
    /// (EnemyEvents.enemyHit). Callers that know why they jumped call MarkJump right after a successful TryJump.
    /// </summary>
    public string LastJumpKind = "other";
    public float LastJumpTakeoffSpeed;
    public float LastJumpHitBooked = -1f;

    public void MarkJump(string kind)
    {
        LastJumpKind = kind;
        if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"jump.{kind}.made");
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"jump.{kind}.takeoff.{(LastJumpTakeoffSpeed < 0.5f ? "still" : LastJumpTakeoffSpeed < 1.1f ? "slow" : "moving")}");
        }
    }

    public bool TryJump()
    {
        if (_nextJumpTime < Time.time && Player.MovementContext?.CanJump == true)
        {
            _nextJumpTime = Time.time + 0.5f;
            // flat speed at take-off: EFT keeps it through the hop, so under 0.5 m/s is a jump on the spot (SimLabOddity standingJump)
            Vector3 takeoff = Player.Velocity;
            takeoff.y = 0f;
            LastJumpTakeoffSpeed = takeoff.magnitude;
            Player.MovementContext?.TryJump();
            TimeLastJumped = Time.time;
            LastJumpKind = "other";
            // zzap (user 2026-10-10: "jump shots aim terribly"): EFT's spread in the air is huge - no shooting until landed
            // (corner chase, jump peeks, bait peek, retreat hop). A style, so rolled once per bot per enemy (rule 2026-10-02
            // "style = chance, never one fixed rule for all"): a few keep firing in the air.
            if (!AirShotAllowed())
            {
                BotOwner.ShootData?.EndShoot();
                BotOwner.ShootData?.BlockFor(0.55f);
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// zzap (user 2026-10-20: "the jump shots look wrong - they jump on the spot instead of jumping out sideways, it feels like a
    /// standing jump at corners"): EFT's jump keeps the speed the body has at take-off and air control is small, so a jump
    /// sent on the first frame of a move (corner jump shot after the slow-down at the corner, jump peek / door peek / bait hop
    /// started from standing) went straight up. This jumps only once the bot is already moving that way at minSpeed m/s
    /// (callers call it every tick of their move step, so it fires a moment into the run-up). False = not yet.
    /// </summary>
    public bool TryJumpMoving(Vector3 direction, float minSpeed = 1.1f)
    {
        if (!MovingToward(direction, minSpeed))
        {
            if (Time.time - _lastRunUpWaitCount > 1f)
            {
                _lastRunUpWaitCount = Time.time;
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("jump.waitRunUp");
            }
            return false;
        }
        return TryJump();
    }

    private float _lastRunUpWaitCount = -10f;

    /// <summary>The body already moves along direction (flat) at minSpeed m/s or more.</summary>
    public bool MovingToward(Vector3 direction, float minSpeed)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return false;
        }
        Vector3 v = Player.Velocity;
        v.y = 0f;
        return Vector3.Dot(v, direction.normalized) >= minSpeed;
    }

    public bool TryVault()
    {
        bool vaulted = Player?.MovementContext?.TryVaulting() == true;
        if (vaulted)
        {
            TimeLastVaulted = Time.time;
        }
        return vaulted;
    }

    public float TimeLastJumped { get; private set; }
    public float TimeLastVaulted { get; private set; }

    private void UpdateStance(float time)
    {
        if (_nextChangeStanceTime < time)
        {
            _nextChangeStanceTime = time + CHANGE_STANCE_INTERVAL;

            MovementContext movementContext = Player.MovementContext;
            if (movementContext != null)
            {
                bool wantToPatrolStance = WantsPatrolStance();
                if (wantToPatrolStance != movementContext._isInPatrol)
                {
                    // If we are in left stance and want to patrol, reset back to normal  before setting patrol next update.
                    //if (wantToPatrolStance && leftStance?.LeftStance == true)
                    //{
                    //    leftStance.ToggleLeftStance();
                    //    return;
                    //}
                    movementContext.SetPatrol(wantToPatrolStance && CanSetPatrol());
                    return;
                }

                LeftStanceController leftStanceController = movementContext.LeftStanceController;
                if (leftStanceController != null && leftStanceController.LeftStance != _wantLeftStance)
                {
                    leftStanceController.ToggleLeftStance();
                }
            }
        }
    }

    private void CheckSetBotToNavMesh()
    {
        if (Player.UpdateQueue != EUpdateQueue.Update)
        {
            return;
        }
        // Is the bot currently Moving somewhere?
        if (Moving || BotOwner.Mover.HasPathAndNoComplete)
        {
            _movingTime = Time.time + 1f;
            return;
        }
        if (_movingTime > Time.time)
        {
            return;
        }
        // Did the bot jump recently?
        if (Time.time - TimeLastJumped < _timeAfterJumpVaultReset)
        {
            return;
        }
        // Did the bot vault recently?
        if (Time.time - TimeLastVaulted < _timeAfterJumpVaultReset)
        {
            return;
        }
        // Is the bot currently falling?
        if (!Player.MovementContext.IsGrounded)
        {
            _ungroundedTime = Time.time + 1f;
            return;
        }
        if (_ungroundedTime < Time.time) { }
    }

    public void PathCornerSet(BotPathCorner corner, int index, int totalCorners)
    {
        OnPathCornerSet?.Invoke(corner, index, totalCorners);
    }

    public void PathCornerComplete(BotPathCorner corner, int index, int totalCorners)
    {
        OnPathCornerComplete?.Invoke(corner, index, totalCorners);
    }

    public void PathSteeringTicked(BotPathCorner corner, int index, int totalCorners)
    {
        Bot.CurrentAction?.OnSteeringTicked();
        Bot.Steering.TickPlayerSteering();
    }

    private float _ungroundedTime;
    private float _movingTime;

    private readonly float _timeAfterJumpVaultReset = 1.25f;
    private bool _wantLeftStance
    {
        get { return Lean.LeanAngleValue.TargetValue < 0; }
    }

    private float _nextJumpTime = 0f;
    private string _airShotEnemyId;
    private bool _airShotAllowed;

    private bool AirShotAllowed()
    {
        string id = Bot.GoalEnemy?.EnemyProfileId;
        if (id != _airShotEnemyId)
        {
            _airShotEnemyId = id;
            float chance = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat?.JumpAirShotChance ?? 0f;
            _airShotAllowed = SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Roll("airShot", chance);
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(_airShotAllowed ? "jump.airShot.allowed" : "jump.airShot.held");
        }
        return _airShotAllowed;
    }

    private const float CHANGE_STANCE_INTERVAL = 0.25f;
    private float _nextChangeStanceTime;
}
