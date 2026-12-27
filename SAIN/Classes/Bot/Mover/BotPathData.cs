using System;
using System.Collections.Generic;
using EFT;
using EFT.Interactive;
using SAIN.Components;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Mover;

public interface IBotPathFinder
{
    public IBotPathData ActivePath { get; }
    public bool Moving { get; }
    public bool Running { get; }
    public bool Crawling { get; }

    public event Action<OperationResult, IBotPathData> OnPathComplete;

    public void PathComplete(OperationResult result, IBotPathData pathData);

    /// <summary>
    /// The Corner we are moving to, the index we are current at, and the total indexes in the path.
    /// </summary>
    public event Action<BotPathCorner, int, int> OnPathCornerSet;

    public void PathCornerSet(BotPathCorner corner, int index, int totalCorners);

    /// <summary>
    /// The Corner we are moving to, the index we are current at, and the total indexes in the path.
    /// </summary>
    public event Action<BotPathCorner, int, int> OnPathCornerComplete;

    public void PathCornerComplete(BotPathCorner corner, int index, int totalCorners);

    public void PathSteeringTicked(BotPathCorner corner, int index, int totalCorners);
}

public class BotPathDataManual(BotComponent bot, IBotPathFinder pathFinder) : IBotPathData
{
    public IBotPathFinder PathFinder { get; } = pathFinder;

    public void TickPath(float deltaTime, float CurrentTime)
    {
        Vector3 botPosition = BotPosition();
        BotPathCorner currentCorner = GetCurrentCorner();

        if (!CanProceedWithPath(botPosition))
        {
            PathFinder.PathSteeringTicked(currentCorner, CurrentIndex, PathCorners.Count);
            return;
        }

        CurrentCornerMoveData = CalculateMoveData(botPosition, currentCorner);

        if (InteractWithDoor())
        {
            //Logger.LogDebug($"[{Bot.name}] door interaction");
            Status = EBotMoveStatus.DoorInteraction;
            PathFinder.PathSteeringTicked(currentCorner, CurrentIndex, PathCorners.Count);
            return;
        }

        if (CheckPaused())
        {
            //Logger.LogDebug($"[{Bot.name}] paused");
            Status = EBotMoveStatus.Paused;
            PathFinder.PathSteeringTicked(currentCorner, CurrentIndex, PathCorners.Count);
            return;
        }

        if (WaitForSlidingDoor(botPosition, currentCorner.Position))
        {
            Status = EBotMoveStatus.Paused;
            SetSprint(false);
            Bot.Player?.Move(Vector2.zero);
            PathFinder.PathSteeringTicked(currentCorner, CurrentIndex, PathCorners.Count);
            return;
        }

        Status = EBotMoveStatus.Moving;

        //Util.StopVanillaMover(Bot.BotOwner.Mover);
        Bot.Mover.Prone.SetProne(Crawling);

#if DEBUG
        Util.DrawMoverDebug(botPosition, currentCorner.Position);
#endif

        CurrentSprintStatus = GetSprintStatus(botPosition);
        // A door within range overrides whatever the active action (RushEnemyAction,
        // MoveToEngageAction, etc.) requested: those actions set sprint/speed back to full every
        // single Update() tick, and that Update() always runs before this TickPath() call
        // (SAINMoverClass.ManualUpdate: CurrentAction.UpdateMovement() then CheckTickPath()), so
        // this write lands last and sticks. Without it, a bot sprinting toward its goal could
        // still be at full sprint speed the instant it reaches an unopened door - the throttled
        // ~0.5s door poll and the 3m interaction radius don't leave much margin at sprint speed,
        // and BotPathData.InteractWithDoor only kills sprint once SelectDoor has actually locked
        // onto the door. Gating on raw proximity here (DoorsNearby, not "eligible to interact
        // right now") also covers the door this bot just opened, which sits on interaction
        // cooldown and would otherwise let sprint resume mid-swing the instant Clear() fires.
        // zzap (user 2026-10-12: "in a fight near a door they slow-walk toward it, react / hide very late and die a lot"):
        // the 0.25 crawl (9/20 door-jam fix, copied from ORBIT's non-combat door handling) hit every move within 3 m of any
        // door in any state - running to cover under fire too. An urgent move (cover / retreat / grenade / rush while under
        // fire, just hit or the enemy seen in the last 3 s) only minds doors that aren't standing open: no sprint into
        // them, and the crawl only in the last 1.5 m.
        // zzap (2026-10-13): sprint ram on this move (DoorRammer) - keep sprinting at the shut door, no door slowdown.
        bool ramming = Bot.DoorOpener.Rammer.TickPath(this, botPosition);
        if (ramming)
        {
            CurrentSprintStatus = GetSprintStatus(botPosition);
        }
        bool urgent = UrgentMove();
        bool doorsNearby = !ramming && !Bot.Mover.IgnoreDoorSlow
            && (urgent ? Bot.DoorOpener.BlockingDoorNearby(3f * 3f) : Bot.DoorOpener.DoorsNearby);
        // zzap (1.1.3, idea from SAIN 5.0.0-rc4 by Chazut): only a door the way goes through slows the bot. Walking past doors in a
        // corridor used to drop it to a crawl. An open door on the way only stops the sprint; the crawl starts 1.5 m before a door
        // that still has to open.
        bool crawl = !urgent || (doorsNearby && Bot.DoorOpener.BlockingDoorNearby(1.5f * 1.5f));
        if (doorsNearby && GlobalSettingsClass.Instance?.General?.DoorTactics?.SlowOnlyOnRoute == true)
        {
            bool onRoute = Bot.DoorOpener.RouteDoor(this, botPosition, out bool doorShut, out float doorDistance);
            if (!onRoute || (urgent && !doorShut))
            {
                doorsNearby = false;
            }
            else
            {
                crawl = doorShut && doorDistance <= 1.5f;
            }
            if (onRoute != _doorOnRouteNoted)
            {
                _doorOnRouteNoted = onRoute;
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(onRoute ? "door.slow.onRoute" : "door.slow.offRouteIgnored");
            }
        }
        bool skippedForOpenDoor = urgent && !doorsNearby && !ramming && !Bot.Mover.IgnoreDoorSlow && Bot.DoorOpener.DoorsNearby;
        if (skippedForOpenDoor != _urgentDoorNoted)
        {
            _urgentDoorNoted = skippedForOpenDoor;
            if (skippedForOpenDoor)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("door.slowSkipped.openDoor");
            }
        }
        if (doorsNearby)
        {
            // SetSprint() below only ever touched the character controller's *physical* sprint
            // flag. WantToSprint is this path's own separate "I want to sprint" bookkeeping
            // (RequestStartSprint/RequestEndSprint), and CheckSprintSteering - which decides
            // whether to reset the bot's shoot/aim state this tick - reads WantToSprint and
            // CurrentSprintStatus, never the physical flag. Killing only the physical sprint
            // near a door left WantToSprint stuck true, so CheckSprintSteering kept seeing
            // "still sprinting" and kept wiping the bot's shot/aim every tick even though it had
            // already slowed to a walk - a bot could stand next to a player near a door and
            // never fire (2026-09-20 field report). End the path's sprint intent too, not just
            // its physical output.
            if (WantToSprint)
            {
                RequestEndSprint(ESprintUrgency.None, "door nearby");
            }
            CurrentSprintStatus = GetSprintStatus(botPosition);
            SetSprint(false);
            if (crawl)
            {
                Bot.Mover.ApplyDoorSlow(DOOR_NEARBY_MOVE_SPEED);
            }
            else
            {
                Bot.Mover.ReleaseDoorSlow();
            }
        }
        else
        {
            // Undo the door slowdown once clear of the door - see SAINMoverClass.ApplyDoorSlow.
            Bot.Mover.ReleaseDoorSlow();
            SetSprint(CurrentSprintStatus == EBotSprintStatus.Running);
        }

