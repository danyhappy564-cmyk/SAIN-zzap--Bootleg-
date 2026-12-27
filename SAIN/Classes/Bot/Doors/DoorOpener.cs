using System.Collections.Generic;
using EFT;
using EFT.Interactive;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Mover;

public class DoorOpener : BotComponentClassBase
{
    public bool Interacting { get; private set; }

    public EInteractionType InteractionType { get; private set; }

    public DoorOpener(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
        Rammer = new DoorRammer(sain);
        Detour = new DoorDetour(sain);
    }

    /// <summary>zzap: sprint ram on ordinary moves (retreat / rush / search), ticked from BotPathDataManual.TickPath.</summary>
    public DoorRammer Rammer { get; }

    public DoorDetour Detour { get; }

    private const float DOOR_UPDATE_INTERVAL = 0.5f;

    private List<DoorDataStruct> _interactionDoors { get; } = [];
    private List<DoorDataStruct> _allDoors { get; } = [];
    public NavGraphVoxelSimple CurrentVoxel { get; private set; }

    private const float DOORS_NEARBY_DIST_SQR = 3f * 3f;

    /// <summary>
    /// True if any door in the current voxel is within <see cref="DOORS_NEARBY_DIST_SQR"/>,
    /// regardless of its state or whether it's currently eligible for a new interaction
    /// (_interactionDoors excludes doors on cooldown, which would read false right after this
    /// bot opened one - exactly the moment sprint needs to stay suppressed). Refreshed on the
    /// same ~0.5s cadence as SearchForDoors. Mirrors ORBIT's HandleDoors proximity gate
    /// (MovementSystem.cs): "a door is nearby" is a pure distance check, evaluated before any
    /// state/operability filtering.
    /// </summary>
    public bool DoorsNearby
    {
        get
        {
            for (int i = 0; i < _allDoors.Count; i++)
            {
                if (_allDoors[i].CurrentSqrMagnitude < DOORS_NEARBY_DIST_SQR)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// zzap: like DoorsNearby, but only doors that are not standing fully open (shut, locked, swinging) - the ones a
    /// sprinting bot can actually run into. Used for urgent moves under fire (BotPathData).
    /// </summary>
    /// <summary>
    /// zzap (2026-10-14, user: "the Labs sliding doors take about a second to open"): a sliding door within range, ahead of the
    /// move, still sliding (Interacting) - the bot waits for it instead of running into the moving glass panel.
    /// </summary>
    public Door SlidingDoorStillOpening(Vector3 position, Vector3 moveDir, float distSqr)
    {
        for (int i = 0; i < _allDoors.Count; i++)
        {
            var data = _allDoors[i];
            Door door = data.Door;
            if (door == null || data.CurrentSqrMagnitude > distSqr || !BotDoorBreacher.IsSliding(door) || door.DoorState != EDoorState.Interacting)
            {
                continue;
            }
            Vector3 to = door.transform.position - position;
            to.y = 0f;
            if (Vector3.Dot(to, moveDir) > 0f)
            {
                return door;
            }
        }
        return null;
    }

    private const float ROUTE_DOOR_AHEAD = 3f;
    private const float ROUTE_DOOR_MARGIN = 0.35f;
    private float _nextRouteDoorCheck;
    private object _routeDoorPath;
    private int _routeDoorIndex = -1;
    private bool _routeHasDoor;
    private bool _routeDoorShut;
    private float _routeDoorDistance;

    /// <summary>
    /// zzap (idea from SAIN 5.0.0-rc4 door transit by Chazut): is there a door on the next 3 m of the way this bot walks, and is it
    /// in the way (not standing open)? A door beside the way - a corridor full of doors, a door in the next room - does not count.
    /// Checked ten times a second at most, and only while a door is near. A door whose frame is not known counts as on the way.
    /// </summary>
    public bool RouteDoor(IBotPathData path, Vector3 position, out bool shut, out float distance)
    {
        float now = Time.time;
        if (now >= _nextRouteDoorCheck || !ReferenceEquals(path, _routeDoorPath) || _routeDoorIndex != path.CurrentIndex)
        {
            _nextRouteDoorCheck = now + 0.1f;
            _routeDoorPath = path;
            _routeDoorIndex = path.CurrentIndex;
            FindRouteDoor(path, position);
        }
        shut = _routeDoorShut;
        distance = _routeDoorDistance;
        return _routeHasDoor;
    }

    private void FindRouteDoor(IBotPathData path, Vector3 position)
    {
        _routeHasDoor = _routeDoorShut = false;
        _routeDoorDistance = float.MaxValue;
        for (int i = 0; i < _allDoors.Count; i++)
        {
            var data = _allDoors[i];
            // The frame is at most a door's width from its middle, so farther doors cannot be on the next 3 m.
            if (data.CurrentSqrMagnitude > 5f * 5f)
            {
                continue;
            }
            bool isShut = data.Door == null || data.Door.DoorState != EDoorState.Open;
            float along = AlongRoute(path, position, data.Link);
            if (along > ROUTE_DOOR_AHEAD)
            {
                continue;
            }
            _routeHasDoor = true;
            if (isShut)
            {
                _routeDoorDistance = _routeDoorShut ? Mathf.Min(_routeDoorDistance, along) : along;
                _routeDoorShut = true;
            }
            else if (!_routeDoorShut)
            {
                _routeDoorDistance = Mathf.Min(_routeDoorDistance, along);
            }
        }
    }

    /// <summary>Metres to walk until the way crosses this door's frame, or float.MaxValue when it does not within 3 m.</summary>
    private static float AlongRoute(IBotPathData path, Vector3 position, NavMeshDoorLink link)
    {
        if (link == null)
        {
            return 0f;
        }
        Vector3 a = link.Open1;
        Vector3 b = link.Open2;
        Vector3 frame = b - a;
        frame.y = 0f;
        float width = frame.magnitude;
        if (width < 0.4f || width > 6f)
        {
            return Mathf.Min((link.MidClose - position).magnitude, ROUTE_DOOR_AHEAD);
        }
        Vector3 along = frame / width;
        a -= along * ROUTE_DOOR_MARGIN;
        b += along * ROUTE_DOOR_MARGIN;
        // standing in the doorway
        Vector3 toBot = position - a;
        toBot.y = 0f;
        float onFrame = Vector3.Dot(toBot, along);
        if (onFrame >= 0f && onFrame <= width + 2f * ROUTE_DOOR_MARGIN && (toBot - along * onFrame).sqrMagnitude < 0.5f * 0.5f
            && Mathf.Abs(position.y - a.y) < 2.2f)
        {
            return 0f;
        }
        var corners = path.PathCorners;
        float walked = 0f;
        Vector3 from = position;
        for (int i = path.CurrentIndex; i < corners.Count && walked < ROUTE_DOOR_AHEAD; i++)
        {
            Vector3 to = corners[i].Position;
            float length = Vector3.Distance(from, to);
            if (length > 0.01f && Crosses(from, to, a, b, out float t) && Mathf.Abs(Mathf.Lerp(from.y, to.y, t) - a.y) < 2.2f)
            {
                return walked + length * t;
            }
            walked += length;
            from = to;
        }
        return float.MaxValue;
    }

    /// <summary>Do the two segments cross seen from above? t = how far along the first one.</summary>
    private static bool Crosses(Vector3 p, Vector3 q, Vector3 a, Vector3 b, out float t)
    {
        float rx = q.x - p.x, rz = q.z - p.z, sx = b.x - a.x, sz = b.z - a.z;
        float cross = rx * sz - rz * sx;
        t = 0f;
        if (Mathf.Abs(cross) < 1e-5f)
        {
            return false;
        }
        float ax = a.x - p.x, az = a.z - p.z;
        t = (ax * sz - az * sx) / cross;
        float u = (ax * rz - az * rx) / cross;
        return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
    }

    public bool BlockingDoorNearby(float distSqr)
    {
        for (int i = 0; i < _allDoors.Count; i++)
        {
            var data = _allDoors[i];
            if (data.CurrentSqrMagnitude < distSqr && (data.Door == null || data.Door.DoorState != EDoorState.Open))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Doors in the bot's current nav voxel, refreshed by SearchForDoors on the ~0.5s path poll.
    /// Read-only view for DoorTacticClass.
    /// </summary>
    public IReadOnlyList<DoorDataStruct> AllDoors
    {
        get { return _allDoors; }
    }

    /// <summary>
    /// Closes a door for a door tactic. Deliberately does not touch Interacting, the interaction
    /// list or the collision-ignore flag: nothing in the tactic's path ticks is guaranteed to clear
    /// them again, and a stuck Interacting flag is exactly the door-jam bug fixed earlier (README 10-13).
    /// </summary>
    public bool TryCloseDoorForTactic(DoorDataStruct data)
    {
        if (data.Door == null || data.Door.DoorState != EDoorState.Open)
        {
            return false;
        }
        return InteractWithDoor(ref data, EInteractionType.Close);
    }

    /// <summary>
    /// Opens a shut door for a door tactic (jump peek), same no-tracking rules as TryCloseDoorForTactic.
    /// </summary>
    public bool TryOpenDoorForTactic(DoorDataStruct data)
    {
        if (data.Door == null || data.Door.DoorState != EDoorState.Shut)
        {
            return false;
        }
        return InteractWithDoor(ref data, EInteractionType.Open);
    }

    public bool TryInteractWithDoor(EInteractionType interactionType, float time, DoorDataStruct data)
    {
        if (!InteractWithDoor(ref data, interactionType))
        {
#if DEBUG
            Logger.LogDebug($"[{Bot.name}]:[{data.Door.Id}] failed to interact with door");
#endif
            Clear();
            return false;
        }
        _interactionDoors[_interactionDoorIndex] = data;
        RememberStamps(data);
        Interacting = true;
        ActiveDoor = data;
        InteractionType = interactionType;
        _doorInteractionEndTime = time + (IsDoorPullOpen(data, Bot.NavMeshPosition) ? 1.25f : 1f);
        Bot.Player.MovementContext.IgnoreInteractionCollision(data.Door.Collider, true);
        // The stuck-at-Interacting watchdog for this door lives in DoorHandler now (it watches
        // every door on the map via WorldInteractiveObject.OnDoorStateChanged, not just the ones
        // this bot personally opens) - see DoorHandler for why.
        return true;
    }

    /// <summary>
    /// Bypasses the DOOR_UPDATE_INTERVAL poll and forces the next SelectDoor call to rescan for
    /// doors immediately. Used when a bot is physically jammed against a shut door faster than the
    /// throttled scan can register it (typical while sprinting straight at one).
    /// </summary>
    public void ForceRecheck()
    {
        _nextDoorUpdateTime = 0f;
        _jammedUntil = Time.time + JAMMED_FALLBACK_WINDOW;
    }

    /// <summary>
    /// How long after a ForceRecheck (i.e. BotPathData.CheckStuck just confirmed the bot is
    /// physically wedged against a door) RaycastToDoors may use its closest-door proximity fallback.
    /// Outside this window the fallback stays off - see the comment on that fallback for why.
    /// </summary>
    private const float JAMMED_FALLBACK_WINDOW = 1f;

    private float _jammedUntil;

    /// <summary>
    /// Releases an in-progress door interaction right now instead of waiting for the next
    /// SelectDoor poll to notice _doorInteractionEndTime has passed. SelectDoor is only ever
    /// called from BotPathData.InteractWithDoor, which is only reached while SAINMoverClass
    /// keeps ticking the bot's active path - and that ticking stops the instant
    /// SAINActivationClass deactivates the bot's SAIN layers (player walks out of range, game
    /// ending, etc). If that happens mid-interaction, Interacting and the
    /// IgnoreInteractionCollision(true) set in TryInteractWithDoor were previously left in
    /// place indefinitely: the bot would sit wedged in the doorway with its own collision
    /// against that door disabled until something eventually re-ticked its path, at which
    /// point the stale timeout fired and collision snapped back on wherever the bot happened
    /// to be standing - or, if nothing ever re-ticked it, the bot could walk straight through
    /// the door the next time it was near it. Call this from anywhere that force-stops a bot's
    /// movement independent of the path tick loop (SAINActivationClass.SetActive/ManualUpdate).
    /// </summary>
    public void CancelInteraction()
    {
        if (!Interacting)
        {
            return;
        }
        // Confirms the SAINLayersActive-drops-mid-interaction window (see SAINActivationClass) is
        // actually being hit in real play, and that this recovery path is the one that caught it -
        // otherwise this exact case only shows up as an unexplained freecam-visible freeze/clip.
        Logger.LogWarning(
            $"[DoorOpener] [{Bot.name}] was mid-interaction with door [{ActiveDoor.Door?.Id}] when SAIN deactivated it - "
                + "restoring door collision immediately instead of leaving it frozen until reactivation."
        );
        Clear();
    }

    public DoorDataStruct GetActiveDoor()
    {
        if (_interactionDoors.Count > 0 && _interactionDoorIndex < _interactionDoors.Count)
        {
            return _interactionDoors[_interactionDoorIndex];
        }
        return ActiveDoor;
    }

    public bool SelectDoor(out EInteractionType interactionType, out DoorDataStruct currentDoor, IBotPathData pathData)
    {
        const float RAY_LENGTH = 3f;
        Vector3 botPosition = Bot.Position;
        float time = Time.time;

        if (Interacting)
        {
            if (_doorInteractionEndTime < time)
            {
                Clear();

                interactionType = EInteractionType.Open; // Default to open if interaction is done
                currentDoor = default;
                return false;
            }
            else
            {
                interactionType = InteractionType;
                currentDoor = _interactionDoors[_interactionDoorIndex];
                return true;
            }
        }

        if (NoInteractUntil > time)
        {
            interactionType = EInteractionType.Open;
            currentDoor = ActiveDoor;
            return false;
        }

        SearchForDoors(botPosition, time);

        if (_interactionDoors.Count == 0)
        {
            interactionType = EInteractionType.Open; // Default to open if no doors found
            currentDoor = ActiveDoor;
            return false;
        }

        CornerMoveData moveData = pathData.CurrentCornerMoveData;
        Ray ray = new() { origin = botPosition + Vector3.up, direction = moveData.CornerDirectionFromBotNormal * RAY_LENGTH };

        DoorDataStruct data = ActiveDoor;
        bool allowProximityFallback = _jammedUntil > time;
        if (!RaycastToDoors(out interactionType, ref data, out int index, RAY_LENGTH, ray, _interactionDoors, allowProximityFallback))
        {
            currentDoor = ActiveDoor;
            return false;
        }
        if (interactionType == EInteractionType.Close && DoorwayOccupied(data, time))
        {
            currentDoor = ActiveDoor;
            return false;
        }
        _interactionDoorIndex = index;
        _interactionDoors[index] = data;
        //bool value = TryInteractWithDoor(interactionType, time, ref data);
        currentDoor = data;
        return true;
    }

    /// <summary>
    /// Anyone other than this bot (squadmate, other bot, player) standing within this distance of the
    /// door's closed-position midpoint counts as "in the doorway".
    /// </summary>
    private const float DOORWAY_OCCUPIED_RADIUS = 1.5f;

    private const float DOORWAY_OCCUPIED_LOG_INTERVAL = 3f;
    private float _nextDoorwayOccupiedLogTime;

    /// <summary>
    /// 2026-09-24 field report: in a door-dense area, the first bot through a door turned back out
    /// and shut it (RecentlySelfOpened's 6s grace had already run out) while the squadmate following
    /// it was still in the doorway - the follower ended up wedged on the threshold and visibly
    /// clipped through the closing leaf. Nothing checked whether anyone was standing in the way
    /// before closing. Skip the close while the doorway is occupied; the bot re-evaluates next tick
    /// and closes it normally once the doorway is clear. Only runs for a Close about to happen, so
    /// the player scan is rare.
    /// </summary>
    private bool DoorwayOccupied(in DoorDataStruct data, float time)
    {
        var tracker = GameWorldComponent.Instance?.PlayerTracker;
        if (tracker == null)
        {
            return false;
        }
        Vector3 doorway = data.Link.MidClose;
        string myProfileId = Bot.ProfileId;
        foreach (PlayerComponent player in tracker.AlivePlayerArray)
        {
            if (player == null || player.ProfileId == myProfileId)
            {
                continue;
            }
            Vector3 offset = player.Position - doorway;
            if (Mathf.Abs(offset.y) > 2f)
            {
                continue;
            }
            offset.y = 0f;
            if (offset.sqrMagnitude < DOORWAY_OCCUPIED_RADIUS * DOORWAY_OCCUPIED_RADIUS)
            {
                if (time >= _nextDoorwayOccupiedLogTime)
                {
                    _nextDoorwayOccupiedLogTime = time + DOORWAY_OCCUPIED_LOG_INTERVAL;
                    Logger.LogWarning(
                        $"[DoorOpener] [{Bot.name}] held off closing door [{data.Door?.Id}] - [{player.Player?.Profile?.Nickname}] is in the doorway."
                    );
                }
                return true;
            }
        }
        return false;
    }

    private void Clear()
    {
        Bot.Player.MovementContext.IgnoreInteractionCollision(ActiveDoor.Door?.Collider, false);
        Interacting = false;
        _interactionDoorIndex = 0;
        ActiveDoor = new();
        _doorInteractionEndTime = 0;
        InteractionType = EInteractionType.Open;
    }

    private int _interactionDoorIndex;

    private void SearchForDoors(Vector3 botPosition, float time)
    {
        if (_nextDoorUpdateTime < time)
        {
            _nextDoorUpdateTime = time + DOOR_UPDATE_INTERVAL;
            BotOwner.AIData.SetPosToVoxel(botPosition);

            var lastVoxel = CurrentVoxel;
            CurrentVoxel = BotOwner.VoxelesPersonalData.CurVoxel;

            if (lastVoxel != CurrentVoxel)
            {
                _allDoors.Clear();
                if (CurrentVoxel != null)
                {
                    //Logger.LogDebug($"{CurrentVoxel.DoorLinks.Count} doors in voxel");
                    foreach (var link in CurrentVoxel.DoorLinks)
                    {
                        if (IsDoorOpenable(link.Door))
                        {
                            _allDoors.Add(new DoorDataStruct(link));
                        }
                    }
                }
                //Logger.LogDebug($"{AllDoors.Count} door data created");
            }

            _interactionDoors.Clear();
            for (int i = 0; i < _allDoors.Count; i++)
            {
                DoorDataStruct door = _allDoors[i];
                RestoreStamps(ref door);
                door.ManualUpdate(botPosition);
                if (door.InRangeToInteract(door.Door) && door.CanInteractByTime(time))
                {
                    _interactionDoors.Add(door);
                }
                _allDoors[i] = door;
            }
        }
    }

    private static bool FindDoorFromCollider(Collider collider, out DoorDataStruct data, out int index, List<DoorDataStruct> doors)
    {
        if (collider == null)
        {
            data = default;
            index = -1;
            return false;
        }
        data = default;
        for (index = 0; index < doors.Count; index++)
        {
            data = doors[index];
            if (data.Door.Collider == collider)
            {
                return true;
            }
            if (collider.GetComponent<NavMeshDoorLink>() == data.Link)
            {
                Logger.LogDebug($"Found NavMeshDoorLink from collider");
                return true;
            }
        }
        return false;
    }

    private static bool RaycastToDoors(
        out EInteractionType interactionType,
        ref DoorDataStruct data,
        out int index,
        float RAY_LENGTH,
        Ray ray,
        List<DoorDataStruct> doors,
        bool allowProximityFallback
    )
    {
        // Widened from 0.15f: a bot sprinting/retreating under combat steering smoothing doesn't always
        // face squarely at a door it's jammed against, and this narrow a cast can miss it every tick.
        const float SPHERECAST_RADIUS = 0.3f;
        const float SPHERECAST_DISTANCE = 1.5f;
        if (Physics.SphereCast(ray, SPHERECAST_RADIUS, out RaycastHit hit, SPHERECAST_DISTANCE, LayersMaskController.PlayerStaticDoorMask))
        {
#if DEBUG
            DebugGizmos.DrawLine(ray.origin, hit.point, Color.red, 0.25f, 30f, true);
#endif
            if (FindDoorFromCollider(hit.collider, out data, out index, doors))
            {
#if DEBUG
                Logger.LogDebug($"Found door from hit collider [PlayerStaticDoorMask] [{hit.collider.name}]");
#endif
                if (data.Door.DoorState == EDoorState.Open && AutoCloseAllowed && !RecentlySelfOpened(data))
                {
                    interactionType = EInteractionType.Close;
                    return true;
                }
                if (data.Door.DoorState == EDoorState.Shut)
                {
                    interactionType = EInteractionType.Open;
                    return true;
                }
            }
            else
            {
                //Logger.LogDebug($"Failed to find door, but we hit something on [PlayerStaticDoorMask] [{hit.collider.name}]");
            }
        }
        if (Physics.SphereCast(ray, SPHERECAST_RADIUS, out hit, SPHERECAST_DISTANCE, LayersMaskController.DoorLayer))
        {
            DebugGizmos.DrawLine(ray.origin, hit.point, Color.red, 0.25f, 30f, true);
            if (FindDoorFromCollider(hit.collider, out data, out index, doors))
            {
#if DEBUG
                Logger.LogDebug($"Found door from hit collider [DoorLayer] [{hit.collider.name}]");
#endif
                if (data.Door.DoorState == EDoorState.Open && AutoCloseAllowed && !RecentlySelfOpened(data))
                {
                    interactionType = EInteractionType.Close;
                    return true;
                }
                if (data.Door.DoorState == EDoorState.Shut)
                {
                    interactionType = EInteractionType.Open;
                    return true;
                }
            }
            else
            {
                //Logger.LogDebug($"Failed to find door, but we hit something on [DoorLayer] [{hit.collider.name}]");
            }
        }
        for (index = 0; index < doors.Count; index++)
        {
            data = doors[index];
            if (data.CurrentSqrMagnitude > RAY_LENGTH * RAY_LENGTH)
            {
                continue;
            }

            if (!CanInteract(data.Link))
            {
                continue;
            }

            Collider doorCollider = data.Door.Collider;
            if (doorCollider == null)
            {
                continue;
            }

            if (doorCollider.Raycast(ray, out hit, SPHERECAST_DISTANCE))
            {
#if DEBUG
                Logger.LogDebug($"hit door  [Door.collider.Raycast]");
                DebugGizmos.DrawLine(ray.origin, hit.point, Color.red, 0.25f, 30f, true);
#endif
                if (data.Door.DoorState == EDoorState.Open && AutoCloseAllowed && !RecentlySelfOpened(data))
                {
                    interactionType = EInteractionType.Close;
                    return true;
                }
                if (data.Door.DoorState == EDoorState.Shut)
                {
                    interactionType = EInteractionType.Open;
                    return true;
                }
            }
        }

        // Proximity fallback: every directional cast above missed. All candidates in `doors` were already
        // filtered to interaction range by DoorDataStruct.InRangeToInteract before reaching here (see
        // DoorOpener.SearchForDoors), so if a bot is jammed against a door but not squarely facing it
        // (typical while sprinting/retreating), just grab the nearest one instead of leaving it wedged
        // until its facing happens to line up.
        //
        // 2026-09-24 code review: this used to run on EVERY path tick whenever the directional casts
        // missed - which is the normal case when simply walking down a hallway or through an already-
        // open doorway, not just when jammed. So any door within 3m in any direction got picked: bots
        // opened side doors they were only walking past, and closed open doors (opened by a player or
        // a squadmate, so not covered by RecentlySelfOpened) they were in the middle of walking
        // through - a follower shutting the door its leader just opened, then having to reopen it.
        // Now only allowed while CheckStuck has actually confirmed the bot is wedged against a door
        // (ForceRecheck -> JAMMED_FALLBACK_WINDOW), and only ever opens a shut door: a jammed bot
        // needs a closed door out of its way, never an open one shut in front of it.
        index = -1;
        if (allowProximityFallback)
        {
            var closestSqr = float.MaxValue;
            for (var i = 0; i < doors.Count; i++)
            {
                var candidate = doors[i];
                if (!CanInteract(candidate.Link)) continue;
                if (candidate.Door.DoorState != EDoorState.Shut) continue;
                if (candidate.CurrentSqrMagnitude >= closestSqr) continue;
                closestSqr = candidate.CurrentSqrMagnitude;
                index = i;
            }
            if (index >= 0)
            {
                data = doors[index];
                // A door left with a stale interaction record ignores Open requests forever - repair it first.
                SAIN.Components.DoorHandler.SyncInteraction(data.Door, "jammedBot");
                Logger.LogWarning($"[DoorOpener] [{data.Door.Id}] jammed with no directional door hit - opening closest in-range shut door as fallback");
                interactionType = EInteractionType.Open;
                return true;
            }
        }

        interactionType = EInteractionType.Open; // Default to open if no doors found
        return false;
    }

    // (08-29 field report, Korean discord: a bot fleeing/fighting through a doorway
    // sometimes ran face-first into the SAME door it had just opened, for ~15s until
    // it "gave up" and reopened it.) every branch above treats ANY Open door in range
    // as something to close, with no notion of "I'm the one who just opened this and
    // haven't finished walking through it yet". a bot that lingers at the threshold
    // under combat steering (backpedaling, reacting to fire, group holdup) easily
    // takes longer than a clean walk-through, so the moment it re-evaluates doors it
    // decides to shut the one it's still standing in — then paths straight at the now-
    // closed door it thinks is open. LastCloseTime is stamped (InteractWithDoor) the
    // instant we start opening a Shut door, so a short grace window on it is a direct,
    // minimal fix: don't reconsider closing a door for a few seconds after WE opened
    // it, regardless of how long the bot dawdles at the threshold.
    private const float JUST_OPENED_GRACE = 6f;

    /// <summary>
    /// zzap: while a sprint ram is running the bot must not stop to open the shut door it is sprinting into (the ram needs
    /// the door still Shut when the bot hits it). Set for the length of the charge only (DoorTacticClass room clear, DoorRammer).
    /// </summary>
    public float NoInteractUntil { get; set; }

    /// <summary>
    /// zzap: F6 General > Door Tactics (zzap) > Bots Close Open Doors In Their Way (default off).
    /// </summary>
    private static bool AutoCloseAllowed
    {
        get { return GlobalSettingsClass.Instance?.General?.DoorTactics?.AutoCloseDoors == true; }
    }

    private static bool RecentlySelfOpened(in DoorDataStruct data)
        => Time.time - data.LastCloseTime < JUST_OPENED_GRACE;

    // ...except the grace above could not actually work, and neither could
    // DoorDataStruct.CanInteractByTime, because nothing kept the timestamps alive.
    //
    // DoorDataStruct is a STRUCT held in two Lists. InteractWithDoor stamps LastOpenTime
    // / LastCloseTime / LastInteractTime on its `ref data`, and TryInteractWithDoor
    // writes that back into _interactionDoors - but never into _allDoors. SearchForDoors
    // then does _interactionDoors.Clear() and rebuilds the whole list out of _allDoors
    // every DOOR_UPDATE_INTERVAL, so every stamp is thrown away within 0.5s. _allDoors
    // itself is also rebuilt from scratch whenever the bot's voxel changes - which, at a
    // doorway, is exactly when it is walking through.
    //
    // So RecentlySelfOpened read a LastCloseTime of 0 on essentially every call and
    // answered "no, I did not just open this", and the bot went right back to closing
    // the door it had opened a second ago. That is the open-close-open-close loop in the
    // 2026-09-15 report ("the door opening and closing animation is what happens first,
    // then it is stuck"), and it is why the 08-29 grace window never changed anything.
    //
    // Keep the three stamps here instead, keyed by the door link id, where neither list
    // rebuild can reach them. One small dictionary per bot, entries the size of three
    // floats, and it dies with the bot.
    private readonly Dictionary<int, DoorStamps> _stamps = [];

    private readonly struct DoorStamps(float interact, float open, float close)
    {
        internal readonly float Interact = interact;
        internal readonly float Open = open;
        internal readonly float Close = close;
    }

    private void RememberStamps(in DoorDataStruct data)
    {
        _stamps[data.Id] = new DoorStamps(data.LastInteractTime, data.LastOpenTime, data.LastCloseTime);
    }

    private void RestoreStamps(ref DoorDataStruct data)
    {
        if (!_stamps.TryGetValue(data.Id, out var stamps)) return;
        // Only ever move them forward. A struct that still carries this tick's stamps
        // must not be rolled back to an older remembered value.
        if (stamps.Interact > data.LastInteractTime) data.LastInteractTime = stamps.Interact;
        if (stamps.Open > data.LastOpenTime) data.LastOpenTime = stamps.Open;
        if (stamps.Close > data.LastCloseTime) data.LastCloseTime = stamps.Close;
    }

    private static bool IsDoorOpenable(Door door)
    {
        if (!door.enabled || !door.gameObject.activeInHierarchy || !door.Operatable)
        {
            return false;
        }
        //if (!ModDetection.ProjectFikaLoaded &&
        //    GlobalSettingsClass.Instance.General.Doors.DisableAllDoors &&
        //    GameWorldComponent.Instance.Doors.DisableDoor(door))
        //{
        //    return false;
        //}
        return true;
    }

    private float _nextDoorUpdateTime;

    private static bool CanInteract(NavMeshDoorLink link)
    {
        if (!link.ShallInteract())
        {
            return false;
        }
        if (!link.Door.enabled || !link.Door.gameObject.activeInHierarchy || !link.Door.Operatable)
        {
            return false;
        }
        return true;
    }

    private bool InteractWithDoor(ref DoorDataStruct data, EInteractionType type)
    {
        if (data.Door == null)
        {
            return false;
        }
        switch (data.Door.DoorState)
        {
            case EDoorState.Shut:
                data.LastCloseTime = Time.time;
                break;

            case EDoorState.Open:
                data.LastOpenTime = Time.time;
                break;

            default:
                return false;
        }
        data.LastInteractTime = Time.time;
        // 10/14: a rammed door the bot then used by hand - log what the leaf looked like (the journal only had the ram)
        if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn
            && (BotDoorBreacher.RecentlyBreached(data.Door, 30f) || ReversedLeafUnjam.IsReversed(data.Door)))
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                $"[DoorHand] [{Bot.name}] {type} door {data.Door.GetInstanceID()} by hand - before: {BotDoorBreacher.DescribeLeaf(data.Door)} "
                    + $"| layer {BotOwner.Brain?.ActiveLayerName()} | at ({Bot.Position.x:0},{Bot.Position.z:0})");
        }
        Player.MovementContext.ResetCanUsePropState();
        var interactionResult = Door.Interact(Player, type);
        if (interactionResult.Succeeded)
        {
            //Logger.LogDebug("Success");
            switch (type)
            {
                case EInteractionType.Breach:
                    Player.StartInteraction(data.Door, interactionResult.Value, null);
                    break;

                default:
                    Player.ExecuteInteraction(data.Door, interactionResult.Value);
                    break;
            }
            return true;
        }
        return false;
    }


    public bool ShallKickOpen(Door door, EInteractionType Etype)
    {
        if (Etype != EInteractionType.Open)
        {
            return false;
        }
        if (!WantToKick())
        {
            return false;
        }
        // SlidingDoor: a kick turned the other way (DualSideDoorBreach) is a negative "angle" = no slide at all (see BotDoorBreacher.IsSliding)
        if (BotDoorBreacher.IsSliding(door))
        {
            return false;
        }
        var breakInParameters = door.GetBreakInParameters(Bot.Position);
        return door.BreachSuccessRoll(breakInParameters.InteractionPosition);
    }

    private bool WantToKick()
    {
        var enemy = Bot.GoalEnemy;
        if (enemy != null)
        {
            if (Bot.Info.PersonalitySettings.General.KickOpenAllDoors)
            {
                return true;
            }
            if (BotOwner.Memory.IsUnderFire)
            {
                return true;
            }
            float? timeSinceSeen = enemy.TimeSinceSeen;
            if (timeSinceSeen != null)
            {
                if (timeSinceSeen.Value < 3f)
                {
                    return true;
                }
                if (timeSinceSeen.Value < 5f && enemy.InLineOfSight)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static bool IsDoorPullOpen(DoorDataStruct doorData, Vector3 botPosition)
    {
        Vector3 doorOpenPos = doorData.Link.Open2;
        Vector3 doorPos = doorData.Link.transform.position;
        Vector3 openDirection = (doorOpenPos - doorPos).normalized;
        Vector3 botDirection = (botPosition - doorPos).normalized;
        float dotProduct = Vector3.Dot(openDirection, botDirection);
        return dotProduct > 0;
    }

    public DoorDataStruct ActiveDoor = new();
    private float _doorInteractionEndTime;
}