        bool slowAtCorners =
            Bot.GoalEnemy != null && Bot.GoalEnemy.Events.OnSearch.Value && Bot.Info.PersonalitySettings.Search.SlowAtCorners;
        Vector3 startSlowDestination = slowAtCorners ? currentCorner.Position : Destination;
        float startSlowDist = slowAtCorners ? 2f : 0.85f;
        float stopSprintDist = slowAtCorners ? 2f : 1.1f;

        Bot.PlayerComponent.CharacterController.SetTargetMoveDirection(
            currentCorner.Position - Bot.Position,
            startSlowDestination,
            Bot.PlayerComponent,
            startSlowDist,
            stopSprintDist
        );

        if (!CheckSprintSteering(currentCorner))
        {
            PathFinder.PathSteeringTicked(currentCorner, CurrentIndex, PathCorners.Count);
        }
        else
        {
            Bot.BotOwner.ShootData.EndShoot();
            //Bot.BotOwner.ShootData.BlockFor(0.05f);
            Bot.Aim.LoseAimTarget();
            Bot.ManualShoot.Reset();
            Bot.Suppression.ResetSuppressing();
        }

        if (CheckCornerComplete())
        {
            CompleteCorner(CurrentIndex);
            CurrentIndex++;
            if (CurrentIndex == PathCorners.Count)
            {
                Stop(true, "complete");
                return;
            }
            StartCorner(CurrentIndex);
        }
        else if (CheckStuck(true, currentCorner))
        {
            return;
        }

        Bot.BotOwner.Mover.Pause = false;
    }

    private bool CheckCornerComplete()
    {
        float currentDist = CurrentCornerMoveData.Magnitude;
        if (currentDist <= CornerReachDist())
        {
            return true;
        }
        if (currentDist < 1f && CurrentIndex + 1 < PathCorners.Count)
        {
            BotPathCorner nextCorner = PathCorners[CurrentIndex + 1];
            if (!NavMesh.Raycast(Bot.PathStart, nextCorner.Position, out _, NavMesh.AllAreas))
            {
                return true;
            }
        }
        return false;
    }

    private bool CanProceedWithPath(Vector3 botPosition)
    {
        if (CancelRequested && _cancelTime < Time.time)
        {
            Stop(false, "canceled");
            return false;
        }
        if ((Destination - botPosition).sqrMagnitude < DestinationReachDistance * DestinationReachDistance)
        {
            Stop(true, "arrived");
            return false;
        }
        return true;
    }

    public void UpdateSprint(ESprintUrgency urgency)
    {
        SprintUrgency = urgency;
    }

    public void RequestStartSprint(ESprintUrgency urgency, string reason)
    {
        WantToSprint = true;
        SprintUrgency = urgency;
        SprintReason = reason;
    }

    public void RequestEndSprint(ESprintUrgency urgency, string reason)
    {
        WantToSprint = false;
        SprintReason = reason;
    }

    public string SprintReason { get; private set; }

    public bool Crawling { get; private set; }

    public void RequestStartCrawl()
    {
        throw new NotImplementedException();
    }

    public void RequestEndCrawl()
    {
        throw new NotImplementedException();
    }

    public bool Moving
    {
        get
        {
            return Status switch
            {
                EBotMoveStatus.Moving or EBotMoveStatus.DoorInteraction or EBotMoveStatus.Paused => true,
                _ => false,
            };
        }
    }

    public bool Running
    {
        get { return Moving && WantToSprint; }
    }

    public int CurrentIndex { get; private set; }
    public CornerMoveData CurrentCornerMoveData { get; private set; }

    public EBotMoveStatus Status { get; private set; }
    public float DestinationReachDistance { get; private set; }
    public Vector3 Destination { get; private set; }
    public NavMeshPath NavMeshPath { get; private set; }

    public List<BotPathCorner> PathCorners { get; } = [];
    public List<Vector3> PathPoints { get; } = [];

    public EBotSprintStatus CurrentSprintStatus { get; private set; }
    public ESprintUrgency SprintUrgency { get; private set; }
    public bool WantToSprint { get; private set; }

    public bool PathRecalcRequested { get; set; }

    public float TimeStarted { get; private set; }

    public float PathLength { get; private set; }

    public Vector3 StartPosition { get; private set; }

    public bool PausedRequested { get; private set; }
    public bool CancelRequested { get; private set; }

    public bool OnLastCorner
    {
        get { return CurrentIndex == PathCorners.Count - 1; }
    }

    public float CurrentCornerDistanceSqr
    {
        get { return CurrentCornerMoveData.SqrMagnitude; }
    }

    public float CurrentCornerDistance
    {
        get { return CurrentCornerMoveData.Magnitude; }
    }

    public NavMeshPathStatus PathStatus { get; set; }

    public int Id { get; private set; } = _moveID++;

    /// <summary>
    /// Prepare a path, but dont start it yet. Must call Start() to start the path.
    /// </summary>
    public void Initialize(
        Vector3 botNavPosition,
        Vector3 destination,
        bool shallSprint,
        ESprintUrgency urgency,
        Vector3[] corners,
        NavMeshPath path
    )
    {
        ClearCachedData();
        NavMeshPath = path;
        StartPosition = botNavPosition;
        WantToSprint = shallSprint;
        SprintUrgency = urgency;
        CurrentCornerMoveData = new() { Dot = 1, SqrMagnitude = float.MaxValue };
        CreatePath(corners);
        Destination = destination;
        PathLength = PathCorners.CalcPathLength();
        Status = EBotMoveStatus.ReadyToMove;
        _madeAt = Time.time;
    }

    // zzap (2026-10-31): when the route was made - an open leaf cut out of the mesh after that (OpenLeafCarver) means a new route.
    private float _madeAt;

    private float _lastCheckStuckTime;
    private Vector3 _lastStuckPosition;
    private float _timeNotMoving;
    private float _doorBlockedSince = -1f;

    /// <summary>
    /// Bot position (Y zeroed) at the last stuck check. CheckStuck uses the change here, not
    /// CurrentCornerMoveData.SqrMagnitude, to decide "did the bot actually move" - the corner
    /// distance is 3D and corner.Position.y is fixed by the navmesh, so height noise alone
    /// (stepping, crouch toggling, a door's threshold lip) can shift it enough to look like
    /// progress while the bot's XZ position is genuinely frozen. Matches ORBIT's
    /// SoftStuckRemediation, which zeroes moveVector.y for the same reason.
    /// </summary>
    private Vector3 _lastCheckedBotPositionXZ;
    private float _unpauseTime;
    private float _pauseStartTime;
    private float _cancelTime;
    private static int _moveID = 0;

    protected readonly BotComponent Bot = bot;

    private void CreatePath(Vector3[] corners)
    {
        // skip first corner
        PathCorners.Clear();
        for (int i = 1; i < corners.Length; i++)
        {
            Vector3 start = corners[i - 1];
            EBotCornerType type = Util.FindCornerType(corners.Length, i);
            PathCorners.Add(new(start, corners[i], type, i));
        }
    }

    /// <summary>
    /// Checks if the destination is the same as where we already going, or if we can update our path to a modified destination
    /// </summary>
    /// <param name="possibleDestination"></param>
    /// <param name="shallSprint"></param>
    /// <returns></returns>
    public bool TryUpdatePath(Vector3 possibleDestination)
    {
        if (Moving && !CancelRequested)
        {
            const float MIN_DIST_CHANGE_DESTINATION = 0.5f;
            // If the place being requested to move to is very close to where we are already moving to, we dont need to change anything.
            if ((Destination - possibleDestination).sqrMagnitude < MIN_DIST_CHANGE_DESTINATION)
            {
                // zzap: the kept route still runs through a door leaf that has since been cut out of the mesh - path again
                if (OpenLeafCarver.CutAfter(_madeAt, PathCorners, CurrentIndex, Bot.Position))
                {
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("door.carve.repath");
                    return false;
                }
                return true;
            }
        }
        return false;
    }

    public void RecalcPath()
    {
        throw new NotImplementedException();
    }

    public BotPathCorner GetCurrentCorner()
    {
        return PathCorners[CurrentIndex];
    }

    public BotPathCorner GetLastCorner()
    {
        return PathCorners[PathCorners.Count - 1];
    }

    public void Pause(float duration)
    {
        if (CancelRequested)
        {
            return;
        }

        if (duration > 0f)
        {
            duration = Mathf.Max(duration, 0.25f);
            PausedRequested = true;
            _pauseStartTime = Time.time + 0.25f;
            _unpauseTime = Time.time + duration;
        }
    }

    public void UnPause()
    {
        if (PausedRequested)
        {
            _unpauseTime = Time.time;
            PausedRequested = false;
        }
    }

    /// <summary>
    /// Cancel the move after a minimum delay
    /// </summary>
    /// <param name="delay"></param>
    public void Cancel(float delay = 0.25f)
    {
        if (!CancelRequested)
        {
            CancelRequested = true;
            delay = Mathf.Max(delay, 0.33f);
            _cancelTime = Time.time + delay;
        }
    }

    public void Start()
    {
        Status = EBotMoveStatus.Moving;
        TimeStarted = Time.time;
    }

    /// <summary>
    /// Cancel the move immedietly.
    /// </summary>
    /// <summary>Ends the path right away, for when nothing ticks it any more and a requested cancel would never be carried out.</summary>
    public void End(string reason)
    {
        Stop(false, reason);
    }

    private void Stop(bool success, string reason)
    {
        Status = EBotMoveStatus.Complete;
        PathFinder.PathComplete(new OperationResult(success, reason), this);
        //Logger.LogDebug($"[{Bot.name}]:[{Id}]: Complete Move: Duration [{Time.time - TimeStarted}] Reason: [{reason}]");
        ClearCachedData();
    }

    private void ClearCachedData()
    {
        PathStatus = NavMeshPathStatus.PathInvalid;
        CurrentIndex = 0;
        NavMeshPath = null;
        StartPosition = Vector3.zero;
        TimeStarted = -1;
        WantToSprint = false;
        SprintUrgency = ESprintUrgency.None;
        CurrentCornerMoveData = new();
        Destination = Vector3.zero;
        PathLength = 0;
        PathCorners.Clear();
        PathPoints.Clear();
        PausedRequested = false;
        CancelRequested = false;
        PathRecalcRequested = false;
        DestinationReachDistance = -1;

        _lastCheckStuckTime = -1f;
        _timeNotMoving = -1f;
        _doorBlockedSince = -1f;
        Vector3 resetPos = BotPosition();
        resetPos.y = 0f;
        _lastCheckedBotPositionXZ = resetPos;
        _unpauseTime = -1f;
        _pauseStartTime = -1f;
        _cancelTime = -1f;
    }

    public void Dispose()
    {
        Stop(false, "Dispose");
    }

    private bool InteractWithDoor()
    {
        if (Bot.DoorOpener.SelectDoor(out EInteractionType type, out DoorDataStruct data, this))
        {
            Bot.Mover.Prone.SetProne(false);
            SetSprint(false);
            Bot.Mover.SetTargetPose(1f);
            Bot.Mover.SetTargetMoveSpeed(1f);
            Bot.AimDownSightsController.SetADS(false);
            if (Bot.DoorOpener.Interacting || Bot.DoorOpener.TryInteractWithDoor(type, Time.time, data))
            {
                //DoorDataStruct doorData = Bot.DoorOpener.GetActiveDoor();
                //Logger.LogDebug($"[{Bot.name}]:[{Id}]: Reverse Path");
                Vector3 position = CurrentIndex == 0 ? StartPosition : PathCorners[CurrentIndex - 1].Position;
                Vector3 dirNormal = (position - Bot.Position).normalized;
                Bot.PlayerComponent.CharacterController.SetTargetMoveDirection(position, position, Bot.PlayerComponent, 0.33f, 1.33f);
                return true;
            }
        }
        //if (!_activeDoorInteraction.lookedAtHandle) _activeDoorInteraction.lookedAtHandle = Bot.Steering.IsLookingAtPoint(_activeDoorInteraction.doorHandleLook, out _);
        //if (_activeDoorInteraction.lookedAtHandle)
        //{
        //DebugGizmos.DrawLine(Bot.Transform.WeaponData.WeaponRoot, _activeDoorInteraction.doorHandleLook, Color.green, 0.05f, 1f / 60f, true);
        //Logger.LogDebug($"[{Bot.name}]:[{Id}]:[{doorData.Link.Id}] looking at handle. DoorState: [{doorData.Door.DoorState}] Desired State: [{desiredDoorState}]");

        //Bot.Steering.Unlock();
        //if (_activeDoorInteraction.pullOpenDoor) BackUpFromDoor(doorData);
        //return true;
        //}
        //Logger.LogDebug($"[{Bot.name}]:[{Id}]:[{doorData.Link.Id}] Look To Handle. DoorState: [{doorData.Door.DoorState}] Desired State: [{_activeDoorInteraction.desiredDoorState}]");
        //MoveToInteract(_activeDoorInteraction.doorHandleLook, _activeDoorInteraction.movePosition);
        //return true;

        //Bot.Steering.Unlock();
        return false;
    }

    // zzap (2026-10-14, user: Labs cafeteria sliding glass doors take ~1 s to open - bots ran into the sliding panel and stuck
    // against the frame): stand still while a sliding door 1.8 m ahead is still sliding, at most 2.5 s per door.
    private const float SLIDE_WAIT_DIST = 1.8f;
    private const float SLIDE_WAIT_MAX = 2.5f;
    private Door _slideWaitDoor;
    private float _slideWaitSince;
    private bool _slideWaitGaveUp;

    private bool WaitForSlidingDoor(Vector3 botPosition, Vector3 corner)
    {
        Vector3 moveDir = corner - botPosition;
        moveDir.y = 0f;
        Door door = moveDir.sqrMagnitude > 0.01f
            ? Bot.DoorOpener.SlidingDoorStillOpening(botPosition, moveDir, SLIDE_WAIT_DIST * SLIDE_WAIT_DIST)
            : null;
        if (door == null)
        {
            _slideWaitDoor = null;
            return false;
        }
        if (!Il2.Same(door, _slideWaitDoor))
        {
            _slideWaitDoor = door;
            _slideWaitSince = Time.time;
            _slideWaitGaveUp = false;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("door.slideWait");
        }
        if (Time.time - _slideWaitSince > SLIDE_WAIT_MAX)
        {
            if (!_slideWaitGaveUp)
            {
                _slideWaitGaveUp = true;
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("door.slideWait.timeout");
            }
            return false; // stays given up for this door until it is out of range
        }
        return true;
    }

    private bool CheckPaused()
    {
        if (PausedRequested)
        {
            if (_unpauseTime < Time.time)
            {
                //Logger.LogDebug($"[{Bot.name}]:[{Id}]: unpaused");
                UnPause();
            }
            else if (_pauseStartTime < Time.time)
            {
                //Logger.LogDebug($"[{Bot.name}]:[{Id}]: paused");
                SetSprint(false);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Horizontal (XZ) distance a bot must cover between two 0.5s stuck-checks to count as
    /// "moving". Deliberately small and flat rather than speed-scaled: this is a minimal port of
    /// ORBIT's XZ-only stillness signal (SoftStuckRemediation.Update, MovementSystem.cs) without
    /// its speed-adaptive threshold, whose exact scale (SpeedThreshold = 3.5f / 2f against
    /// CharacterMovementSpeed) isn't independently verified for SAIN's speed units - copying an
    /// uncalibrated magic number is exactly the kind of unverified-transfer mistake this project's
    /// KB warns about. 0.05m keeps the same order of magnitude as the sqrt(0.01) ~= 0.1m tolerance
    /// this replaces.
    /// </summary>
    private const float STUCK_XZ_MOVE_EPSILON_SQR = 0.05f * 0.05f;

    private bool CheckStuck(bool canTryVault, BotPathCorner activeCorner)
    {
        var movement = GlobalSettingsClass.Instance.Move;
        if (Time.time - _lastCheckStuckTime < movement.BotSprintNotMovingCheckFreq)
        {
            return false;
        }
        _lastCheckStuckTime = Time.time;
        if (Time.time - activeCorner.TimeStarted > 1f)
        {
            var currentMoveData = CurrentCornerMoveData;
            // zzap Rebuild (SAIN rc2 a24f30ac): a bot pressed against a leaf sits off its path line, and a new path leads into it again
            Vector3 here = BotPosition();
            bool stationary = (here - _lastStuckPosition).sqrMagnitude < 0.1f * 0.1f;
            _lastStuckPosition = here;
            if (stationary && Bot.DoorOpener.Detour.TryStart(activeCorner.Position, Time.time))
            {
                return true;
            }
            if (currentMoveData.Dot < 0.75f)
            {
                //Logger.LogDebug($"[{Bot.name}]:[{Id}]: recalc from Dot MoveData: " +
                //    $"{currentMoveData.CornerDirectionFromBot}:" +
                //    $"{currentMoveData.CornerDirectionFromBotNormal}:" +
                //    $"{currentMoveData.Dot}:" +
                //    $"{currentMoveData.SqrMagnitude}");
                PathRecalcRequested = true;
                return true;
            }

            Vector3 currentPosXZ = BotPosition();
            currentPosXZ.y = 0f;
            float xzMovedSqr = (currentPosXZ - _lastCheckedBotPositionXZ).sqrMagnitude;
            if (xzMovedSqr > STUCK_XZ_MOVE_EPSILON_SQR)
            {
                _timeNotMoving = -1f;
                _doorBlockedSince = -1f;
            }
            else if (_timeNotMoving < 0)
            {
                _timeNotMoving = Time.time;
            }
            _lastCheckedBotPositionXZ = currentPosXZ;
            if (_timeNotMoving > 0f)
            {
                if (CheckObjectInWay(BotPosition(), CurrentCornerMoveData.CornerDirectionFromBot, 1f, 0.2f, 1f, out RaycastHit blockingHit))
                {
                    // A sprinting bot can slam into a still-shut door before DoorOpener's throttled
                    // scan (every 0.5s) has it registered in range - by the time it's jammed here,
                    // this generic obstacle check sees the door as just another wall and requests a
                    // full path recalc, which routes right back through the same door and repeats.
                    // Treat a door specially: force DoorOpener to rescan immediately instead of
                    // waiting out its poll, and let door interaction take the next tick instead of
                    // abandoning the path.
                    if (blockingHit.collider != null && blockingHit.collider.GetComponentInParent<Door>() != null)
                    {
                        // Give-up valve: a door that genuinely can't be opened (locked, not
                        // Operatable, bot won't kick it) would otherwise force-recheck forever
                        // and never reach the recalc-from-no-move path below. Only take the
                        // "wait on the door" branch for a bounded window, then fall through to
                        // the normal obstacle handling so the bot reroutes instead of deadlocking.
                        const float DOOR_BLOCKED_GIVEUP_TIME = 4f;
                        if (_doorBlockedSince < 0f) _doorBlockedSince = Time.time;
                        if (Time.time - _doorBlockedSince < DOOR_BLOCKED_GIVEUP_TIME)
                        {
                            Bot.DoorOpener.ForceRecheck();
                            _timeNotMoving = -1f;
                            return false;
                        }
                        _doorBlockedSince = -1f;
                    }
                    //Logger.LogDebug($"[{Bot.name}]:[{Id}]: recalc from object in way: " +
                    //    $"{currentMoveData.CornerDirectionFromBot}:" +
                    //    $"{currentMoveData.CornerDirectionFromBotNormal}:" +
                    //    $"{currentMoveData.Dot}:" +
                    //    $"{currentMoveData.SqrMagnitude}");
                    PathRecalcRequested = true;
                    return true;
                }
                float timeSinceNoMove = Time.time - _timeNotMoving;
                if (timeSinceNoMove > movement.BOT_NOMOVE_RECALC_TIME)
                {
                    //Logger.LogDebug($"[{Bot.name}]:[{Id}]: recalc from no move: " +
                    //    $"{currentMoveData.CornerDirectionFromBot}:" +
                    //    $"{currentMoveData.CornerDirectionFromBotNormal}:" +
                    //    $"{currentMoveData.Dot}:" +
                    //    $"{currentMoveData.SqrMagnitude}");
                    PathRecalcRequested = true;
                    return true;
                }
                else if (timeSinceNoMove > movement.BOT_NOMOVE_TRYJUMP_TIME)
                {
                    Bot.Mover.TryJump();
                }
                else if (canTryVault && timeSinceNoMove > movement.BOT_NOMOVE_TRYVAULT_TIME)
                {
                    Bot.Mover.TryVault();
                }
            }
        }
        return false;
    }

    private static bool CheckObjectInWay(
        Vector3 botPosition,
        Vector3 direction,
        float height,
        float sphereCastRadius,
        float maxDist,
        out RaycastHit hit
    )
    {
        if (
            Physics.SphereCast(
                botPosition + (Vector3.up * height),
                sphereCastRadius,
                direction,
                out hit,
                maxDist,
                LayersMaskController.PlayerStaticCollisionsMask
            )
        )
        {
#if DEBUG
            DebugGizmos.DrawLine(botPosition + (Vector3.up * height), hit.point, Color.green, 0.1f, 3);
#endif
            return true;
        }
        return false;
    }

    private Vector3 BotPosition()
    {
        var navData = Bot.Transform.NavData;
        Vector3 botPosition = navData.IsOnNavMesh ? navData.Position : Bot.Transform.Position;
        return botPosition;
    }

    private float CornerReachDist()
    {
        return WantToSprint
            ? SAINPlugin.LoadedPreset.GlobalSettings.Move.BotSprintCornerReachDist
            : SAINPlugin.LoadedPreset.GlobalSettings.Move.BotWalkCornerReachDist;
    }

    private void StartCorner(int i)
    {
        CurrentIndex = i;
        BotPathCorner startedCorner = PathCorners[i];
        startedCorner.TimeStarted = Time.time;
        startedCorner.Status = EBotCornerStatus.Active;
        PathFinder.PathCornerSet(startedCorner, i, PathCorners.Count);
        PathCorners[i] = startedCorner;
    }

    private void CompleteCorner(int i)
    {
        BotPathCorner completeCorner = PathCorners[i];
        completeCorner.TimeComplete = Time.time;
        completeCorner.Status = EBotCornerStatus.Used;
        PathFinder.PathCornerComplete(completeCorner, i, PathCorners.Count);
        PathCorners[i] = completeCorner;
    }

    private void SetSprint(bool value)
    {
        Bot.PlayerComponent.CharacterController.SetWantToSprint(value);
    }

    private CornerMoveData CalculateMoveData(Vector3 botPosition, BotPathCorner activeCorner)
    {
        Vector3 dir = (activeCorner.Position - botPosition);
        Vector3 normal = dir.normalized;
        float sqrMag = dir.sqrMagnitude;
        float dot = Vector3.Dot(normal, activeCorner.DirectionFromPrevious.DirectionNormalized);
        return new()
        {
            CornerDirectionFromBot = dir,
            CornerDirectionFromBotNormal = normal,
            Dot = dot,
            SqrMagnitude = sqrMag,
            Magnitude = Mathf.Sqrt(sqrMag),
            PercentageComplete = activeCorner.GetPercentageOfCornerComplete(sqrMag),
        };
    }

    /// <summary>
    /// If a bot is not sprinting right now, and the current corner is less than this distance away (meters), the bot will not start sprinting yet.
    /// </summary>
    private const float START_SPRINT_CORNER_MIN_DIST = 0.25f;

    /// <summary>
    /// Move speed multiplier (0-1) applied whenever DoorOpener.DoorsNearby is true, regardless of
    /// sprint being off already - a full-speed walk straight into an unopened door still carries
    /// enough momentum to bounce off the swinging leaf. Matches ORBIT's MovementSystem.HandleDoors
    /// gate (moveSpeedMult = 0.25f) for the same reason: cross-referenced, not independently tuned.
    /// </summary>
    private const float DOOR_NEARBY_MOVE_SPEED = 0.25f;

    private bool _urgentDoorNoted;

    private bool _doorOnRouteNoted;

    private bool UrgentMove()
    {
        switch (Bot.Decision.CurrentCombatDecision)
        {
            case ECombatDecision.SeekCover:
            case ECombatDecision.Retreat:
            case ECombatDecision.RunAway:
            case ECombatDecision.AvoidGrenade:
            case ECombatDecision.RushEnemy:
                break;
            default:
                return false;
        }
        float time = Time.time;
        var memory = Bot.BotOwner?.Memory;
        if (memory != null && time - memory.UnderFireTime < 3f)
        {
            return true;
        }
        var enemy = Bot.GoalEnemy;
        if (enemy == null)
        {
            return false;
        }
        if (enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 3f))
        {
            return true;
        }
        return enemy.Status.TimeLastShotMe > 0f && time - enemy.Status.TimeLastShotMe < 3f;
    }

    private EBotSprintStatus GetSprintStatus(Vector3 botPosition)
    {
        if (WantToSprint)
        {
            if (CancelRequested)
            {
                return EBotSprintStatus.Canceling;
            }
            if (PausedRequested)
            {
                return EBotSprintStatus.Pausing;
            }
            // I cant sprint :(
            if (!Bot.Player.MovementContext.CanSprint)
            {
                return EBotSprintStatus.CantSprint;
            }

            bool sprintingNow = Bot.Player.MovementContext.IsSprintEnabled;
            float stamina = Bot.Player.Physical.Stamina.NormalValue;
            // We are out of stamina, stop sprinting.
            if (sprintingNow && Util.ShallPauseSprintStamina(stamina, SprintUrgency))
            {
                return EBotSprintStatus.NoStamina;
            }
            // If we are not looking in the direction of the corner we are moving toward, dont sprint.
            Vector3 lookDir = Bot.PlayerComponent.CharacterController.CurrentControlLookDirection;
            lookDir.y = 0;
            Vector3 cornerDir = CurrentCornerMoveData.CornerDirectionFromBotNormal;
            cornerDir.y = 0;

            if (Vector3.Angle(lookDir.normalized, cornerDir.normalized) > GlobalSettingsClass.Instance.Move.BotSprintCurrentCornerAngleMax)
            {
                return EBotSprintStatus.Turning;
            }
            if (sprintingNow)
            {
                return EBotSprintStatus.Running;
            }
            //if (CurrentCornerDistance >= START_SPRINT_CORNER_MIN_DIST && Util.ShallStartSprintStamina(stamina, SprintUrgency))
            if (Util.ShallStartSprintStamina(stamina, SprintUrgency))
            {
                //Logger.LogDebug($"start sprint {staminaNormal}");
                return EBotSprintStatus.Running;
            }
        }
        return EBotSprintStatus.None;
    }

    private void TickSprintSteering(BotPathCorner corner)
    {
        Bot.Steering.LookToFloorPoint(corner.Position);
        // Retreat Head Down judges "back to the enemy" on this leg's straight direction, not the bearing to the corner
        // (that one swings with the retreat weave).
        if (corner.DirectionFromPrevious != null)
        {
            Bot.Steering.SetRunHeading(corner.DirectionFromPrevious.DirectionNormalized);
        }
        Bot.Steering.TickPlayerSteering();
    }

    private bool CheckSprintSteering(BotPathCorner corner)
    {
        if (WantToSprint)
        {
            switch (CurrentSprintStatus)
            {
                case EBotSprintStatus.Running:
                case EBotSprintStatus.Turning:
                    TickSprintSteering(corner);
                    return true;

                case EBotSprintStatus.Canceling:
                    if (Bot.Player.IsSprintEnabled)
                    {
                        TickSprintSteering(corner);
                        return true;
                    }
                    break;

                default:
                    break;
            }
        }
        return false;
    }

    internal void SetDestinationReachDistance(float reachDist)
    {
        DestinationReachDistance = reachDist;
    }

    private static class Util
    {
        public static void PrepareBot(BotComponent bot, bool sprinting)
        {
            if (bot == null || bot.BotOwner == null)
            {
                return;
            }

            StopVanillaMover(bot.BotOwner.Mover);
            bot.BotOwner.WeaponManager?.Stationary?.StartMove();
            if (sprinting)
            {
                bot.Aim.LoseAimTarget();
                bot.AimDownSightsController.SetADS(false);
                bot.Mover.Prone.SetProne(false);
            }
        }

        public static EBotCornerType FindCornerType(int count, int i)
        {
            if (i == count - 1) // LastCorner?
            {
                return EBotCornerType.PathEnd;
            }
            else if (i == count - 2) // Second to last corner?
            {
                return EBotCornerType.PathEndApproach;
            }
            else
            {
                return EBotCornerType.PathPoint;
            }
        }

        public static void StopVanillaMover(BotMover botOwnerMover)
        {
            if (botOwnerMover == null)
            {
                return;
            }
            // Make sure the vanilla path finder is NOT active
            if (botOwnerMover.IsMoving || botOwnerMover.HasPathAndNoComplete)
            {
                botOwnerMover.Stop(); // Backwards sprint / moonwalking fix
#if DEBUG
                Logger.LogDebug($"vanilla mover stopped");
#endif
            }
        }

        public static void DrawMoverDebug(Vector3 BotPos, Vector3 destination)
        {
            Vector3 debugOffset = Vector3.up * 0.25f;
            DebugGizmos.DrawSphere(destination, 0.2f, Color.white, 0.02f);
            DebugGizmos.DrawLine(destination, destination + debugOffset, Color.white, 0.075f, 0.02f);
            DebugGizmos.DrawLine(destination + debugOffset, BotPos + debugOffset, Color.white, 0.075f, 0.02f);
        }

        private static float FindStartSprintStamina(ESprintUrgency urgency)
        {
            return urgency switch
            {
                ESprintUrgency.None or ESprintUrgency.Low => 0.9f,
                ESprintUrgency.Middle => 0.6f,
                ESprintUrgency.High => 0.4f,
                _ => 0.5f,
            };
        }

        private static float FindEndSprintStamina(ESprintUrgency urgency)
        {
            return urgency switch
            {
                ESprintUrgency.None or ESprintUrgency.Low => 0.25f,
                ESprintUrgency.Middle => 0.15f,
                ESprintUrgency.High => 0.01f,
                _ => 0.25f,
            };
        }

        public static bool ShallPauseSprintStamina(float stamina, ESprintUrgency urgency)
        {
            return stamina <= FindEndSprintStamina(urgency);
        }

        public static bool ShallStartSprintStamina(float stamina, ESprintUrgency urgency)
        {
            return stamina >= FindStartSprintStamina(urgency);
        }
    }
}
