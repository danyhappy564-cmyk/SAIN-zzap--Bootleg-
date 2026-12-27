using SAIN.Helpers;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.Ballistics;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.Classes.WeaponFunction;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// Door tactics used by skilled players, driven from the SAIN combat layer (ECombatDecision.DoorTactic)
/// so ORBIT, which only watches for the "SAIN : Combat Layer" name, sees an ordinary SAIN fight.
///
/// Plans (picked by personality when the enemy was last known inside a room behind a nearby door):
///   Peek   - GigaChad/Chad: stack beside the doorway (a shut door is opened from the side), jump peek or
///            run-by peek, optional step peeks, then hold the doorway for a few seconds.
///   Trap   - GigaChad/SnappingTurtle: stack beside the door and hold it (the door is left as it is).
///   Ambush - Rat: stack beside the door crouched and silent, wait for the enemy to come out.
///   Clear  - GigaChad/Chad/Wreckless/Normal: go in instead of creeping through the doorway muzzle first (user: players
///            wait in the room corner for that). Stack, open from the side, then 0-2 fake grenade draws mixed in (the
///            enemy can't tell if a real one comes - running out cancels it, gun back on the door), then either a real
///            grenade into the room and the dash in right after the blast, or straight away a short hard dash inside.
///
/// Any time the enemy becomes visible SAIN's normal decisions (StandAndShoot first) take over and
/// the tactic ends. Every start, step change and result is logged as [DoorTactic] when
/// the F6 setting General > Door Tactics (zzap) > Diagnostic Logs is on.
/// </summary>
public partial class DoorTacticClass : BotComponentClassBase
{
    public enum EPlan
    {
        None,
        Peek,
        Trap,
        Ambush,
        Overwatch,
        RearGuard,
        Clear,
    }

    public enum EStep
    {
        None,
        MoveToStack,
        MoveToOverwatch,
        OpenDoorFromSide,
        PeekOut,
        PeekBack,
        FakeNadeDraw,
        FakeNadeHolster,
        FakeHealStart,
        FakeHealCancel,
        Hold,
        StepPeekOut,
        StepPeekBack,
        RunByAcross,
        RunByTurn,
        RunByBack,
        RunBySettle,
        ClearFakeDraw,
        ClearFakeHolster,
        ClearThrow,
        ClearWait,
        ClearDash,
        // zzap sprint ram (BotDoorBreacher): only reachable while F6 Bot Sprint Ram is on.
        ModRamRunUp,
        ModRamCharge,
    }

    private const float MAX_BOT_DOOR_DIST = 8f;
    private const float MAX_ENEMY_DOOR_DIST = 12f;
    private const float MIN_ENEMY_DEPTH = 0.6f;
    private const float MIN_BOT_DEPTH = 0.3f;
    // zzap (user 2026-10-02: "camped in a room - never a grenade or a fake, they opened the door and walked in"): was 25s
    // (first door tactic, 9/26). The stalemate boost added 9/28 for exactly this camper (2a4189ce: "quiet in a room for
    // 10-60s -> act on the door, clear with a grenade") was cut off at 25s by it - in the 14:38 sim the boost fired 3 times
    // against 15,369 "lastKnownTooOld" rejects. 60s = the stalemate window.
    private const float MAX_TIME_SINCE_KNOWN = 60f;
    private const float STACK_DEPTH = 0.9f;
    private const float STACK_SIDE_GAP = 0.7f;
    private const float PEEK_DEPTH = 1.25f;
    private const float PEEK_LOOK_TIME = 0.15f;
    private const float EMERGENCY_WINDOW_AFTER_FAKE = 2.5f;
    // Longest the fake grenade may stay out waiting for the draw to land; the heal/stim hard caps.
    private const float FAKE_NADE_SHOW_TIME = 1.2f;
    private const float FAKE_HEAL_SHOW_TIME = 0.4f;
    private const float FAKE_STIM_SHOW_TIME = 0.3f;
    // 3.2 (was 2.5): the run-by now ends on an angle ~2.5m off the frame (gun on the doorway, not 0.9m beside it).
    private const float FAKE_MAX_DOOR_DIST = 3.2f;
    // Room enemy heard/located within this long for a fake at the frame to make sense. 15s (was 8): the walk to the
    // stack alone takes 3-6s, so 8s threw away most planned fakes (8 sims: 48 planned, 13 done, 8 "enemyInfoOld").
    // 60s (10/2): matches the start gate above - a camper quiet 20-60s is exactly who the fake is meant to bait out, and a
    // tighter fake gate than start gate drops the planned fake at the frame (same lesson as the 10m/12m distance mismatch).
    private const float FAKE_MAX_INFO_AGE = MAX_TIME_SINCE_KNOWN;
    // How far in the room he may be for a fake to be worth it. 14m (was 10): the tactic itself starts with him up to 12m from
    // the door, so on Factory's big rooms every planned fake was dropped at the frame (10/2 sim: 3 of 3 "enemyNotNearDoor").
    private const float FAKE_MAX_ENEMY_DOOR_DIST = MAX_ENEMY_DOOR_DIST + 2f;
    // A momentary occlusion mid-fight is not "he's in the room behind that door": 45 of 102 sessions that never reached
    // the door ended within 1s, 73% of them started with the enemy seen 0.1s earlier (8 sims) - and each one put that
    // door on a 60s cooldown.
    private const float MIN_UNSEEN_TO_START = 1.5f;
    // Sessions that fizzle this fast (enemy back in sight, rush, other decision) only get a short cooldown.
    private const float FIZZLE_TIME = 1.5f;
    private const float EMERGENCY_MIN_RETREAT_TIME = 1.5f;
    private const float ARRIVE_DIST = 0.6f;
    private const float MOVE_STEP_TIMEOUT = 12f;
    private const float SESSION_MAX_TIME = 150f;
    private const float DOOR_COOLDOWN_AFTER_SESSION = 60f;
    private const float DOOR_COOLDOWN_AFTER_ROLL_FAIL = 25f;
    private const float GLOBAL_COOLDOWN = 8f;
    private const float FAIL_COOLDOWN = 30f;
    private const float VERBOSE_LOG_INTERVAL = 10f;

    public DoorTacticClass(BotComponent bot)
        : base(bot)
    {
        CanEverTick = false;
        TacticDiagnostics.OnBotCreated();
    }

    public bool Active
    {
        get { return _session != null; }
    }

    public EPlan Plan
    {
        get { return _session?.Plan ?? EPlan.None; }
    }

    public EStep Step
    {
        get { return _session?.Step ?? EStep.None; }
    }

    /// <summary>
    /// Where the action should point the bot's view this tick, or null to use SAIN's normal steering.
    /// </summary>
    public Vector3? LookTarget
    {
        get { return _session?.LookTarget; }
    }

    // ---------------------------------------------------------------- decision

    /// <summary>
    /// Called from EnemyDecisionClass once aggressive actions are allowed. Returns true while a
    /// tactic is running, or when a new one was just started.
    /// </summary>
    public bool ShallUse(Enemy enemy, out string reason)
    {
        if (_session != null)
        {
            if (_session.Enemy != enemy)
            {
                End("goalEnemyChanged");
                reason = "goalEnemyChanged";
                return false;
            }
            if (Time.time - _session.StartTime > SESSION_MAX_TIME)
            {
                End("sessionTimeout");
                reason = "sessionTimeout";
                return false;
            }
            reason = $"active:{_session.Plan}/{_session.Step}";
            return true;
        }

        if (TryStartSupportRole(enemy, out reason))
        {
            return true;
        }

        if (!TryStart(enemy, false, out reason))
        {
            CountReject("door.reject", reason);
            LogVerbose(reason);
            return false;
        }
        return true;
    }

    /// <summary>
    /// zzap: the hidden-enemy utility picked Hold and the enemy is in a room behind a door close by -> hold that door
    /// from beside the frame (room trap, any personality; Rat silent and low) instead of a plain freeze in the open
    /// (13th sim: Hold was the top pick 489 times, none of them at a door). No chance roll - the utility already decided.
    /// </summary>
    /// <param name="shortHold">From a push that won't go through the doorway: hold 8-15s, then decide again.</param>
    public bool ShallHoldDoor(Enemy enemy, out string reason, bool shortHold = false)
    {
        if (_session != null)
        {
            return ShallUse(enemy, out reason);
        }
        if (!TryStart(enemy, true, out reason, shortHold))
        {
            CountReject("door.holdReject", reason);
            return false;
        }
        return true;
    }

    /// <summary>
    /// zzap (user 2026-10-02: "camped in a room, never saw a grenade or a fake - they opened the door and walked in"): the
    /// search path. A camper goes quiet, the door tactics stop at 25s of no info ("lastKnownTooOld" 15k times in the 14:38
    /// sim) and SAIN's search just walks through the door. Now a bot searching toward a room behind a door clears it
    /// first (BuildClear: fakes / real grenade / dash, weighted for a quiet enemy).
    /// </summary>
    public bool ShallClearOnSearch(Enemy enemy, out string reason)
    {
        if (_session != null)
        {
            return ShallUse(enemy, out reason);
        }
        if (!Settings.SearchRoomClear || !Settings.RoomClear)
        {
            reason = "disabled";
            return false;
        }
        if (!TryStart(enemy, false, out reason, false, true))
        {
            CountReject("door.searchReject", reason);
            return false;
        }
        return true;
    }

    /// <summary>
    /// Is the enemy's last known position in a room behind a door close to the bot (same test the tactics use)? Cached
    /// for 0.5s per enemy - asked by the decision code every tick.
    /// </summary>
    public bool EnemyBehindDoor(Enemy enemy)
    {
        if (enemy == null)
        {
            return false;
        }
        float time = Time.time;
        if (ReferenceEquals(enemy, _behindDoorEnemy) && time < _behindDoorUntil)
        {
            return _behindDoor;
        }
        _behindDoorEnemy = enemy;
        _behindDoorUntil = time + 0.5f;
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        _behindDoor = known != null && FindDoor(known.Value, out _, out _);
        return _behindDoor;
    }

    private Enemy _behindDoorEnemy;
    private float _behindDoorUntil;
    private bool _behindDoor;

    /// <summary>
    /// The open doorway (floor center) into the room the enemy was last known in, and the direction into that room -
    /// for grenades rolled in through the door.
    /// </summary>
    public bool DoorToward(Enemy enemy, out Vector3 doorCenter, out Vector3 intoRoom)
    {
        doorCenter = default;
        intoRoom = default;
        Vector3? known = enemy?.KnownPlaces.LastKnownPosition;
        if (known == null || !FindDoor(known.Value, out DoorGeometry geo, out _))
        {
            return false;
        }
        if (geo.Data.Door == null || geo.Data.Door.DoorState != EDoorState.Open)
        {
            return false;
        }
        doorCenter = geo.Center;
        intoRoom = -geo.BotSide;
        return true;
    }

    /// <summary>
    /// zzap: a squad role (overwatch / rear guard) handed over by the mate working a door. Checked early in the hidden-enemy
    /// decision - before, only the push path ever looked at it, so roles mostly expired unstarted (3 sims: 7 assigned,
    /// 2 started).
    /// </summary>
    public bool ShallStartSupportRole(Enemy enemy, out string reason)
    {
        reason = string.Empty;
        if (_session != null || _pendingRole == null)
        {
            return false;
        }
        return TryStartSupportRole(enemy, out reason);
    }

    private static readonly HashSet<string> _uncountedRejects = new() { "disabled", "personalityNoTactics", "enemyVisibleOrNull", "holdDoorDisabled" };

    // Funnel: why a hidden enemy did NOT get a door tactic (13th sim: Push top 467 times -> 29 door starts, no reasons kept).
    private static void CountReject(string prefix, string reason)
    {
        if (!TacticDiagnostics.CountOn || string.IsNullOrEmpty(reason))
        {
            return;
        }
        int cut = reason.IndexOf('(');
        string key = cut > 0 ? reason.Substring(0, cut) : reason;
        if (!_uncountedRejects.Contains(key))
        {
            TacticDiagnostics.Count($"{prefix}.{key}");
        }
    }

    /// <summary>
    /// Door id of the tactic this bot is leading, or -1. Read by squad support bots every tick.
    /// </summary>
    public int LeadingDoorId
    {
        get { return _session != null && !_session.IsSupport ? _session.Door.Id : -1; }
    }

    /// <summary>zzap (2026-11-04): door tactics on for this bot - its bot type's switch, else the ZZAP tab's.</summary>
    private bool TacticsOn => SAINZzapBotSettings.Allows(Bot.Info.Zzap?.DoorTactics ?? EZzapToggle.Global, Settings.Enabled);

    private bool TryStart(Enemy enemy, bool holdStance, out string reason, bool shortHold = false, bool searchClear = false)
    {
        if (!TacticsOn)
        {
            reason = "disabled";
            return false;
        }
        // A failed push roll only means "don't push this door": holding it from the side is still on.
        bool rollCooldownOnly = holdStance && _cooldownFromRoll;
        if (_nextAllowedTime > Time.time && !rollCooldownOnly)
        {
            reason = "globalCooldown";
            return false;
        }
        if (FarFight.SkipStart(Bot, enemy, "door"))
        {
            reason = "farFromPlayers";
            return false;
        }
        EPersonality personality = Bot.Info.Personality;
        bool testMode = Settings.TestModeAllPmcGigaChad && Bot.Info.Profile.IsPMC;
        if (testMode)
        {
            personality = EPersonality.GigaChad;
        }
        if (holdStance && (!Settings.RoomTrap || !Settings.HoldStanceDoorTrap))
        {
            reason = "holdDoorDisabled";
            return false;
        }
        float baseChance = holdStance ? 1f : searchClear ? Settings.SearchRoomClearChance / 100f : GetBaseChance(personality);
        if (baseChance <= 0f)
        {
            reason = "personalityNoTactics";
            return false;
        }
        if (enemy == null || enemy.IsVisible)
        {
            reason = "enemyVisibleOrNull";
            return false;
        }
        Vector3? lastKnown = enemy.KnownPlaces.LastKnownPosition;
        if (lastKnown == null)
        {
            reason = "noLastKnown";
            return false;
        }
        bool resumeCandidate = Settings.ResumeAfterThirdParty
            && _resumeUntil > Time.time
            && _resumeEnemyId == enemy.EnemyProfileId;
        if (!resumeCandidate && enemy.Seen && enemy.TimeSinceSeen < MIN_UNSEEN_TO_START)
        {
            reason = "justLostSight";
            return false;
        }
        float maxSinceKnown = searchClear ? Settings.SearchRoomClearMaxInfoAge
            : resumeCandidate ? Mathf.Max(MAX_TIME_SINCE_KNOWN, Settings.ResumeWindow) : MAX_TIME_SINCE_KNOWN;
        if (enemy.TimeSinceLastKnownUpdated > maxSinceKnown)
        {
            reason = "lastKnownTooOld";
            return false;
        }
        if (!FindDoor(lastKnown.Value, out DoorGeometry geo, out reason))
        {
            return false;
        }
        // After the door is known: enemies heard on the room side of it are the room problem itself (a squad in there),
        // not a third party - before, a second enemy in the room blocked every door tactic.
        if (OtherEnemyActive(enemy, geo.Center, geo.BotSide, out string otherEnemy))
        {
            // Also stops the third-party resume from pulling the bot back to the door while that enemy is around.
            reason = $"otherEnemyActive({otherEnemy})";
            return false;
        }

        float time = Time.time;
        if (_doorCooldowns.TryGetValue(geo.Data.Id, out float until) && until > time && !(rollCooldownOnly && geo.Data.Id == _rollFailedDoor))
        {
            reason = "doorCooldown";
            return false;
        }

        if (DoorClaimedByOther(geo.Data.Id, out string holder))
        {
            reason = $"doorClaimedBy({holder})";
            TacticDiagnostics.Count("door.skipClaimedBySomeoneElse");
            return false;
        }
        if (Settings.SquadChecks && SquadOrFlankProblem(geo.Center, geo.BotSide, enemy, out string squadReason, false, null))
        {
            reason = squadReason;
            return false;
        }

        bool resuming = resumeCandidate && _resumeDoorId == geo.Data.Id;
        // zzap stalemate: the enemy has gone quiet in a room for 10-60s (camping behind a closed door - field report: bots
        // just held far away until a third party showed up) -> much more likely to act on the door now.
        float quiet = enemy.TimeSinceLastKnownUpdated;
        bool stalemate = quiet >= 10f && quiet <= 60f;
        float chance = testMode ? 1f : Mathf.Clamp01(baseChance * Settings.ChanceMultiplier * (stalemate && !searchClear ? 1.8f : 1f));
        if (stalemate && !holdStance && !searchClear)
        {
            TacticDiagnostics.Count("door.stalemateBoost");
        }
        if (resuming)
        {
            _resumeUntil = 0f;
            TacticDiagnostics.Count("door.resume");
            if (LogOn) Log($"{Who()} RESUME door {geo.Data.Id} after third party ({_resumeReason}), no re-roll");
        }
        else if (!holdStance && Random.value > chance)
        {
            _doorCooldowns[geo.Data.Id] = time + DOOR_COOLDOWN_AFTER_ROLL_FAIL;
            _nextAllowedTime = time + GLOBAL_COOLDOWN;
            _cooldownFromRoll = true;
            _rollFailedDoor = geo.Data.Id;
            reason = $"rollFailed({chance:0.00})";
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.rollFailed.{personality}");
            if (LogOn) Log($"{Who()} skipped door {geo.Data.Id}: chance roll failed ({chance:0.00}), door cooldown {DOOR_COOLDOWN_AFTER_ROLL_FAIL}s");
            return false;
        }

        Session session = BuildSession(personality, enemy, geo, holdStance, out reason, searchClear);
        if (session != null && shortHold)
        {
            session.HoldTime = Mathf.Min(session.HoldTime, Random.Range(8f, 15f));
        }
        // Can the bot actually walk to its spot beside the frame? (8 sims: sessions ending "noPath:MoveToStack" after 0.0s,
        // the same bot again 60s later.) A loop round through other rooms doesn't count either.
        if (session != null && !StackReachable(session, out string pathWhy))
        {
            // The near edge needs a long way round (a leaf, railing or wall in the corridor - 10/2 sim: 5 "stackPathDetour"):
            // try the frame's other edge before giving up on the door.
            float usedEdge = Mathf.Sign(Vector3.Dot(session.Stack - geo.Center, geo.Axis));
            Vector3 nearStack = session.Stack;
            if (usedEdge != 0f && FindStackPoint(geo, -usedEdge, out Vector3 otherStack, true))
            {
                session.Stack = otherStack;
                if (StackReachable(session, out string otherWhy))
                {
                    TacticDiagnostics.Count("door.stackOtherEdge");
                    pathWhy = null;
                }
                else
                {
                    session.Stack = nearStack;
                    pathWhy = otherWhy;
                }
            }
            if (pathWhy != null)
            {
                session = null;
                reason = pathWhy;
            }
        }
        if (session == null)
        {
            _doorCooldowns[geo.Data.Id] = time + DOOR_COOLDOWN_AFTER_ROLL_FAIL;
            _nextAllowedTime = time + GLOBAL_COOLDOWN;
            _cooldownFromRoll = false;
            if (LogOn) Log($"{Who()} could not plan at door {geo.Data.Id}: {reason}");
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.planFailed.{reason}");
            return false;
        }

        session.FromHold = holdStance;
        session.FromSearch = searchClear;
        _session = session;
        _doorClaims[ClaimKey(geo.Data.Id)] = new DoorClaim(Bot.ProfileId, Bot.name, Time.time + SESSION_MAX_TIME);
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count(holdStance ? $"door.start.hold.{session.Plan}" : searchClear ? $"door.start.search.{session.Plan}" : $"door.start.{personality}.{session.Plan}");
        if (LogOn) Log(
            $"{Who()} START plan={session.Plan}{(holdStance ? " (hold stance)" : searchClear ? " (search: clear before entering)" : "")} door={geo.Data.Id} doorState={geo.Data.Door.DoorState} "
                + $"botDist={geo.BotDistance:0.0}m enemyDepth={geo.EnemyDepth:0.0}m sinceKnown={enemy.TimeSinceLastKnownUpdated:0.0}s "
                + $"fakeNade={session.WantFakeNade} fakeHeal={session.WantFakeHeal} hold={session.HoldTime:0}s"
        );
        PlanDoorMods(session, personality, holdStance);
        SetStep(session.FirstStep, "start");
        if (Settings.SquadRoles)
        {
            AssignSquadRoles(session, geo);
        }
        reason = $"start:{session.Plan}";
        return true;
    }

    private bool StackReachable(Session s, out string why)
    {
        why = null;
        float straight = HorizontalDistance(Bot.Position, s.Stack);
        if (straight < ARRIVE_DIST * 1.5f)
        {
            return true;
        }
        if (!Bot.Mover.CanGoToPoint(s.Stack, out NavMeshPath path, true))
        {
            why = "noPathToStack";
            return false;
        }
        // 10/12 sim: both Peek plans of the raid died here (doors on a level change, stairs make the walk long). A peek is
        // done from outside the door, so it may take a somewhat longer way than a Clear/Trap stack; the numbers go to the log.
        float length = PathLength(path);
        float limit = s.Plan == EPlan.Peek ? Mathf.Max(20f, straight * 4f) : Mathf.Max(14f, straight * 3f);
        if (length > limit)
        {
            why = "stackPathDetour";
            if (LogOn) Log($"{Who()} stack path {length:0}m vs straight {straight:0}m (limit {limit:0}m, plan {s.Plan}, height diff {s.Stack.y - Bot.Position.y:0.0}m)");
            return false;
        }
        return true;
    }

    private static float GetBaseChance(EPersonality personality)
    {
        switch (personality)
        {
            case EPersonality.GigaChad:
                return Settings.GigaChadChance / 100f;
            case EPersonality.Chad:
                return Settings.ChadChance / 100f;
            case EPersonality.SnappingTurtle:
                return Settings.SnappingTurtleChance / 100f;
            case EPersonality.Rat:
                return Settings.RatChance / 100f;
            case EPersonality.Wreckless:
                return Settings.RoomClear ? Settings.RoomClearWrecklessChance / 100f : 0f;
            case EPersonality.Normal:
                return Settings.RoomClear ? Settings.RoomClearNormalChance / 100f : 0f;
            default:
                return 0f;
        }
    }

    // ---------------------------------------------------------------- geometry

    private struct DoorGeometry
    {
        public DoorDataStruct Data;
        public Vector3 Center;
        public Vector3 Axis;
        public Vector3 BotSide;
        public float HalfWidth;
        public float BotDistance;
        public float EnemyDepth;
    }

    private bool FindDoor(Vector3 enemyPos, out DoorGeometry best, out string reason)
    {
        best = default;
        var doors = Bot.DoorOpener.AllDoors;
        if (doors == null || doors.Count == 0)
        {
            reason = "noDoorsInVoxel";
            return false;
        }

        Vector3 botPos = Bot.Position;
        float bestDist = float.MaxValue;
        bool found = false;
        reason = "noDoorBetween";

        for (int i = 0; i < doors.Count; i++)
        {
            DoorDataStruct data = doors[i];
            if (data.Door == null || data.Link == null)
            {
                continue;
            }
            EDoorState state = data.Door.DoorState;
            if (state != EDoorState.Open && state != EDoorState.Shut)
            {
                continue;
            }

            ClosedSegment(data.Link, out Vector3 closedA, out Vector3 closedB);
            Vector3 center = (closedA + closedB) * 0.5f;
            Vector3 axis = closedB - closedA;
            axis.y = 0f;
            float width = axis.magnitude;
            if (width < 0.4f)
            {
                continue;
            }
            axis /= width;
            Vector3 normal = Vector3.Cross(Vector3.up, axis);

            Vector3 toBot = botPos - center;
            toBot.y = 0f;
            float botDist = toBot.magnitude;
            if (botDist > MAX_BOT_DOOR_DIST || botDist >= bestDist)
            {
                continue;
            }
            // 10/12 sims: 3 of 4 peek picks died at "stack path 107m vs 6m straight" - the horizontally nearest door was a
            // floor above/below (height is ignored above), lost the plan and shadowed the right door for the cooldown.
            if (Mathf.Abs(data.Link.BottomY - botPos.y) > 1.8f)
            {
                continue;
            }

            Vector3 toEnemy = enemyPos - center;
            toEnemy.y = 0f;
            if (toEnemy.magnitude > MAX_ENEMY_DOOR_DIST)
            {
                continue;
            }

            float botDot = Vector3.Dot(toBot, normal);
            float enemyDot = Vector3.Dot(toEnemy, normal);
            if (Mathf.Abs(botDot) < MIN_BOT_DEPTH || Mathf.Abs(enemyDot) < MIN_ENEMY_DEPTH)
            {
                continue;
            }
            if (Mathf.Sign(botDot) == Mathf.Sign(enemyDot))
            {
                continue;
            }

            // The link's Close1/Close2_Normal/MidClose sit at door height, not on the floor; every stack/peek/
            // close point sampled from there was >0.7m above the navmesh -> "noStackPointOnNavmesh" on every
            // door in the first two raids. Drop the center to the floor on the bot's side.
            center = FloorPoint(data.Link, center, normal * Mathf.Sign(botDot));

            best = new DoorGeometry
            {
                Data = data,
                Center = center,
                Axis = axis,
                BotSide = normal * Mathf.Sign(botDot),
                HalfWidth = width * 0.5f,
                BotDistance = botDist,
                EnemyDepth = Mathf.Abs(enemyDot),
            };
            bestDist = botDist;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// Samples the navmesh near a planned point and rejects results that snapped through the wall
    /// onto the enemy's side of the door.
    /// </summary>
    private static readonly float[] STACK_DEPTHS = { STACK_DEPTH, 1.3f, 0.6f, 1.8f };
    private static readonly float[] STACK_GAPS = { STACK_SIDE_GAP, 0.4f, 1.1f, 0.15f };

    /// <summary>
    /// Beside the frame on the bot's side. The first test (Customs) failed with the single 0.9m/0.7m spot on
    /// several doors (frame close to a corner or a narrow corridor), so try a few depths/gaps on both edges,
    /// preferring the edge closer to the bot. The spot must stay outside the doorway's width (not visible
    /// straight through the opening).
    /// </summary>
    private static bool FindStackPoint(DoorGeometry geo, float side, out Vector3 result, bool thisEdgeOnly = false)
    {
        foreach (float edge in thisEdgeOnly ? new[] { side } : new[] { side, -side })
        {
            foreach (float depth in STACK_DEPTHS)
            {
                foreach (float gap in STACK_GAPS)
                {
                    Vector3 raw = geo.Center + geo.BotSide * depth + geo.Axis * edge * (geo.HalfWidth + gap);
                    if (!SampleOnBotSide(raw, geo, out result))
                    {
                        continue;
                    }
                    if (Mathf.Abs(Vector3.Dot(result - geo.Center, geo.Axis)) < geo.HalfWidth * 0.9f)
                    {
                        continue;
                    }
                    // Not where the leaf swings to: opening the door from there shoves the leaf into the bot's face
                    // (it then walked into it, jittered and spun - field report + screenshot).
                    OpenSegment(geo.Data.Link, out Vector3 openA, out Vector3 openB);
                    if (DistanceToSegmentFlat(result, openA, openB) < 0.8f)
                    {
                        continue;
                    }
                    return true;
                }
            }
        }
        result = default;
        return false;
    }

    /// <summary>
    /// The doorway (closed leaf) segment. Vanilla links: Close1 -> Close2_Normal. DrakiaXYZ-Waypoints adds its own
    /// links for locked/breachable doors ("DoorLink_Custom_N") with the fields swapped: Close2_Normal is the OPEN
    /// leaf tip and Open2 the SHUT one (Waypoints DoorLinkPatch). Using Close* there gave a doorway rotated by the
    /// opening angle. Pathing Fixes (required by ORBIT for SPT 5.0) fills its links the same way ("PathingFixes_Door_N",
    /// Doorways.SetSpans).
    /// </summary>
    private static void ClosedSegment(NavMeshDoorLink link, out Vector3 a, out Vector3 b)
    {
        if (IsAddedLink(link))
        {
            a = link.Open1;
            b = link.Open2;
            return;
        }
        a = link.Close1;
        b = link.Close2_Normal;
    }

    private static void OpenSegment(NavMeshDoorLink link, out Vector3 a, out Vector3 b)
    {
        if (IsAddedLink(link))
        {
            a = link.Close1;
            b = link.Close2_Normal;
            return;
        }
        a = link.Open1;
        b = link.Open2;
    }

    private static bool IsAddedLink(NavMeshDoorLink link)
    {
        if (link == null)
        {
            return false;
        }
        string name = link.gameObject.name;
        return name.StartsWith("DoorLink_Custom_", System.StringComparison.Ordinal)
            || name.StartsWith("PathingFixes_Door_", System.StringComparison.Ordinal);
    }

    private static float DistanceToSegmentFlat(Vector3 p, Vector3 a, Vector3 b)
    {
        p.y = 0f;
        a.y = 0f;
        b.y = 0f;
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude < 0.0001f ? 0f : Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
        return (a + ab * t - p).magnitude;
    }

    private static Vector3 FloorPoint(NavMeshDoorLink link, Vector3 center, Vector3 botSide)
    {
        // Off the door plane (a shut door would stop the ray), straight down.
        Vector3 start = center + botSide * 0.5f + Vector3.up * 0.3f;
        if (Physics.Raycast(start, Vector3.down, out RaycastHit hit, 3f, LayersMaskController.HighPolyWithTerrainMask))
        {
            center.y = hit.point.y;
            return center;
        }
        if (Mathf.Abs(center.y - link.BottomY) < 3f)
        {
            center.y = link.BottomY;
        }
        return center;
    }

    private static bool SampleOnBotSide(Vector3 point, DoorGeometry geo, out Vector3 result)
    {
        if (!SampleNav(point, out result))
        {
            return false;
        }
        return Vector3.Dot(result - geo.Center, geo.BotSide) > 0.3f;
    }

    private static bool SampleNav(Vector3 point, out Vector3 result)
    {
        if (NavMesh.SamplePosition(point, out NavMeshHit hit, 0.7f, -1))
        {
            result = hit.position;
            return true;
        }
        result = point;
        return false;
    }

    // ---------------------------------------------------------------- planning

    private sealed class Session
    {
        public EPlan Plan;
        public Enemy Enemy;
        public DoorDataStruct Door;
        public Vector3 Center;
        public Vector3 BotSide;
        public Vector3 InsidePoint;
        public Vector3 Stack;
        public Vector3 PeekPoint;
        public bool WantFakeNade;
        public bool WantFakeHeal;
        public bool FakeHealStarted;
        public float HoldTime;
        public float HoldPose;
        public EStep FirstStep;
        public EStep Step;
        public float StartTime;
        public float StepStartTime;
        public float NextMoveOrderTime;
        public bool Jumped;
        public bool JumpedBack;
        public bool OpenAttempted;
        public bool NeedsOpenForPeek;
        public bool FakeNadeDrawn;
        public int StepPeeksLeft;
        public int PeekStyle; // 0 = undecided, 1 = jump peek, 2 = run-by
        public Vector3 RunByFar;
        public Vector3 StepPoint;
        public bool StepCrouch;
        public float StepHoldTime;
        public float ProgressCheckTime;
        public Vector3 ProgressCheckPos;
        public bool PeekPointOk;
        public EDoorState DoorStateAtHoldStart;
        public Vector3? LookTarget;
        public Vector3? HoldLook;
        public bool IsSupport;
        public BotComponent Leader;
        public Vector3 OverwatchPoint;
        public float LeaderGoneTime = -1f;
        public bool ClearReal;
        public int ClearFakesLeft;
        public float ClearNextAt;
        public float BlastTime;
        public Vector3 RushPoint;
        public Vector3 RushLook;
        public bool FledOwnNade;
        public bool NadeSeenLive;
        public bool FromHold;
        public bool FromSearch;
        public float HalfWidth;
        public bool RushPathChecked;
        public bool RunByBackToAngle;
        public Vector3 RunByBackTarget;
        public readonly HashSet<string> SupportIds = new();
        // zzap sprint ram
        public bool WantRam;
        public Vector3 RamRunUp;
        public bool RamStarted;
        public bool RamBurst;
        public float RamNearDoorSince = -1f;
    }

    private Session BuildSession(EPersonality personality, Enemy enemy, DoorGeometry geo, bool holdStance, out string reason, bool searchClear = false)
    {
        bool testMode = Settings.TestModeAllPmcGigaChad && Bot.Info.Profile.IsPMC;
        bool doorOpen = geo.Data.Door.DoorState == EDoorState.Open;
        var grenades = BotOwner.WeaponManager?.Grenades;
        bool haveNade = grenades != null && grenades.HaveGrenade;

        var s = new Session
        {
            Enemy = enemy,
            Door = geo.Data,
            Center = geo.Center,
            BotSide = geo.BotSide,
            HalfWidth = geo.HalfWidth,
            InsidePoint = geo.Center - geo.BotSide * 1.5f + Vector3.up * 1.2f,
            StartTime = Time.time,
        };

        // Stack beside the frame on the bot's side, on whichever edge is closer to the bot.
        float side = Mathf.Sign(Vector3.Dot(Bot.Position - geo.Center, geo.Axis));
        if (side == 0f)
        {
            side = 1f;
        }
        if (!FindStackPoint(geo, side, out s.Stack))
        {
            bool nav = NavMesh.SamplePosition(geo.Center + geo.BotSide * STACK_DEPTH, out NavMeshHit near, 3f, -1);
            if (LogOn) Log($"{Who()} no stack point at door {geo.Data.Id}: center y={geo.Center.y:0.00} linkMid y={geo.Data.Link.MidClose.y:0.00} "
                + $"bottomY={geo.Data.Link.BottomY:0.00} width={geo.HalfWidth * 2f:0.00} nearestNav={(nav ? $"{(near.position - (geo.Center + geo.BotSide * STACK_DEPTH)).magnitude:0.00}m away" : "none within 3m")}");
            reason = "noStackPointOnNavmesh";
            return null;
        }
        bool peekPointOk = SampleOnBotSide(geo.Center + geo.BotSide * PEEK_DEPTH, geo, out s.PeekPoint);
        s.PeekPointOk = peekPointOk;

        if (holdStance)
        {
            // Hold stance at a door: wait beside the frame for him to come out. Rat low and silent; the pushers may still
            // bait with a fake (same F6 chances as their trap).
            if (personality == EPersonality.Rat)
            {
                s.Plan = EPlan.Ambush;
                s.FirstStep = EStep.MoveToStack;
                s.HoldTime = Random.Range(40f, 80f);
                s.HoldPose = 0.2f;
            }
            else
            {
                BuildTrap(s);
                s.HoldTime = personality == EPersonality.SnappingTurtle ? Random.Range(30f, 60f) : Random.Range(15f, 35f);
                s.HoldPose = personality == EPersonality.SnappingTurtle ? 0.4f : 0.7f;
                float holdFake = personality switch
                {
                    EPersonality.GigaChad => Settings.GigaChadFakeTrickChance,
                    EPersonality.Chad => Settings.ChadFakeTrickChance,
                    // 10/12 sim: 5 of the 6 hold-stance traps were Normal bots with no fake at all - half Chad's chance.
                    EPersonality.Normal => Settings.ChadFakeTrickChance * 0.5f,
                    _ => 0f,
                } / 100f;
                // 04:55 sim: the fake heal only rolled after the fake-nade roll failed (~1 % per trap) -> roll for a trick
                // once, then pick heal or grenade.
                bool holdTrick = Random.value < (testMode ? 1f : holdFake);
                bool holdNadeOk = Settings.FakeGrenade && haveNade;
                s.WantFakeHeal = holdTrick && CanFakeHeal() && (!holdNadeOk || Random.value < 0.5f);
                s.WantFakeNade = holdTrick && !s.WantFakeHeal && holdNadeOk;
            }
            reason = string.Empty;
            return s;
        }

        if (searchClear)
        {
            // Going in anyway (search) - the only question is how: fakes / grenade / dash.
            BuildClear(s, geo, enemy, haveNade, doorOpen);
            reason = string.Empty;
            return s;
        }

        EPlan pushPick = EPlan.None;
        // 10/12 sims (zzap cross-check): 0 peeks in an hour. Peek was Chad/GigaChad-only and PMC Normals - about half the
        // PMCs - could only Clear; remake4's frequent peeks came from the TEST preset's test mode (every PMC GigaChad).
        // A PMC Normal now picks Clear or Peek like a Chad (no trap: that stays GigaChad-only).
        bool normalPeeker = personality == EPersonality.Normal && Bot.Info.Profile.IsPMC;
        if (personality == EPersonality.GigaChad || personality == EPersonality.Chad || normalPeeker)
        {
            pushPick = PickPushPlan(personality, enemy, geo, peekPointOk, haveNade);
        }
        bool clearPersonality = personality == EPersonality.Wreckless || (personality == EPersonality.Normal && !normalPeeker) || pushPick == EPlan.Clear;
        if (Settings.RoomClear && clearPersonality)
        {
            BuildClear(s, geo, enemy, haveNade, doorOpen);
            reason = string.Empty;
            return s;
        }

        switch (personality)
        {
            case EPersonality.GigaChad:
            case EPersonality.Chad:
            case EPersonality.Normal: // only a PMC Normal whose pick was Peek gets here (else Clear above, or base chance 0)
                // Shut door: opened first from the stack point beside the frame, out of the room's line of sight.
                bool peekAllowed = Settings.JumpPeek && peekPointOk;
                bool trapAllowed = personality == EPersonality.GigaChad && Settings.RoomTrap;
                if (peekAllowed && (!trapAllowed || pushPick == EPlan.Peek))
                {
                    s.Plan = EPlan.Peek;
                    s.FirstStep = EStep.MoveToStack;
                    s.NeedsOpenForPeek = !doorOpen;
                    float fakeChance = testMode ? 1f : (personality == EPersonality.GigaChad ? Settings.GigaChadFakeTrickChance
                        : personality == EPersonality.Normal ? Settings.ChadFakeTrickChance * 0.5f : Settings.ChadFakeTrickChance) / 100f;
                    bool trick = Random.value < fakeChance;
                    bool nadeOk = Settings.FakeGrenade && haveNade;
                    s.WantFakeHeal = trick && CanFakeHeal() && (!nadeOk || Random.value < 0.5f);
                    s.WantFakeNade = trick && !s.WantFakeHeal && nadeOk;
                    s.HoldTime = Random.Range(3f, 6f);
                    s.HoldPose = 0.8f;
                }
                else if (trapAllowed)
                {
                    BuildTrap(s);
                    s.HoldTime = Random.Range(20f, 40f);
                    s.HoldPose = 0.7f;
                    s.WantFakeHeal = CanFakeHeal() && Random.value < Settings.GigaChadTrapFakeHealChance / 100f;
                    // Trap holders fake too: grenade draw sound right at the frame, gun straight back up.
                    s.WantFakeNade = !s.WantFakeHeal && Settings.FakeGrenade && haveNade && Random.value < (testMode ? 1f : Settings.GigaChadFakeTrickChance / 100f);
                }
                else
                {
                    reason = "tacticsDisabledForPersonality";
                    return null;
                }
                break;

            case EPersonality.SnappingTurtle:
                if (!Settings.RoomTrap)
                {
                    reason = "roomTrapDisabled";
                    return null;
                }
                BuildTrap(s);
                s.HoldTime = Random.Range(45f, 90f);
                s.HoldPose = 0.4f;
                break;

            case EPersonality.Rat:
                if (!Settings.RoomTrap)
                {
                    reason = "roomTrapDisabled";
                    return null;
                }
                s.Plan = EPlan.Ambush;
                s.FirstStep = EStep.MoveToStack;
                s.HoldTime = Random.Range(60f, 120f);
                s.HoldPose = 0.2f;
                break;

            default:
                reason = "personalityNoTactics";
                return null;
        }

        reason = string.Empty;
        return s;
    }

    /// <summary>
    /// Hold the door from beside the frame. The door is left as it is: closing it and then running off with a
    /// door grenade was removed (field test: bots "closed the door and ran far away" for no visible reason).
    /// </summary>
    /// <summary>
    /// GigaChad/Chad: clear the room, info peek, or trap the door - weighted by the situation (user 2026-09-29: "why this
    /// move, here?"), logged with the reasons:
    ///   clear - he's gone quiet in there (stalemate), he's weak, mates are close to back it up, we're healthy with ammo;
    ///   peek  - we don't really know where he is (info a few seconds old, not deep in the room) -> get eyes first;
    ///   trap  - he's likely to come out (heard moving toward the door) or we're hurt / low on ammo (GigaChad only).
    /// </summary>
    private EPlan PickPushPlan(EPersonality personality, Enemy enemy, DoorGeometry geo, bool peekPointOk, bool haveNade)
    {
        var why = new System.Text.StringBuilder();
        float quiet = enemy.TimeSinceLastKnownUpdated;
        var health = Bot.Memory.Health.HealthStatus;
        float ammo = SAINBotSuppressClass.CalcAmmoRatio(BotOwner, out _);
        float wClear = Settings.RoomClear ? Settings.RoomClearChance / 45f : 0f;
        float wPeek = Settings.JumpPeek && peekPointOk ? Settings.GigaChadPeekChance / 55f : 0f;
        float wTrap = personality == EPersonality.GigaChad && Settings.RoomTrap ? (100f - Settings.GigaChadPeekChance) / 45f : 0f;
        if (quiet >= 10f && wClear > 0f)
        {
            wClear += 1.5f;
            why.Append($"he's been quiet {quiet:0}s (stalemate) -> clear; ");
        }
        float weakness = SquadStorm.Weakness(Bot, enemy, out string weakWhy);
        if (weakness >= 0.5f && wClear > 0f)
        {
            wClear += 1f;
            why.Append($"he's weak ({weakWhy}) -> clear; ");
        }
        int mates = 0;
        var members = Bot.Squad?.Members;
        if (members != null)
        {
            foreach (var m in members.Values)
            {
                if (m != null && !Il2.Same(m, Bot) && !m.IsDead && (m.Position - geo.Center).magnitude < 15f)
                {
                    mates++;
                }
            }
        }
        if (mates > 0 && wClear > 0f)
        {
            wClear += 0.7f * mates;
            why.Append($"{mates} mate(s) close to back it up -> clear; ");
        }
        if (health != ETagStatus.Healthy || ammo < 0.5f)
        {
            wClear *= 0.3f;
            wPeek *= 0.7f;
            if (wTrap > 0f)
            {
                wTrap += 1.5f;
            }
            why.Append("hurt/low ammo -> hold, don't push; ");
        }
        if (quiet >= 2f && quiet < 10f && geo.EnemyDepth < 3f && wPeek > 0f)
        {
            wPeek += 1f;
            why.Append("not sure where he is -> peek first; ");
        }
        var hearing = enemy.Hearing;
        if (hearing != null && Time.time - hearing.LastHeardSoundTime < 3f
            && (hearing.LastHeardSoundType == SAINSoundType.FootStep || hearing.LastHeardSoundType == SAINSoundType.Sprint)
            && (hearing.LastHeardSoundPosition - geo.Center).magnitude < 5f && wTrap > 0f)
        {
            wTrap += 1.5f;
            why.Append("he's moving by the door -> trap it; ");
        }
        float total = wClear + wPeek + wTrap;
        if (total <= 0f)
        {
            return EPlan.None;
        }
        float roll = Random.value * total;
        EPlan pick = roll < wClear ? EPlan.Clear : roll < wClear + wPeek ? EPlan.Peek : EPlan.Trap;
        if (LogOn) Log($"{Who()} door plan {pick} (weights clear {wClear:0.0} / peek {wPeek:0.0} / trap {wTrap:0.0}) because: {(why.Length > 0 ? why.ToString() : "nothing special")}");
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.pick.{pick}");
        return pick;
    }

    private void BuildClear(Session s, DoorGeometry geo, Enemy enemy, bool haveNade, bool doorOpen)
    {
        s.Plan = EPlan.Clear;
        s.FirstStep = EStep.MoveToStack;
        s.NeedsOpenForPeek = !doorOpen;
        // Situation-weighted (user 2026-09-29: "weight each move by the situation, and say why"):
        //   grenade - he's gone quiet in there (camping), deep in the room, or holding right behind the door;
        //   dash    - he's moving/repositioning (not set up yet), weak, or we're a healthy pusher;
        //   fakes   - more when he's camping (bait him out / keep him guessing), none when he's on the move.
        var hearing = enemy.Hearing;
        bool moving = hearing != null && Time.time - hearing.LastHeardSoundTime < 2f
            && (hearing.LastHeardSoundType == SAINSoundType.FootStep || hearing.LastHeardSoundType == SAINSoundType.Sprint);
        bool camping = !moving && enemy.TimeSinceLastKnownUpdated > 3f;
        float weakness = SquadStorm.Weakness(Bot, enemy, out string weakWhy);
        var health = Bot.Memory.Health.HealthStatus;
        bool healthy = health == ETagStatus.Healthy;
        var why = new System.Text.StringBuilder();
        // zzap (11/07): 0% now means no real grenade at all - the situation bonuses below used to be added on top, so a
        // 0 setting still threw one in about half the clears where he had gone quiet or sat deep in the room.
        float wNade = haveNade ? Settings.RoomClearGrenadeChance / 55f : 0f;
        float wDash = 1f;
        if (haveNade && Settings.RoomClearGrenadeChance > 0f)
        {
            if (camping)
            {
                wNade += 1.5f;
                why.Append("he's gone quiet in there -> grenade; ");
            }
            if (geo.EnemyDepth >= 2.5f)
            {
                wNade += 1f;
                why.Append($"deep in the room ({geo.EnemyDepth:0.0}m) -> grenade; ");
            }
            else if (geo.EnemyDepth < 1.5f && camping)
            {
                wNade += 1f;
                why.Append("holding right behind the door -> never dash into that, grenade; ");
                wDash *= 0.3f;
            }
        }
        if (moving)
        {
            wDash += 1.5f;
            why.Append("he's moving (not set up) -> dash now; ");
        }
        if (weakness >= 0.5f)
        {
            wDash += 1f;
            why.Append($"he's weak ({weakWhy}) -> dash; ");
        }
        if (healthy && Bot.Info.PersonalitySettings.Rush.CanRushEnemyReloadHeal)
        {
            wDash += 0.5f;
        }
        s.ClearReal = haveNade && Random.value * (wNade + wDash) < wNade;
        int fakes = 0;
        if (haveNade && Settings.FakeGrenade && !moving)
        {
            float r = Random.value;
            fakes = camping ? (r < 0.2f ? 0 : r < 0.65f ? 1 : 2) : (r < 0.5f ? 0 : 1);
        }
        s.ClearFakesLeft = fakes;
        if (LogOn) Log($"{Who()} room clear plan: {(s.ClearReal ? "REAL grenade then dash" : "dash")} after {fakes} fake(s) (weights grenade {wNade:0.0} / dash {wDash:0.0}) because: {(why.Length > 0 ? why.ToString() : "nothing special")}");
        s.HoldTime = Random.Range(2f, 4f);
        s.HoldPose = 1f;
        // Dash point: 3m into the room, stepped 1m away from the side the enemy was last known on so the bot doesn't
        // land on top of him and has an angle on his corner.
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        float away = 0f;
        if (known != null)
        {
            away = -Mathf.Sign(Vector3.Dot(known.Value - geo.Center, geo.Axis));
        }
        Vector3 raw = geo.Center - geo.BotSide * 3f + geo.Axis * away;
        s.RushPoint = SampleNav(raw, out Vector3 point) ? point : geo.Center - geo.BotSide * 2f;
        s.RushLook = known != null ? known.Value + Vector3.up * 1.2f : s.InsidePoint;
    }

    private static void BuildTrap(Session s)
    {
        s.Plan = EPlan.Trap;
        s.FirstStep = EStep.MoveToStack;
    }

    private static float PathLength(NavMeshPath path)
    {
        float length = 0f;
        var corners = path.corners;
        for (int i = 1; i < corners.Length; i++)
        {
            length += (corners[i] - corners[i - 1]).magnitude;
        }
        return length;
    }

    // ---------------------------------------------------------------- execution

    /// <summary>
    /// Advances the running tactic. Called from DoorTacticAction.Update.
    /// </summary>
    public void Tick()
    {
        Session s = _session;
        if (s == null)
        {
            return;
        }
        float time = Time.time;
        float stepTime = time - s.StepStartTime;

        if (s.IsSupport && !LeaderStillOnDoor(s, time))
        {
            return;
        }

        if (OtherEnemyActive(s.Enemy, s.Center, s.BotSide, out string other))
        {
            if (LogOn) Log($"{Who()} abort at step {s.Step}: {other}");
            TacticDiagnostics.Count("door.abort.otherEnemyActive");
            End($"otherEnemyActive({other})");
            return;
        }

        if (CloseThirdPartyGunfire(s, out string gunfire))
        {
            if (LogOn) Log($"{Who()} abort at step {s.Step}: {gunfire}");
            TacticDiagnostics.Count("door.abort.closeGunfire");
            End($"closeGunfire({gunfire})");
            return;
        }

        // Third party: being shot at by anyone (e.g. a distant shooter the flank check doesn't cover)
        // means the door is no longer the priority - hand the bot back to SAIN's normal combat decisions.
        if (BotOwner.Memory.IsUnderFire)
        {
            if (LogOn) Log($"{Who()} abort at step {s.Step}: under fire (third party or unseen shooter)");
            TacticDiagnostics.Count("door.abort.underFire");
            End("underFire");
            return;
        }

        if (Settings.SquadChecks && _nextSquadCheckTime < time)
        {
            _nextSquadCheckTime = time + 0.5f;
            if (SquadOrFlankProblem(s.Center, s.BotSide, s.Enemy, out string squadReason, s.IsSupport, s.SupportIds))
            {
                if (LogOn) Log($"{Who()} abort at step {s.Step}: {squadReason}");
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.abort.{squadReason.Split('(')[0]}");
                End(squadReason);
                return;
            }
        }

        switch (s.Step)
        {
            case EStep.MoveToStack:
                s.LookTarget = s.InsidePoint;
                if (MoveStep(s, s.Stack, false, stepTime))
                {
                    if (s.Plan == EPlan.Clear)
                    {
                        SetStep(s.NeedsOpenForPeek ? EStep.OpenDoorFromSide : ClearEntry(s), "atStack");
                    }
                    else if (s.Plan == EPlan.Peek)
                    {
                        SetStep(s.NeedsOpenForPeek ? EStep.OpenDoorFromSide : PeekEntry(s), "atStack");
                    }
                    else
                    {
                        SetStep(FakeOrHold(s), "atStack");
                    }
                }
                break;

            case EStep.OpenDoorFromSide:
                // Opened from beside the frame so whoever is inside can't see the bot through the gap.
                s.LookTarget = s.InsidePoint;
                if (!s.OpenAttempted)
                {
                    s.OpenAttempted = true;
                    Bot.Mover.Stop();
                    bool ok = Bot.DoorOpener.TryOpenDoorForTactic(s.Door);
                    if (LogOn) Log($"{Who()} open door {s.Door.Id} from the side: interact={(ok ? "ok" : "FAILED")}");
                    if (!ok)
                    {
                        End("doorOpenFailed");
                    }
                    break;
                }
                // BSG never fires the completion callback for bot door animations; the door sits in Interacting
                // until SAIN's DoorHandler watchdog finalizes it (~3s). Giving up at 1.1s aborted 6 of 14 peeks.
                EDoorState opening = s.Door.Door != null ? s.Door.Door.DoorState : EDoorState.None;
                if (stepTime > 1.1f && (opening == EDoorState.Open || stepTime > 4.5f))
                {
                    EDoorState state = opening;
                    if (state != EDoorState.Open)
                    {
                        if (LogOn) Log($"{Who()} door {s.Door.Id} still {state} after opening, giving up");
                        End("doorDidNotOpen");
                        break;
                    }
                    SetStep(s.Plan == EPlan.Clear ? ClearEntry(s) : PeekEntry(s), "doorOpened");
                }
                break;

            case EStep.RunByAcross:
                // Run-by (user suggestion): sprint along the corridor straight past the open doorway, "glancing" in,
                // to the far side of the frame...
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = s.InsidePoint;
                if (RunByAbort(s))
                {
                    break;
                }
                if (MoveStep(s, s.RunByFar, true, stepTime))
                {
                    SetStep(EStep.RunByTurn, "pastDoorway");
                }
                break;

            case EStep.RunByTurn:
                // ...turn around (a beat, gun toward the room)...
                s.LookTarget = DoorMouth(s);
                Bot.Mover.Stop();
                if (RunByAbort(s))
                {
                    break;
                }
                if (stepTime > 0.35f)
                {
                    // Back across WALKING with the gun up (2026-10-02 field report: sprinting both ways, the enemy who saw
                    // the first pass came out and the bot, gun down mid-sprint, never got a shot off), ending on an angle
                    // a couple of meters off the frame instead of right beside it.
                    s.RunByBackToAngle = FindAngleHoldPoint(s, out s.RunByBackTarget);
                    if (!s.RunByBackToAngle)
                    {
                        s.RunByBackTarget = s.Stack;
                    }
                    Player.EnableSprint(false);
                    SetStep(EStep.RunByBack, s.RunByBackToAngle ? "turnedToAngle" : "turned");
                }
                break;

            case EStep.RunByBack:
                // ...and walk past it once more, gun on the doorway, then settle in (trick / hold).
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = DoorMouth(s);
                if (RunByAbort(s))
                {
                    break;
                }
                if (MoveStep(s, s.RunByBackTarget, false, stepTime, 1f))
                {
                    TacticDiagnostics.Count(s.RunByBackToAngle ? "door.runBy.doneAngle" : "door.runBy.done");
                    Bot.Mover.IgnoreDoorSlow = false;
                    s.HoldLook = DoorMouth(s);
                    if (!s.RunByBackToAngle && s.StepPeeksLeft == 0 && Settings.StepPeek && TryPrepareStepPeeks(s))
                    {
                        SetStep(EStep.StepPeekOut, "runByDoneStepPeeks");
                        break;
                    }
                    SetStep(FakeOrHold(s), "runByDone");
                }
                break;

            case EStep.RunBySettle:
                // Run-by cut short (he's coming out): off the doorway line at a walk, gun on the frame, then hold it.
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = DoorMouth(s);
                if (MoveStep(s, s.RunByBackTarget, false, stepTime, 1f) || stepTime > 1.5f)
                {
                    Bot.Mover.IgnoreDoorSlow = false;
                    s.HoldLook = DoorMouth(s);
                    s.WantFakeNade = false;
                    s.WantFakeHeal = false;
                    SetStep(EStep.Hold, "runBySettled");
                }
                break;

            case EStep.PeekOut:
                // Corridor-side bunny hop: sprint-jump out in front of the doorway (never into the room),
                // head snapped sideways into the room the whole time.
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = s.InsidePoint;
                if (!s.Jumped)
                {
                    // zzap 2026-10-20 ("they jump on the spot"): hop once the run out has started - EFT keeps the take-off speed
                    s.Jumped = s.PeekStyle != 3 && Bot.Mover.MovingToward(s.PeekPoint - Bot.Position, 1.2f) && JumpSafe(s.PeekPoint) && Bot.Mover.TryJump();
                    if (s.Jumped)
                    {
                        TacticDiagnostics.Count("door.jumpOut");
                        Bot.Mover.MarkJump("doorPeek");
                        if (LogOn) Log($"{Who()} jump peek OUT at door {s.Door.Id}");
                    }
                }
                if (MoveStep(s, s.PeekPoint, true, stepTime))
                {
                    SetStep(EStep.PeekBack, "inFrontOfDoor");
                }
                break;

            case EStep.PeekBack:
                // Quick look, then bunny hop straight back to the stack point while still facing the room.
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = s.InsidePoint;
                if (stepTime < PEEK_LOOK_TIME)
                {
                    break;
                }
                if (!s.JumpedBack)
                {
                    s.JumpedBack = s.PeekStyle != 3 && Bot.Mover.MovingToward(s.Stack - Bot.Position, 1.2f) && JumpSafe(s.Stack) && Bot.Mover.TryJump();
                    if (s.JumpedBack)
                    {
                        TacticDiagnostics.Count("door.jumpBack");
                        Bot.Mover.MarkJump("doorPeek");
                        if (LogOn) Log($"{Who()} jump peek BACK at door {s.Door.Id}");
                    }
                }
                if (MoveStep(s, s.Stack, true, stepTime))
                {
                    Bot.Mover.IgnoreDoorSlow = false;
                    if (s.StepPeeksLeft == 0 && Settings.StepPeek && TryPrepareStepPeeks(s))
                    {
                        SetStep(EStep.StepPeekOut, "backAtStackStepPeeks");
                        break;
                    }
                    SetStep(FakeOrHold(s), "backAtStack");
                }
                break;

            case EStep.StepPeekOut:
                // Reference clip 4 (7-12s): at the frame, short A/D taps into the doorway line and back, gun on the room,
                // alternating stance and which corner of the room is checked.
                Bot.Mover.IgnoreDoorSlow = true;
                Bot.Mover.SetTargetPose(s.StepCrouch ? 0.6f : 1f);
                s.LookTarget = s.InsidePoint + geoAxisOffset(s);
                if (MoveStep(s, s.StepPoint, false, stepTime) || stepTime > 0.45f)
                {
                    if (stepTime > s.StepHoldTime)
                    {
                        SetStep(EStep.StepPeekBack, "stepOut");
                    }
                }
                break;

            case EStep.StepPeekBack:
                Bot.Mover.IgnoreDoorSlow = true;
                s.LookTarget = s.InsidePoint;
                if (MoveStep(s, s.Stack, false, stepTime) || stepTime > 0.45f)
                {
                    s.StepPeeksLeft--;
                    TacticDiagnostics.Count("door.stepPeek");
                    if (s.StepPeeksLeft > 0)
                    {
                        s.StepCrouch = !s.StepCrouch;
                        s.StepHoldTime = Random.Range(0.15f, 0.3f);
                        SetStep(EStep.StepPeekOut, "stepAgain");
                    }
                    else
                    {
                        Bot.Mover.IgnoreDoorSlow = false;
                        Bot.Mover.SetTargetPose(1f);
                        SetStep(FakeOrHold(s), "stepPeeksDone");
                    }
                }
                break;

            case EStep.FakeNadeDraw:
                // 2026-09-27 field test: the grenade stayed out too long (draw -> 0.7s show -> put away every 0.5s)
                // and looked like a real throw being decided. Now: the draw sound is the whole trick - the grenade
                // goes away the moment the draw lands (callback), and running footsteps cancel it at any point.
                s.LookTarget = s.InsidePoint;
                if (EnemyComingOut(s, out string heardNade))
                {
                    if (LogOn) Log($"{Who()} heard {heardNade} {(s.FakeNadeDrawn ? "during" : "before")} fake grenade -> cancel, gun up on the door");
                    TacticDiagnostics.Count("trick.cancelledOnSound");
                    SetStep(s.FakeNadeDrawn ? EStep.FakeNadeHolster : EStep.Hold, "heardComingOut");
                    break;
                }
                if (!s.FakeNadeDrawn)
                {
                    s.FakeNadeDrawn = true;
                    if (!DrawGrenadeForFake())
                    {
                        SetStep(EStep.Hold, "fakeNadeDrawFailed");
                    }
                    break;
                }
                if (!_fakeDrawPending || stepTime > FAKE_NADE_SHOW_TIME)
                {
                    SetStep(EStep.FakeNadeHolster, "fakeNadeShown");
                }
                break;

            case EStep.FakeNadeHolster:
                s.LookTarget = s.InsidePoint;
                if (RestoreWeaponIfHoldingGrenade())
                {
                    SetStep(EStep.Hold, "fakeNadeHolstered");
                }
                else if (stepTime > 3f)
                {
                    if (LogOn) Log($"{Who()} WARNING could not put the fake grenade away within 3s, continuing");
                    SetStep(EStep.Hold, "fakeNadeHolsterTimeout");
                }
                break;

            case EStep.FakeHealStart:
                s.LookTarget = s.InsidePoint;
                if (EnemyComingOut(s, out string heardHeal))
                {
                    if (LogOn) Log($"{Who()} heard {heardHeal} {(s.FakeHealStarted ? "during" : "before")} fake heal/stim -> cancel, gun up on the door");
                    TacticDiagnostics.Count("trick.cancelledOnSound");
                    CancelFakeHeal("heardComingOut");
                    SetStep(EStep.Hold, "heardComingOut");
                    break;
                }
                if (!s.FakeHealStarted)
                {
                    s.FakeHealStarted = true;
                    Bot.Mover.Stop();
                    if (!StartFakeHeal())
                    {
                        SetStep(EStep.Hold, "fakeHealStartFailed");
                    }
                    break;
                }
                // Field test: the heal sometimes went through ("just healed"). Cancel the moment the item is in
                // hands (the sound has played by then), hard cap as a fallback.
                bool medsOut = Il2.Is<IMedsController>(Player.HandsController) && stepTime > 0.1f;
                if (medsOut || stepTime > (_fakeStimRunning ? FAKE_STIM_SHOW_TIME : FAKE_HEAL_SHOW_TIME))
                {
                    SetStep(EStep.FakeHealCancel, medsOut ? "medsInHands" : _fakeStimRunning ? "fakeStimShown" : "fakeHealShown");
                }
                break;

            case EStep.FakeHealCancel:
                s.LookTarget = s.InsidePoint;
                CancelFakeHeal("done");
                SetStep(EStep.Hold, "fakeHealCancelled");
                break;

            case EStep.ClearFakeDraw:
                // Fake before the (maybe) real throw. Someone running out = cancel, gun up (SAIN fights once he shows).
                s.LookTarget = s.InsidePoint;
                Bot.Mover.Stop();
                if (EnemyComingOut(s, out string heardClear))
                {
                    if (LogOn) Log($"{Who()} room clear: heard {heardClear} during the fake -> cancel, gun on the door");
                    TacticDiagnostics.Count("door.clear.fakeCancelledOnSound");
                    s.ClearFakesLeft = 0;
                    s.ClearReal = false;
                    SetStep(s.FakeNadeDrawn ? EStep.ClearFakeHolster : EStep.Hold, "heardComingOut");
                    break;
                }
                if (!s.FakeNadeDrawn)
                {
                    s.FakeNadeDrawn = true;
                    if (!DrawGrenadeForFake())
                    {
                        s.ClearFakesLeft = 0;
                        SetStep(ClearEntry(s), "fakeDrawFailed");
                    }
                    break;
                }
                if (!_fakeDrawPending || stepTime > FAKE_NADE_SHOW_TIME)
                {
                    SetStep(EStep.ClearFakeHolster, "fakeShown");
                }
                break;

            case EStep.ClearFakeHolster:
                s.LookTarget = s.InsidePoint;
                Bot.Mover.Stop();
                if (RestoreWeaponIfHoldingGrenade() || stepTime > 3f)
                {
                    if (s.ClearNextAt <= 0f)
                    {
                        // A beat between fakes / before the real one, irregular so it can't be timed.
                        s.ClearNextAt = Time.time + Random.Range(0.4f, 1.2f);
                        s.ClearFakesLeft--;
                        TacticDiagnostics.Count("door.clear.fake");
                    }
                    if (Time.time >= s.ClearNextAt)
                    {
                        s.ClearNextAt = 0f;
                        s.FakeNadeDrawn = false;
                        SetStep(ClearEntry(s), "fakeDone");
                    }
                }
                break;

            case EStep.ClearThrow:
                s.LookTarget = s.RushLook;
                Bot.Mover.Stop();
                if (stepTime < 0.25f)
                {
                    break;
                }
                // Right after a fake the weapon is still coming back up - give the grenade manager a moment
                // (2026-09-29 log: 1.5s wasn't enough, the real throw fell through to "no grenade, dash anyway").
                var nadeManager = BotOwner.WeaponManager?.Grenades;
                if (stepTime < 3f && nadeManager != null && (!nadeManager.ReadyToThrow || Il2.Is<IGrenadeController>(Player.HandsController)))
                {
                    break;
                }
                Vector3 nadeTarget = s.RushLook - Vector3.up * 1.2f;
                s.ClearReal = false;
                if (!SafeToThrowFromHere(nadeTarget, out string safeWhy))
                {
                    if (LogOn) Log($"{Who()} room clear: grenade NOT thrown, own blast could reach me ({safeWhy}) -> dash");
                    TacticDiagnostics.Count("door.clear.nadeUnsafe");
                    SetStep(EStep.ClearDash, "nadeUnsafe");
                    break;
                }
                float fuse = ThrowIntoRoom(s, nadeTarget, "clear");
                if (fuse > 0f)
                {
                    s.BlastTime = Time.time + fuse + 0.3f;
                    SetStep(EStep.ClearWait, "nadeOut");
                }
                else
                {
                    SetStep(EStep.ClearDash, "noThrowDashAnyway");
                }
                break;

            case EStep.ClearWait:
                // Out of the doorway line until our own grenade pops (tracked for real, the fuse estimate is the
                // fallback), then straight in. If it bounced back toward us: get clear first.
                s.LookTarget = s.InsidePoint;
                bool live = OwnGrenadeTracker.Live(Bot.ProfileId, out Vector3 nadePos);
                if (live && OwnGrenadeTracker.Threatens(Bot.ProfileId, Bot.Position))
                {
                    Vector3 away = Bot.Position - nadePos;
                    away.y = 0f;
                    Vector3 fleeRaw = Bot.Position + (away.sqrMagnitude > 0.01f ? away.normalized : s.BotSide) * 5f;
                    if (SampleNav(fleeRaw, out Vector3 flee))
                    {
                        Bot.Mover.RunToPoint(flee, true, 0.5f, ESprintUrgency.High);
                    }
                    if (!s.FledOwnNade)
                    {
                        s.FledOwnNade = true;
                        if (LogOn) Log($"{Who()} room clear: own grenade {(nadePos - Bot.Position).magnitude:0.0}m away with no cover -> moving off");
                        TacticDiagnostics.Count("door.clear.fledOwnNade");
                    }
                    break;
                }
                Bot.Mover.Stop();
                bool blown = s.NadeSeenLive && !live;
                if (live)
                {
                    s.NadeSeenLive = true;
                }
                if (blown || (!live && Time.time >= s.BlastTime) || stepTime > 8f)
                {
                    if (OwnGrenadeTracker.Threatens(Bot.ProfileId, s.RushPoint))
                    {
                        break;
                    }
                    SetStep(EStep.ClearDash, blown ? "blastDetected" : "fuseTime");
                }
                break;

            case EStep.ClearDash:
                // Short hard dash through the frame (no door slowdown, full speed) instead of walking in muzzle first.
                if (!s.RushPathChecked)
                {
                    s.RushPathChecked = true;
                    if (!EnsureRushPoint(s))
                    {
                        // No way in from here (14th sim: 3 clears ended "noPath:ClearDash"): hold the frame instead.
                        TacticDiagnostics.Count("door.clear.noRushPath");
                        if (LogOn) Log($"{Who()} room clear: no path into the room from the stack -> hold the door instead");
                        s.HoldTime = Random.Range(4f, 8f);
                        SetStep(EStep.Hold, "noRushPath");
                        break;
                    }
                }
                Bot.Mover.IgnoreDoorSlow = true;
                Bot.Mover.SetTargetPose(1f);
                Bot.Mover.SetTargetMoveSpeed(1f);
                s.LookTarget = s.RushLook;
                if (MoveStep(s, s.RushPoint, true, stepTime) || stepTime > 3f)
                {
                    Bot.Mover.IgnoreDoorSlow = false;
                    TacticDiagnostics.Count("door.clear.entered");
                    End("roomEntered");
                }
                break;

            case EStep.ModRamRunUp:
                s.LookTarget = s.Center + Vector3.up * 1.2f;
                if (MoveStep(s, s.RamRunUp, false, stepTime))
                {
                    SetStep(EStep.ModRamCharge, "atRunUp");
                }
                break;

            case EStep.ModRamCharge:
                TickRamCharge(s, stepTime);
                break;

            case EStep.MoveToOverwatch:
                s.LookTarget = s.Center + Vector3.up * 1.2f;
                if (MoveStep(s, s.OverwatchPoint, false, stepTime))
                {
                    SetStep(EStep.Hold, "atOverwatch");
                }
                break;

            case EStep.Hold:
                s.LookTarget = s.HoldLook ?? s.Center + Vector3.up * 1.2f;
                if (!HoldPeek(s))
                {
                    Bot.Mover.Stop();
                }
                Bot.Mover.SetTargetPose(_peek != null && ReferenceEquals(_peekSession, s) && _peek.StandToSee ? 1f : s.HoldPose);
                EDoorState now = s.Door.Door != null ? s.Door.Door.DoorState : EDoorState.None;
                if (now != s.DoorStateAtHoldStart)
                {
                    if (LogOn) Log($"{Who()} door {s.Door.Id} changed {s.DoorStateAtHoldStart} -> {now} while holding");
                    if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.changedWhileHolding.{now}");
                    s.DoorStateAtHoldStart = now;
                }
                if (stepTime > s.HoldTime)
                {
                    End("holdTimeout");
                }
                break;
        }
    }

    /// <summary>
    /// Only throw if the bot can't be caught by it at the stack: the target is at least 6m away, or a wall is between the
    /// target and the bot's chest (the stack is beside the frame, so normally the wall covers it).
    /// </summary>
    private bool SafeToThrowFromHere(Vector3 target, out string why)
    {
        float dist = (target - Bot.Position).magnitude;
        bool wall = Physics.Linecast(target + Vector3.up * 0.3f, Bot.Position + Vector3.up * 1.2f, LayersMaskController.HighPolyWithTerrainMask);
        why = $"target {dist:0.0}m, wall between {wall}";
        return dist >= OwnGrenadeTracker.DANGER_RADIUS || wall;
    }

    /// <summary>
    /// Throws whatever grenade the bot would normally use (frag first, then flash) into the room.
    /// Never when a teammate is on the room side within 6m of the target; teammates stacked on our side
    /// are behind the wall. Returns the fuse time, or 0 when nothing was thrown. (Restored from the removed breach.)
    /// </summary>
    private float ThrowIntoRoom(Session s, Vector3 target, string label)
    {
        var grenades = BotOwner.WeaponManager?.Grenades;
        if (grenades == null || grenades.ThrowindNow || !grenades.HaveGrenade || !grenades.ReadyToThrow)
        {
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.breach.{label}.noGrenade");
            return 0f;
        }
        var members = Bot.Squad.Members;
        if (members != null)
        {
            foreach (var member in members.Values)
            {
                if (member == null || Il2.Same(member, Bot) || member.IsDead)
                {
                    continue;
                }
                bool roomSide = Vector3.Dot(member.Position - s.Center, s.BotSide) < 0f;
                if (roomSide && HorizontalDistance(member.Position, target) < 6f)
                {
                    if (LogOn) Log($"{Who()} {label} grenade cancelled: teammate {member.name} is inside the room near the target");
                    if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.breach.{label}.teammateInRoom");
                    return 0f;
                }
            }
        }
        grenades.CheckGrenade();
        ThrowWeap nade = grenades.grenade;
        if (nade == null)
        {
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.breach.{label}.noGrenade");
            return 0f;
        }
        Vector3 from = Bot.Transform.WeaponData.WeaponRoot;
        Vector3 aim = target + Vector3.up * 0.25f;
        AIGreandeAng[] angles = [AIGreandeAng.ang25, AIGreandeAng.ang35, AIGreandeAng.ang15, AIGreandeAng.ang45];
        foreach (AIGreandeAng angle in angles)
        {
            AIGreanageThrowData data = AIGrenadeHelper.CanThrowGrenade2(from, aim, grenades.MaxPower * 0.9f, angle, -1f, 0.66f);
            if (!data.CanThrow)
            {
                continue;
            }
#if SPT5
            data.GrenadeType = new();
#else
            data.GrenadeType = null;
#endif
            grenades.SetThrowParams(nade);
            if (grenades.SetThrowData(data) && grenades.DoThrow())
            {
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.breach.{label}.thrown");
                if (LogOn) Log($"{Who()} {label} grenade {nade.ShortName.Localized()} ({nade.ThrowType}, fuse {nade.GetExplDelay:0.0}s) into the room");
                return Mathf.Max(nade.GetExplDelay, 1f);
            }
        }
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.breach.{label}.noArc");
        return 0f;
    }

    /// <summary>Room clear: next fake, the real grenade, or the dash.</summary>
    private EStep ClearEntry(Session s)
    {
        if (s.ClearFakesLeft > 0)
        {
            return EStep.ClearFakeDraw;
        }
        if (s.ClearReal)
        {
            return EStep.ClearThrow;
        }
        TacticDiagnostics.Count("door.clear.dash");
        return EStep.ClearDash;
    }

    /// <summary>
    /// The dash point (3m in, stepped away from his side) must be reachable through the doorway from here; otherwise
    /// try straighter / shallower spots in the room before giving up on the dash.
    /// </summary>
    private bool EnsureRushPoint(Session s)
    {
        if (Bot.Mover.CanGoToPoint(s.RushPoint, out NavMeshPath first, true) && PathLength(first) < 9f)
        {
            return true;
        }
        Vector3 axis = Vector3.Cross(s.BotSide, Vector3.up).normalized;
        float away = Mathf.Sign(Vector3.Dot(s.RushPoint - s.Center, axis));
        foreach (float depth in new[] { 2.5f, 2f, 1.5f })
        {
            foreach (float lateral in new[] { 0.6f, 0f })
            {
                Vector3 raw = s.Center - s.BotSide * depth + axis * away * lateral;
                if (!SampleNav(raw, out Vector3 point) || Vector3.Dot(point - s.Center, s.BotSide) > -0.5f)
                {
                    continue;
                }
                if (Bot.Mover.CanGoToPoint(point, out NavMeshPath path, true) && PathLength(path) < 9f)
                {
                    s.RushPoint = point;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// First peek move after reaching the stack (and opening): jump peek, or the run-by when the jump isn't safe here
    /// (low ceiling / step or stairs between stack and peek point) or on the F6 run-by roll. Decided once per session.
    /// </summary>
    private EStep PeekEntry(Session s)
    {
        if (s.PeekStyle == 0)
        {
            OpenSegment(s.Door.Link, out Vector3 leafA, out Vector3 leafB);
            bool leafClear = DistanceToSegmentFlat(s.PeekPoint, leafA, leafB) >= 0.5f;
            if (!leafClear)
            {
                TacticDiagnostics.Count("door.jumpLeafTooClose");
            }
            bool laneClear = JumpLaneClear(s.Stack, s.PeekPoint);
            if (!laneClear)
            {
                TacticDiagnostics.Count("door.jumpFrameInTheWay");
            }
            // PMCs only (user 2026-10-10, Icebreaker on the zzap preset: "Bloodhounds and Goons keep jumping in place and
            // backing off in tight indoor spots"): the bunny-hop peek copies PMC players; Knight / Big Pipe are GigaChad by
            // PERS_BOSSES, so bosses and followers got it too. They use the run-by or a plain step peek instead.
            bool pmc = Bot.Info.Profile.IsPMC;
            if (!pmc)
            {
                TacticDiagnostics.Count("door.jumpNotPmc");
            }
            bool jumpOk = pmc && leafClear && laneClear && JumpSafe(s.PeekPoint);
            bool runByOk = FindRunByPoint(s);
            bool rollRunBy = Random.value * 100f < Settings.RunByChance;
            // 1 = jump peek, 2 = run-by, 3 = plain step out (neither is safe here).
            s.PeekStyle = runByOk && (!jumpOk || rollRunBy) ? 2 : jumpOk ? 1 : 3;
            if (!jumpOk && pmc)
            {
                TacticDiagnostics.Count("door.jumpUnsafe");
            }
            if (LogOn) Log($"{Who()} peek style at door {s.Door.Id}: {(s.PeekStyle == 2 ? "RUN-BY" : s.PeekStyle == 1 ? "jump peek" : "plain step peek")} (jumpSafe={jumpOk}, runByPoint={runByOk})");
            if (s.PeekStyle == 0 && TacticDiagnostics.CountOn) TacticDiagnostics.Count("door.peek.plain");
            if (s.PeekStyle == 2)
            {
                TacticDiagnostics.Count("door.runBy.start");
            }
        }
        return s.PeekStyle == 2 ? EStep.RunByAcross : EStep.PeekOut;
    }

    /// <summary>
    /// A jumping body (0.35m radius, chest height) from the stack to the peek point must not clip the door frame -
    /// the field test showed the hop catching the frame corner.
    /// </summary>
    private static bool JumpLaneClear(Vector3 from, Vector3 to)
    {
        Vector3 a = from + Vector3.up * 1.1f;
        Vector3 b = to + Vector3.up * 1.1f;
        Vector3 dir = b - a;
        float len = dir.magnitude;
        if (len < 0.05f)
        {
            return true;
        }
        return !Physics.SphereCast(a, 0.35f, dir / len, out _, len, LayersMaskController.HighPolyWithTerrainMask);
    }

    /// <summary>
    /// Headroom for a jump (a low ceiling cuts it off / bounces the bot) and no step between here and the landing spot
    /// (entrance stairs: the landing snags and the bot gets stuck).
    /// </summary>
    private bool JumpSafe(Vector3 landing)
    {
        Vector3 head = Bot.Position + Vector3.up * 1.7f;
        if (Physics.Raycast(head, Vector3.up, 0.6f, LayersMaskController.HighPolyWithTerrainMask))
        {
            return false;
        }
        if (Physics.Raycast(landing + Vector3.up * 1.7f, Vector3.up, 0.6f, LayersMaskController.HighPolyWithTerrainMask))
        {
            return false;
        }
        return Mathf.Abs(landing.y - Bot.Position.y) <= 0.25f;
    }

    /// <summary>
    /// Mirror of the stack on the other side of the doorway (corridor side), so the run crosses the whole opening.
    /// </summary>
    private bool FindRunByPoint(Session s)
    {
        Vector3 axis = Vector3.Cross(s.BotSide, Vector3.up).normalized;
        Vector3 center = s.Center;
        float stackSide = Mathf.Sign(Vector3.Dot(s.Stack - center, axis));
        if (stackSide == 0f)
        {
            stackSide = 1f;
        }
        float halfWidth = Mathf.Max(0.4f, Mathf.Abs(Vector3.Dot(s.Stack - center, axis)) - 0.4f);
        string lastWhy = "noNavmesh";
        // Three lane depths (was 1.1m only): a narrow corridor or a leaf swinging into it blocked the single lane on most
        // doors (8 sims: lane blocked 2-6 times per raid against 1-2 run-bys).
        foreach (float depth in new[] { 1.1f, 0.8f, 1.5f })
        {
            foreach (float extra in new[] { 1.4f, 1.0f, 1.8f })
            {
                Vector3 raw = center + s.BotSide * depth - axis * stackSide * (halfWidth + extra);
                if (!NavMesh.SamplePosition(raw, out NavMeshHit hit, 0.5f, -1))
                {
                    continue;
                }
                if (Vector3.Dot(hit.position - center, s.BotSide) < 0.3f)
                {
                    lastWhy = "farSideOffNavmesh";
                    continue;
                }
                if (!RunByLaneClear(s, s.Stack, hit.position, out lastWhy))
                {
                    continue;
                }
                if (Bot.Mover.CanGoToPoint(hit.position, out NavMeshPath path, true) && PathLength(path) < 9f)
                {
                    s.RunByFar = hit.position;
                    return true;
                }
                lastWhy = "noPath";
            }
        }
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.runBy.noPoint.{lastWhy}");
        return false;
    }

    /// <summary>
    /// The straight run from the stack across the doorway must not hit the open leaf (a door that opens into the
    /// corridor sticks out across it - the bot would run face-first into it, like the "stuck at the door" clip) or
    /// anything else on the navmesh (NavMesh.Raycast: the leaf's carve may not be in yet).
    /// </summary>
    private static bool RunByLaneClear(Session s, Vector3 from, Vector3 to, out string why)
    {
        if (NavMesh.Raycast(from, to, out _, -1))
        {
            why = "laneBlocked";
            return false;
        }
        OpenSegment(s.Door.Link, out Vector3 openA, out Vector3 openB);
        float length = HorizontalDistance(from, to);
        int samples = Mathf.Max(2, Mathf.CeilToInt(length / 0.25f));
        for (int i = 0; i <= samples; i++)
        {
            Vector3 p = Vector3.Lerp(from, to, i / (float)samples);
            if (DistanceToSegmentFlat(p, openA, openB) < 0.55f)
            {
                why = "leafInTheWay";
                return false;
            }
        }
        why = null;
        return true;
    }

    /// <summary>
    /// 2-3 short steps from the stack toward the doorway line (40-55% of the way to the peek point), 0.15-0.3s out each.
    /// </summary>
    private bool TryPrepareStepPeeks(Session s)
    {
        if (!s.PeekPointOk || s.Door.Door == null || s.Door.Door.DoorState != EDoorState.Open)
        {
            return false;
        }
        Vector3 toward = s.PeekPoint - s.Stack;
        foreach (float f in new[] { 0.5f, 0.4f, 0.55f })
        {
            if (NavMesh.SamplePosition(s.Stack + toward * f, out NavMeshHit hit, 0.4f, -1))
            {
                s.StepPoint = hit.position;
                s.StepPeeksLeft = Random.Range(2, 4);
                s.StepCrouch = Random.value < 0.5f;
                s.StepHoldTime = Random.Range(0.15f, 0.3f);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Alternate which side of the room the step peeks check (left/right of the room point along the door axis).
    /// </summary>
    private static Vector3 geoAxisOffset(Session s)
    {
        Vector3 side = Vector3.Cross(Vector3.up, s.BotSide).normalized;
        return side * (s.StepPeeksLeft % 2 == 0 ? 1.5f : -1.5f);
    }

    private bool MoveStep(Session s, Vector3 target, bool sprint, float stepTime, float walkSpeed = 0.75f)
    {
        if (HorizontalDistance(Bot.Position, target) < ARRIVE_DIST)
        {
            return true;
        }
        if (stepTime > MOVE_STEP_TIMEOUT)
        {
            End($"moveTimeout:{s.Step}");
            return false;
        }
        // Not getting anywhere (wedged behind a door leaf / against a wall): give up after 2.5s instead of pushing
        // into it for the full 12s (2026-09-27 video: 2.5m to the stack took 12s and ended in moveTimeout).
        if (stepTime < 0.1f || s.ProgressCheckTime <= 0f)
        {
            s.ProgressCheckTime = Time.time + 2.5f;
            s.ProgressCheckPos = Bot.Position;
        }
        else if (Time.time > s.ProgressCheckTime)
        {
            if (HorizontalDistance(Bot.Position, s.ProgressCheckPos) < 0.4f)
            {
                End($"stuck:{s.Step}");
                return false;
            }
            s.ProgressCheckTime = Time.time + 2.5f;
            s.ProgressCheckPos = Bot.Position;
        }
        if (s.NextMoveOrderTime < Time.time)
        {
            s.NextMoveOrderTime = Time.time + 0.75f;
            bool ok = sprint
                ? Bot.Mover.RunToPoint(target, true, ARRIVE_DIST * 0.7f, ESprintUrgency.High)
                : Bot.Mover.WalkToPoint(target, true, ARRIVE_DIST * 0.7f);
            if (!ok)
            {
                End($"noPath:{s.Step}");
                return false;
            }
        }
        if (!sprint)
        {
            // Approach at 0.75: at 0.45 a bot needed ~13s for an 8m approach and timed out at the door (second raid
            // test: 5 trap / 2 peek moveTimeouts, one bot restarting on door after door while walking slowly).
            Bot.Mover.SetTargetMoveSpeed(walkSpeed);
        }
        return false;
    }

    /// <summary>Just inside the frame at chest height - where someone stepping out of the room shows up first.</summary>
    private static Vector3 DoorMouth(Session s)
    {
        return s.Center - s.BotSide * 0.4f + Vector3.up * 1.3f;
    }

    private static bool InDoorwayLine(Session s, Vector3 position)
    {
        Vector3 axis = Vector3.Cross(s.BotSide, Vector3.up).normalized;
        return Mathf.Abs(Vector3.Dot(position - s.Center, axis)) < s.HalfWidth + 0.35f;
    }

    /// <summary>
    /// During the run-by: he's heard coming at the doorway (running, the door, a jump, or his footsteps right at the
    /// frame) -> stop the show: off the doorway line at a walk (to whichever end is closer, or stay if already off it),
    /// gun on the frame, hold. SAIN takes the shot the moment he's in sight.
    /// </summary>
    private bool RunByAbort(Session s)
    {
        if (!EnemyComingOut(s, out string heard) && !RoomEnemyAtDoor(s, out heard))
        {
            return false;
        }
        Player.EnableSprint(false);
        Bot.Mover.Stop();
        Vector3 position = Bot.Position;
        if (InDoorwayLine(s, position))
        {
            s.RunByBackTarget = HorizontalDistance(position, s.Stack) <= HorizontalDistance(position, s.RunByFar) ? s.Stack : s.RunByFar;
        }
        else
        {
            s.RunByBackTarget = position;
        }
        TacticDiagnostics.Count("door.runBy.abortHeard");
        if (LogOn) Log($"{Who()} run-by cut short at {s.Step}: heard {heard} -> off the doorway line, gun on the frame");
        SetStep(EStep.RunBySettle, "heardComingOut");
        return true;
    }

    /// <summary>The room enemy's footsteps (even walking) right at the doorway within the last second.</summary>
    private bool RoomEnemyAtDoor(Session s, out string what)
    {
        what = string.Empty;
        var hearing = s.Enemy?.Hearing;
        if (hearing == null || Time.time - hearing.LastHeardSoundTime > 1f || hearing.LastHeardSoundType != SAINSoundType.FootStep)
        {
            return false;
        }
        float toDoor = HorizontalDistance(hearing.LastHeardSoundPosition, s.Center);
        if (toDoor > 4f)
        {
            return false;
        }
        what = $"footsteps from {s.Enemy.EnemyName} {toDoor:0.0}m from the door";
        return true;
    }

    private static readonly float[] ANGLE_DEPTHS = { 2.4f, 2.0f, 2.9f };
    private static readonly float[] ANGLE_WIDTHS = { 0.8f, 0.4f, 1.3f };

    /// <summary>
    /// Where to hold after a run-by: on the stack's side of the frame, 2-2.9m back from the doorway and a bit wider than
    /// the frame, with the doorway mouth in clear view - someone stepping out shows up 2-3m in front of the gun instead
    /// of at arm's length beside it - and reachable in a straight line from here.
    /// </summary>
    private bool FindAngleHoldPoint(Session s, out Vector3 point)
    {
        Vector3 axis = Vector3.Cross(s.BotSide, Vector3.up).normalized;
        float side = Mathf.Sign(Vector3.Dot(s.Stack - s.Center, axis));
        Vector3 mouth = DoorMouth(s);
        Vector3 from = Bot.Position;
        foreach (float depth in ANGLE_DEPTHS)
        {
            foreach (float wide in ANGLE_WIDTHS)
            {
                Vector3 raw = s.Center + s.BotSide * depth + axis * side * (s.HalfWidth + wide);
                if (!SampleNav(raw, out Vector3 candidate) || Vector3.Dot(candidate - s.Center, s.BotSide) < 1.4f)
                {
                    continue;
                }
                if (Physics.Linecast(candidate + Vector3.up * 1.4f, mouth, LayersMaskController.HighPolyWithTerrainMask))
                {
                    continue;
                }
                if (NavMesh.Raycast(from, candidate, out _, -1))
                {
                    continue;
                }
                point = candidate;
                return true;
            }
        }
        TacticDiagnostics.Count("door.runBy.noAnglePoint");
        point = default;
        return false;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return (a - b).magnitude;
    }

    /// <summary>
    /// Decides at the frame whether the planned fake is worth doing right now (2026-09-27: fakes fired "out of the
    /// blue" with nobody around to bait, so it looked like a random heal/throw). Only when the room enemy was heard
    /// or located within the last 60s, is within 14m of the door, nobody is running at us, and the bot is at the frame.
    /// </summary>
    private EStep FakeOrHold(Session s)
    {
        if (!s.WantFakeNade && !s.WantFakeHeal)
        {
            return EStep.Hold;
        }
        string what = s.WantFakeNade ? "fake grenade" : "fake heal/stim";
        string why = null;
        Enemy enemy = s.Enemy;
        Vector3? known = enemy?.KnownPlaces.LastKnownPosition;
        if (enemy == null || known == null || enemy.TimeSinceLastKnownUpdated > FAKE_MAX_INFO_AGE)
        {
            why = "enemyInfoOld";
        }
        else if (HorizontalDistance(known.Value, s.Center) > FAKE_MAX_ENEMY_DOOR_DIST)
        {
            why = "enemyNotNearDoor";
        }
        else if (EnemyComingOut(s, out string heard))
        {
            why = $"heard({heard})";
        }
        else if (!CloseEnoughForFake(s, what))
        {
            why = "tooFarFromDoor";
        }
        else if (!SafeForFake(s, out string unsafeWhy))
        {
            why = unsafeWhy;
        }
        if (why != null)
        {
            if (LogOn) Log($"{Who()} {what} skipped: {why}");
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"trick.skipped.{why.Split('(')[0]}");
            s.WantFakeNade = false;
            s.WantFakeHeal = false;
            return EStep.Hold;
        }
        return s.WantFakeNade ? EStep.FakeNadeDraw : EStep.FakeHealStart;
    }

    /// <summary>
    /// 2026-09-28 field report: fakes were tried outdoors "because nobody can see me right now" with the whole body in the
    /// open, and the bot died mid-fake. A fake is only safe from real cover: (1) no known enemy has a line of sight to the
    /// bot's chest from where it was last known, (2) indoors, or boxed in (5 of 8 directions blocked within 4m at chest
    /// height - a single wall at your back outdoors doesn't count), (3) not being shot at.
    /// </summary>
    private bool SafeForFake(Session s, out string why)
    {
        if (BotOwner.Memory.IsUnderFire)
        {
            why = "underFire";
            return false;
        }
        Vector3 chest = Bot.Position + Vector3.up * 1.3f;
        var enemies = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            Enemy e = enemies[i];
            if (e == null)
            {
                continue;
            }
            if (e.IsVisible)
            {
                why = $"exposed({e.EnemyName} visible)";
                return false;
            }
            Vector3? pos = e.KnownPlaces.LastKnownPosition;
            if (pos == null || e.TimeSinceLastKnownUpdated > 30f)
            {
                continue;
            }
            if (!Physics.Linecast(pos.Value + Vector3.up * 1.5f, chest, LayersMaskController.HighPolyWithTerrainMask))
            {
                why = $"exposed(line of sight to {e.EnemyName})";
                return false;
            }
        }
        if (!Bot.Memory.Location.UnderRoof)
        {
            int blocked = 0;
            for (int k = 0; k < 8; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                if (Physics.Raycast(chest, dir, 4f, LayersMaskController.HighPolyWithTerrainMask))
                {
                    blocked++;
                }
            }
            if (blocked < 5)
            {
                why = $"exposed(outdoors, open {8 - blocked}/8 sides)";
                return false;
            }
        }
        why = null;
        return true;
    }

    /// <summary>
    /// Fakes only work right at the frame: the point is that the enemy bolts out at the sound and runs into
    /// the bot's gun a moment later. From further back it's just a noise and the gun isn't up in time.
    /// </summary>
    private bool CloseEnoughForFake(Session s, string what)
    {
        float dist = HorizontalDistance(Bot.Position, s.Center);
        if (dist <= FAKE_MAX_DOOR_DIST)
        {
            return true;
        }
        if (LogOn) Log($"{Who()} {what} skipped: {dist:0.0}m from the door (max {FAKE_MAX_DOOR_DIST:0.0}m)");
        TacticDiagnostics.Count("trick.tooFarFromDoor");
        return false;
    }

    private bool DrawGrenadeForFake()
    {
        var grenades = BotOwner.WeaponManager?.Grenades;
        if (grenades == null || grenades.ThrowindNow || !grenades.HaveGrenade)
        {
            if (LogOn) Log($"{Who()} fake grenade skipped: no grenade or already throwing");
            return false;
        }
        grenades.CheckGrenade();
        var nade = grenades.grenade;
        if (nade == null)
        {
            if (LogOn) Log($"{Who()} fake grenade skipped: CheckGrenade found none");
            return false;
        }
        _fakeDrawPending = true;
        _fakeDrawPendingUntil = Time.time + 2.5f;
        _lastFakeNadeTime = Time.time;
#if SPT5
        // EFT 1.3.5 interop: Callback<T> is a native delegate; SetInHands has a managed System.Action<Result<T>> overload.
        System.Action<Result<IGrenadeController>> callback = result =>
#else
        Callback<IGrenadeController> callback = result =>
#endif
        {
            _fakeDrawPending = false;
            if (LogOn) Log($"{Who()} fake grenade drawn: {(result.Value != null ? "in hands" : "FAILED")}");
            if (!Alive())
            {
                // Killed during the draw: never change the hands of a corpse (2026-09-28: standing corpse right when a
                // fake grenade was being drawn - a weapon swap landing on a dead player can stop the ragdoll).
                TacticDiagnostics.Count("fakeNade.drawLandedDead");
                return;
            }
            if (result.Value != null)
            {
                // The draw sound has played - that was the trick. Put it straight away, whatever step we're in
                // (or if the tactic already ended), so a live grenade never sits in hand.
                bool ok = BotOwner.WeaponManager?.Selector?.TakePrevWeapon() == true;
                if (ok)
                {
                    _putAwayIssuedTime = Time.time;
                }
                if (LogOn) Log($"{Who()} fake grenade drawn -> put away at once: TakePrevWeapon={ok}");
                TacticDiagnostics.Count(ok ? "fakeNade.putAwayOnLand" : "fakeNade.putAwayOnLandRefused");
            }
            TacticDiagnostics.Count(result.Value != null ? "fakeNade.drawn" : "fakeNade.drawFailed");
        };
        Player.SetInHands(nade, callback);
        _emergencyWindowUntil = Time.time + FAKE_NADE_SHOW_TIME + EMERGENCY_WINDOW_AFTER_FAKE;
        return true;
    }

    /// <summary>
    /// Puts the weapon back if a grenade is in hands and no real throw is running. Returns true
    /// once the hands no longer hold a grenade.
    /// </summary>
    /// <summary>The bot's player is alive (hands/weapon changes must never be issued to a corpse).</summary>
    private bool Alive()
    {
        return Player != null && Player.HealthController?.IsAlive == true;
    }

    private bool RestoreWeaponIfHoldingGrenade()
    {
        if (!Alive())
        {
            return true;
        }
        // Field log: the holster step ran while the draw animation was still in progress (hands not a grenade yet),
        // "succeeded" at once, then the draw finished and the bot stood 5s with a live grenade in hand - and SAIN's
        // normal throw logic threw it at the player who rushed in. Wait until the draw has landed (callback) first.
        if (_fakeDrawPending && Time.time < _fakeDrawPendingUntil)
        {
            return false;
        }
        if (!Il2.Is<IGrenadeController>(Player.HandsController))
        {
            return true;
        }
        var weaponManager = BotOwner.WeaponManager;
        if (weaponManager == null || weaponManager.Grenades.ThrowindNow || weaponManager.Selector.IsChanging)
        {
            return false;
        }
        // The put-away issued in the draw callback is still animating: don't hammer TakePrevWeapon (log showed 3 refusals).
        if (Time.time - _putAwayIssuedTime < 1.5f)
        {
            return false;
        }
        if (_nextHolsterAttempt < Time.time)
        {
            _nextHolsterAttempt = Time.time + 0.2f;
            bool ok = weaponManager.Selector.TakePrevWeapon();
            if (LogOn) Log($"{Who()} fake grenade put away: TakePrevWeapon={ok}");
            TacticDiagnostics.Count(ok ? "fakeNade.putAway" : "fakeNade.putAwayRefused");
        }
        return false;
    }

    private float _nextHolsterAttempt;
    private float _putAwayIssuedTime = -100f;
    private bool _fakeDrawPending;
    private float _fakeDrawPendingUntil;
    private float _lastFakeNadeTime = -100f;

    /// <summary>
    /// The fake grenade is a bluff: for a few seconds after it, SAIN's normal grenade logic must not turn it into
    /// a real throw at whoever reacts to the sound (GrenadeThrowDecider checks this).
    /// </summary>
    public bool RecentFakeGrenade
    {
        get { return Time.time - _lastFakeNadeTime < 8f; }
    }

    /// <summary>
    /// A heal can only be started when a body part is actually damaged (EFT refuses otherwise),
    /// so the fake heal is only planned for hurt bots - the same situation a player uses it in.
    /// </summary>
    private bool CanFakeHeal()
    {
        if (!Settings.FakeHeal)
        {
            return false;
        }
        var medecine = BotOwner.Medecine;
        if (medecine == null || medecine.Using)
        {
            return false;
        }
        // Real healing comes first: bleeding or badly hurt -> no fake, SAIN's own heal decision handles it.
        var status = Bot.Memory.Health.HealthStatus;
        if (medecine.FirstAid?.IsBleeding == true || status == ETagStatus.BadlyInjured || status == ETagStatus.Dying)
        {
            return false;
        }
        bool hurt = medecine.FirstAid != null && !medecine.FirstAid.Using && medecine.FirstAid.Have2Do;
        bool haveStim = medecine.Stimulators?._stimulator != null && !medecine.Stimulators.Using;
        return hurt || haveStim;
    }

    private bool _fakeStimRunning;
    private float _fakeStimStartTime;

    /// <summary>
    /// Stim version of the fake: start the injector (audible) and switch back before it goes in.
    /// Used when the bot isn't hurt (a heal can't start then) but carries a stim.
    /// </summary>
    private bool StartFakeStim()
    {
        var stims = BotOwner.Medecine?.Stimulators;
        var stim = stims?._stimulator;
        if (stim == null || stims.Using)
        {
            if (LogOn) Log($"{Who()} fake stim skipped: no stim or already using one");
            return false;
        }
#if SPT5
        System.Action<Result<IMedsController>> callback = result =>
#else
        Callback<IMedsController> callback = result =>
#endif
        {
            if (LogOn) Log($"{Who()} fake stim in hands: {(result.Value != null ? "yes" : "FAILED")}");
        };
        Player.SetInHands(stim, EBodyPart.Chest, stim.GetRandomAnimationVariant(), callback);
        _fakeStimRunning = true;
        _fakeStimStartTime = Time.time;
        _emergencyWindowUntil = Time.time + 0.8f + EMERGENCY_WINDOW_AFTER_FAKE;
        if (LogOn) Log($"{Who()} fake stim start: {stim.ShortName.Localized()} (will cancel before injecting)");
        TacticDiagnostics.Count("fakeStim.started");
        return true;
    }

    private bool _fakeHealRunning;

    private bool StartFakeHeal()
    {
        var firstAid = BotOwner.Medecine?.FirstAid;
        if (firstAid == null || firstAid.Using || !firstAid.Have2Do)
        {
            if (StartFakeStim())
            {
                return true;
            }
            if (LogOn) Log($"{Who()} fake heal skipped: nothing to heal or already healing");
            return false;
        }
        firstAid.TryApplyToCurrentPart();
        _fakeHealRunning = firstAid.Using;
        if (_fakeHealRunning)
        {
            _emergencyWindowUntil = Time.time + FAKE_HEAL_SHOW_TIME + EMERGENCY_WINDOW_AFTER_FAKE;
        }
        if (LogOn) Log($"{Who()} fake heal start: {(_fakeHealRunning ? "healing (will cancel)" : "FAILED to start")}");
        TacticDiagnostics.Count(_fakeHealRunning ? "fakeHeal.started" : "fakeHeal.failedToStart");
        return _fakeHealRunning;
    }

    private void CancelFakeHeal(string why)
    {
        if (!Alive())
        {
            _fakeStimRunning = false;
            _fakeHealRunning = false;
            return;
        }
        if (_fakeStimRunning)
        {
            _fakeStimRunning = false;
            bool ok = BotOwner.WeaponManager?.Selector?.TakePrevWeapon() == true;
            if (LogOn) Log($"{Who()} fake stim cancelled ({why}) after {Time.time - _fakeStimStartTime:0.0}s: TakePrevWeapon={ok}");
            TacticDiagnostics.Count(ok ? "fakeStim.cancelled" : "fakeStim.cancelRefused");
        }
        if (!_fakeHealRunning)
        {
            return;
        }
        _fakeHealRunning = false;
        var firstAid = BotOwner.Medecine?.FirstAid;
        if (firstAid != null && firstAid.Using)
        {
            // BSG's own cancel: TakePrevWeapon + heal cooldown. The cooldown (Mind.HEAL_DELAY_SEC) would also hold back
            // the REAL heal SAIN decides on later, so give it back right away.
            float before = firstAid._nextPosibleUseTime;
            SAIN.Patches.Fixes.StaleFirstAidTimerPatch.StopNow(firstAid);
            firstAid._nextPosibleUseTime = Mathf.Min(firstAid._nextPosibleUseTime, Mathf.Max(before, Time.time + 0.5f));
            if (LogOn) Log($"{Who()} fake heal cancelled ({why})");
        }
    }

    /// <summary>
    /// Used when the tactic is interrupted (usually because the enemy just appeared) so the bot
    /// never starts a firefight with a fake grenade still in its hands. Mirrors what
    /// BotGrenadeController.EndAll does after a real throw: TakePrevWeapon, and if that is refused
    /// right now, retry once shortly after.
    /// </summary>
    private void ForceRestoreWeapon()
    {
        if (!Alive() || !Il2.Is<IGrenadeController>(Player.HandsController))
        {
            return;
        }
        var weaponManager = BotOwner.WeaponManager;
        if (weaponManager == null || weaponManager.Grenades.ThrowindNow)
        {
            return;
        }
        if (Time.time - _putAwayIssuedTime < 1.5f)
        {
            // Already being put away (fake grenade callback).
            return;
        }
        bool ok = weaponManager.Selector.TakePrevWeapon();
        if (LogOn) Log($"{Who()} interrupted with a grenade in hands, TakePrevWeapon={ok}");
        if (!ok)
        {
            BotOwner.AITaskManager.RegisterDelayedTask(
                BotOwner,
                1f,
                () =>
                {
                    if (Alive() && Il2.Is<IGrenadeController>(Player.HandsController) && !weaponManager.Grenades.ThrowindNow)
                    {
                        if (LogOn) Log($"{Who()} retry put away grenade: TakePrevWeapon={weaponManager.Selector.TakePrevWeapon()}");
                    }
                }
            );
        }
    }

    // ---------------------------------------------------------------- squad / multiple enemies

    private readonly struct DoorClaim(string profileId, string name, float until)
    {
        public readonly string ProfileId = profileId;
        public readonly string Name = name;
        public readonly float Until = until;
    }

    /// <summary>
    /// One bot per door and squad at a time (static), so two squadmates don't both close the door, throw grenades at it or
    /// peek it together. Rebuild (SAIN rc2): per squad - before, a bot at a door took it away from the squad on the other side too.
    /// </summary>
    private static readonly Dictionary<(int, string), DoorClaim> _doorClaims = new();

    private (int, string) ClaimKey(int doorId)
    {
        return (doorId, Bot.Squad.SquadInfo?.GUID ?? Bot.ProfileId);
    }

    private float _nextSquadCheckTime;

    private bool DoorClaimedByOther(int doorId, out string holder)
    {
        holder = string.Empty;
        if (!_doorClaims.TryGetValue(ClaimKey(doorId), out DoorClaim claim))
        {
            return false;
        }
        if (claim.ProfileId == Bot.ProfileId || claim.Until < Time.time)
        {
            _doorClaims.Remove(ClaimKey(doorId));
            return false;
        }
        holder = claim.Name;
        return true;
    }

    /// <summary>
    /// Things that make a solo door tactic wrong when more than one player is involved:
    ///  - a teammate is inside the room / on the enemy's side of the door (never close it on them),
    ///  - a teammate is right at the door, i.e. pushing through it anyway,
    ///  - another known enemy is on OUR side of the door (someone flanking while we stare at the door).
    /// </summary>
    private bool SquadOrFlankProblem(
        Vector3 doorCenter,
        Vector3 botSide,
        Enemy goalEnemy,
        out string reason,
        bool flankOnly,
        HashSet<string> ignoreMates
    )
    {
        var members = flankOnly ? null : Bot.Squad.Members;
        if (members != null)
        {
            foreach (var member in members.Values)
            {
                if (member == null || Il2.Same(member, Bot) || member.IsDead)
                {
                    continue;
                }
                if (ignoreMates != null && ignoreMates.Contains(member.ProfileId))
                {
                    continue;
                }
                Vector3 toMate = member.Position - doorCenter;
                toMate.y = 0f;
                float dist = toMate.magnitude;
                if (dist < 2.5f)
                {
                    reason = $"teammatePushingDoor({member.name})";
                    return true;
                }
                if (dist < MAX_ENEMY_DOOR_DIST && Vector3.Dot(toMate, botSide) < -0.3f)
                {
                    reason = $"teammateInsideRoom({member.name})";
                    return true;
                }
            }
        }

        var enemies = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            Enemy other = enemies[i];
            if (other == null || ReferenceEquals(other, goalEnemy))
            {
                continue;
            }
            if (!other.IsVisible && other.TimeSinceLastKnownUpdated > 5f)
            {
                continue;
            }
            Vector3? known = other.KnownPlaces.LastKnownPosition;
            if (known == null)
            {
                continue;
            }
            Vector3 toOther = known.Value - doorCenter;
            toOther.y = 0f;
            if (toOther.magnitude < 15f && Vector3.Dot(toOther, botSide) > 0f)
            {
                reason = $"otherEnemyOnOurSide({other.EnemyName}, {toOther.magnitude:0}m)";
                return true;
            }
        }
        reason = string.Empty;
        return false;
    }

    // ---------------------------------------------------------------- squad roles

    private sealed class RoleAssignment
    {
        public EPlan Role;
        public BotComponent Leader;
        public string EnemyProfileId;
        public DoorDataStruct Door;
        public Vector3 Center;
        public Vector3 BotSide;
        public Vector3 Point;
        public Vector3 Look;
        public float Until;
    }

    private RoleAssignment _pendingRole;

    /// <summary>
    /// Leader side: the nearest teammate who knows the same enemy gets Overwatch (cross angle on the
    /// door from the other edge, 5.5-7m back so a door grenade doesn't get cancelled), the next one
    /// gets Rear Guard (holds where it is and watches away from the door). Assignments expire in 3s if
    /// the teammate's own decision loop doesn't pick them up.
    /// </summary>
    private void AssignSquadRoles(Session leader, DoorGeometry geo)
    {
        var members = Bot.Squad.Members;
        if (members == null || members.Count <= 1)
        {
            TacticDiagnostics.Count("door.role.solo");
            return;
        }
        string enemyId = leader.Enemy.EnemyProfileId;
        List<BotComponent> candidates = FindRoleCandidates(geo, enemyId);
        if (candidates.Count == 0)
        {
            if (LogOn) Log($"{Who()} squad roles: no teammate near the door who knows this enemy");
            TacticDiagnostics.Count("door.role.noMateAvailable");
            return;
        }
        candidates.Sort((a, b) => HorizontalDistance(a.Position, geo.Center).CompareTo(HorizontalDistance(b.Position, geo.Center)));

        string overwatchName = "none";
        string rearName = "none";
        int index = 0;
        if (FindOverwatchPoint(geo, out Vector3 overwatch))
        {
            BotComponent mate = candidates[index++];
            mate.DoorTactic.ReceiveRole(
                new RoleAssignment
                {
                    Role = EPlan.Overwatch,
                    Leader = Bot,
                    EnemyProfileId = enemyId,
                    Door = geo.Data,
                    Center = geo.Center,
                    BotSide = geo.BotSide,
                    Point = overwatch,
                    Look = geo.Center + Vector3.up * 1.2f,
                    Until = Time.time + 3f,
                }
            );
            leader.SupportIds.Add(mate.ProfileId);
            overwatchName = mate.name;
            TacticDiagnostics.Count("door.role.overwatchAssigned");
        }
        else
        {
            TacticDiagnostics.Count("door.role.noOverwatchPoint");
        }
        if (index < candidates.Count)
        {
            BotComponent mate = candidates[index];
            Vector3 away = mate.Position - geo.Center;
            away.y = 0f;
            away = away.sqrMagnitude > 0.01f ? away.normalized : geo.BotSide;
            mate.DoorTactic.ReceiveRole(
                new RoleAssignment
                {
                    Role = EPlan.RearGuard,
                    Leader = Bot,
                    EnemyProfileId = enemyId,
                    Door = geo.Data,
                    Center = geo.Center,
                    BotSide = geo.BotSide,
                    Point = mate.Position,
                    Look = mate.Position + away * 10f + Vector3.up * 1.3f,
                    Until = Time.time + 3f,
                }
            );
            leader.SupportIds.Add(mate.ProfileId);
            rearName = mate.name;
            TacticDiagnostics.Count("door.role.rearGuardAssigned");
        }
        if (LogOn) Log($"{Who()} squad roles for door {geo.Data.Id}: overwatch={overwatchName} rearGuard={rearName} (candidates={candidates.Count})");
    }

    private List<BotComponent> FindRoleCandidates(DoorGeometry geo, string enemyId)
    {
        var result = new List<BotComponent>();
        var members = Bot.Squad.Members;
        if (members == null)
        {
            return result;
        }
        foreach (var member in members.Values)
        {
            if (member == null || Il2.Same(member, Bot) || member.IsDead || member.DoorTactic == null || member.DoorTactic.Active)
            {
                continue;
            }
            Enemy theirs = member.GoalEnemy;
            if (theirs == null || theirs.EnemyProfileId != enemyId || theirs.IsVisible)
            {
                continue;
            }
            Vector3 toMate = member.Position - geo.Center;
            toMate.y = 0f;
            if (toMate.magnitude > Settings.SquadRoleMaxDistance || Vector3.Dot(toMate, geo.BotSide) < 0f)
            {
                continue;
            }
            result.Add(member);
        }
        return result;
    }

    private bool FindOverwatchPoint(DoorGeometry geo, out Vector3 result)
    {
        // Opposite edge of the frame from the leader's stack, back far enough for a cross angle and to
        // stay out of the door grenade's teammate radius.
        float side = -Mathf.Sign(Vector3.Dot(Bot.Position - geo.Center, geo.Axis));
        if (side == 0f)
        {
            side = -1f;
        }
        float[] depths = [7f, 6.5f, 6f, 5.5f];
        float[] laterals = [geo.HalfWidth + 1.5f, geo.HalfWidth + 0.8f, 0f];
        foreach (float depth in depths)
        {
            foreach (float lateral in laterals)
            {
                Vector3 raw = geo.Center + geo.BotSide * depth + geo.Axis * side * lateral;
                if (SampleOnBotSide(raw, geo, out Vector3 point) && Bot.Mover.CanGoToPoint(point, out _, true))
                {
                    result = point;
                    return true;
                }
            }
        }
        result = default;
        return false;
    }

    private void ReceiveRole(RoleAssignment role)
    {
        _pendingRole = role;
    }

    /// <summary>
    /// Support side: picked up from ShallUse on this bot's own decision tick.
    /// </summary>
    private bool TryStartSupportRole(Enemy enemy, out string reason)
    {
        RoleAssignment role = _pendingRole;
        reason = string.Empty;
        if (role == null)
        {
            return false;
        }
        _pendingRole = null;
        if (!TacticsOn || !Settings.SquadRoles)
        {
            reason = "rolesDisabled";
            return false;
        }
        if (role.Until < Time.time || role.Leader == null || role.Leader.IsDead || role.Leader.DoorTactic.LeadingDoorId != role.Door.Id)
        {
            reason = "roleExpired";
            TacticDiagnostics.Count("door.role.expiredBeforeStart");
            return false;
        }
        if (enemy == null || enemy.EnemyProfileId != role.EnemyProfileId || enemy.IsVisible)
        {
            reason = "roleEnemyMismatch";
            TacticDiagnostics.Count("door.role.enemyMismatch");
            return false;
        }
        var s = new Session
        {
            Plan = role.Role,
            Enemy = enemy,
            Door = role.Door,
            Center = role.Center,
            BotSide = role.BotSide,
            InsidePoint = role.Center - role.BotSide * 1.5f + Vector3.up * 1.2f,
            OverwatchPoint = role.Point,
            HoldLook = role.Look,
            HoldTime = SESSION_MAX_TIME,
            HoldPose = role.Role == EPlan.Overwatch ? 0.6f : 0.8f,
            IsSupport = true,
            Leader = role.Leader,
            StartTime = Time.time,
            FirstStep = role.Role switch
            {
                EPlan.Overwatch => EStep.MoveToOverwatch,
                _ => EStep.Hold,
            },
        };
        _session = s;
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.role.start.{role.Role}");
        if (LogOn) Log(
            $"{Who()} START plan={role.Role} for leader {role.Leader.name} door={role.Door.Id} "
                + $"point={HorizontalDistance(role.Point, role.Center):0.0}m from door"
        );
        SetStep(s.FirstStep, "squadRole");
        reason = $"support:{role.Role}";
        return true;
    }

    /// <summary>
    /// Support bots end shortly after the leader stops working the door (done, dead, or switched).
    /// </summary>
    private bool LeaderStillOnDoor(Session s, float time)
    {
        BotComponent leader = s.Leader;
        if (leader == null || leader.IsDead)
        {
            End("leaderGone");
            return false;
        }
        if (leader.DoorTactic.LeadingDoorId == s.Door.Id)
        {
            s.LeaderGoneTime = -1f;
            return true;
        }
        if (s.LeaderGoneTime < 0f)
        {
            s.LeaderGoneTime = time;
        }
        if (time - s.LeaderGoneTime > 2f)
        {
            End("leaderDone");
            return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- third party

    private int _resumeDoorId = -1;
    private string _resumeEnemyId;
    private string _resumeReason;
    private float _resumeUntil;

    private static bool IsThirdPartyResult(string result)
    {
        return result.StartsWith("underFire")
            || result.StartsWith("otherEnemyActive")
            || result.StartsWith("otherEnemyOnOurSide")
            || result.StartsWith("closeGunfire")
            || result.StartsWith("goalEnemyChanged");
    }

    /// <summary>
    /// 2026-09-27 field report: once the room enemy was the target, the bot kept working the door until a third party
    /// actually shot it. Now any other known enemy that is visible, or was heard within 25m in the last 3s, drops the
    /// door (and blocks starting / resuming one) so SAIN's normal decisions deal with them.
    /// </summary>
    private bool OtherEnemyActive(Enemy goal, Vector3 doorCenter, Vector3 botSide, out string what)
    {
        what = string.Empty;
        var enemies = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            Enemy other = enemies[i];
            if (other == null || ReferenceEquals(other, goal))
            {
                continue;
            }
            if (other.IsVisible)
            {
                what = $"{other.EnemyName} visible";
                return true;
            }
            var hearing = other.Hearing;
            if (hearing != null && Time.time - hearing.LastHeardSoundTime < 3f)
            {
                Vector3 heardAt = hearing.LastHeardSoundPosition;
                // zzap: heard inside the same room (beyond the door, near it) = one more enemy in the room we're working,
                // e.g. his squadmate. Not a third party - before, a squad in a room made door tactics impossible.
                if (Vector3.Dot(heardAt - doorCenter, botSide) < -0.3f && HorizontalDistance(heardAt, doorCenter) < MAX_ENEMY_DOOR_DIST + 4f)
                {
                    continue;
                }
                float dist = HorizontalDistance(heardAt, Bot.Position);
                if (dist < 25f)
                {
                    // zzap remake5: a floor up or down (indoors) is not the fight at this door - Labs / Reserve bunkers / Interchange
                    // stairwells counted steps a floor away as a third party 25 m around. Gunfire keeps its own rule (CloseThirdPartyGunfire).
                    if (!other.IsVisible && SAIN.Classes.Bot.Sense.Hearing.HearingAnalysis.OtherFloor(Bot, heardAt)
                        && hearing.LastHeardSoundType != SAINSoundType.Shot && hearing.LastHeardSoundType != SAINSoundType.SuppressedShot)
                    {
                        TacticDiagnostics.Count("door.thirdParty.otherFloorIgnored");
                        continue;
                    }
                    what = $"{other.EnemyName} heard ({hearing.LastHeardSoundType}) {dist:0}m away";
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Someone other than the room enemy was heard shooting close by (any side of the door).
    /// </summary>
    private bool CloseThirdPartyGunfire(Session s, out string what)
    {
        what = string.Empty;
        float maxDist = Settings.CloseGunfireDistance;
        if (maxDist <= 0f)
        {
            return false;
        }
        var enemies = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            Enemy other = enemies[i];
            if (other == null || ReferenceEquals(other, s.Enemy))
            {
                continue;
            }
            var hearing = other.Hearing;
            if (hearing == null || Time.time - hearing.LastHeardSoundTime > 2f)
            {
                continue;
            }
            if (hearing.LastHeardSoundType != SAINSoundType.Shot && hearing.LastHeardSoundType != SAINSoundType.SuppressedShot)
            {
                continue;
            }
            float dist = HorizontalDistance(hearing.LastHeardSoundPosition, Bot.Position);
            if (dist < maxDist)
            {
                what = $"third party {other.EnemyName} shooting {dist:0}m away";
                return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- listening

    /// <summary>
    /// True if running footsteps (sprint) were just heard from ANY known enemy within 20m of the bot or 7m of the
    /// door (user: "running sounds cancel everything"), or the room enemy jumped / landed / used the door near it.
    /// Plain walking doesn't count - someone sneaking up isn't committing yet.
    /// </summary>
    private bool EnemyComingOut(Session s, out string what)
    {
        what = string.Empty;
        var enemies = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            Enemy enemy = enemies[i];
            var hearing = enemy?.Hearing;
            if (hearing == null || Time.time - hearing.LastHeardSoundTime > 1.2f)
            {
                continue;
            }
            float toDoor = HorizontalDistance(hearing.LastHeardSoundPosition, s.Center);
            float toBot = HorizontalDistance(hearing.LastHeardSoundPosition, Bot.Position);
            bool near;
            switch (hearing.LastHeardSoundType)
            {
                case SAINSoundType.Sprint:
                    near = toBot < 20f || toDoor < 7f;
                    break;
                case SAINSoundType.Jump:
                case SAINSoundType.Land:
                case SAINSoundType.Door:
                case SAINSoundType.DoorBreach:
                    near = ReferenceEquals(enemy, s.Enemy) && toDoor < 7f;
                    break;
                default:
                    near = false;
                    break;
            }
            if (near)
            {
                what = $"{hearing.LastHeardSoundType} from {enemy.EnemyName} {toBot:0.0}m away ({toDoor:0.0}m from the door)";
                return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- emergency retreat

    private float _emergencyWindowUntil;
    private float _retreatUntil;

    /// <summary>
    /// Checked by EnemyDecisionClass before anything else (right after the ammo check). Right after a
    /// fake grenade/heal the bot's gun isn't up; if the enemy takes the bait and comes at the bot faster
    /// than it can shoot, run back to cover (SAIN Retreat) and re-take the fight from there. If the gun
    /// is already up this returns false and SAIN's normal StandAndShoot takes the shot.
    /// </summary>
    public bool ShallEmergencyRetreat(Enemy enemy, out string reason)
    {
        float time = Time.time;
        if (_retreatUntil > time)
        {
            if (!WeaponReady() || time < _retreatUntil - (3f - EMERGENCY_MIN_RETREAT_TIME))
            {
                reason = "emergencyRetreatActive";
                return true;
            }
            _retreatUntil = 0f;
            if (LogOn) Log($"{Who()} emergency retreat over: gun ready={WeaponReady()}, back to normal SAIN decisions");
        }
        if (_emergencyWindowUntil < time || enemy == null || WeaponReady())
        {
            reason = string.Empty;
            return false;
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        bool close = known != null && HorizontalDistance(known.Value, Bot.Position) < Settings.EmergencyRetreatDistance;
        // Only when the enemy is actually out and visible: a heard rush may be a fake, the tactic's own
        // sound check already cancels the trick and re-holds the door for that.
        bool coming = enemy.IsVisible;
        if (!close || !coming)
        {
            reason = string.Empty;
            return false;
        }
        _emergencyWindowUntil = 0f;
        _retreatUntil = time + 3f;
        if (LogOn) Log(
            $"{Who()} EMERGENCY RETREAT: enemy {(enemy.IsVisible ? "visible" : "heard")} at "
                + $"{HorizontalDistance(known.Value, Bot.Position):0.0}m while gun not ready (hands={Il2.TypeName(Player.HandsController)})"
        );
        TacticDiagnostics.Count("emergencyRetreat.start");
        CancelFakeHeal("emergencyRetreat");
        ForceRestoreWeapon();
        End("emergencyRetreat");
        reason = "emergencyRetreatStart";
        return true;
    }

    private bool WeaponReady()
    {
        var weaponManager = BotOwner.WeaponManager;
        if (weaponManager == null)
        {
            return false;
        }
        if (Il2.Is<IGrenadeController>(Player.HandsController) || Il2.Is<IMedsController>(Player.HandsController))
        {
            return false;
        }
        return !weaponManager.Selector.IsChanging;
    }

    // ---------------------------------------------------------------- lifecycle

    private void SetStep(EStep step, string why)
    {
        Session s = _session;
        if (s == null)
        {
            return;
        }
        if (LogOn) Log($"{Who()} step {s.Step} -> {step} ({why}) t={Time.time - s.StartTime:0.0}s");
        s.Step = step;
        s.StepStartTime = Time.time;
        s.ProgressCheckTime = 0f;
        // Door-proximity slowdown (BotPathData) is only lifted for the quick peek hops.
        Bot.Mover.IgnoreDoorSlow = step == EStep.PeekOut || step == EStep.PeekBack || step == EStep.ModRamCharge;
        s.NextMoveOrderTime = 0f;
        if (step == EStep.Hold)
        {
            s.DoorStateAtHoldStart = s.Door.Door != null ? s.Door.Door.DoorState : EDoorState.None;
        }
    }

    /// <summary>
    /// Called by DoorTacticAction.Stop: the combat layer switched to another decision (usually
    /// StandAndShoot because the enemy showed up) or the layer went inactive.
    /// </summary>
    public void OnActionStopped()
    {
        if (_session != null && Bot.Decision.CurrentCombatDecision == ECombatDecision.DoorTactic)
        {
            // SAINLayer restarts the action on ANY decision change (self action, squad decision). Still our
            // decision -> the new DoorTacticAction continues this session; don't cancel tricks or end it.
            TacticDiagnostics.Count("door.actionRestartKept");
            return;
        }
        Bot.Mover.IgnoreDoorSlow = false;
        CancelFakeHeal("interrupted");
        ForceRestoreWeapon();
        if (_session == null)
        {
            return;
        }
        ECombatDecision next = Bot.Decision.CurrentCombatDecision;
        string why = next == ECombatDecision.StandAndShoot
            ? "enemySpotted(StandAndShoot)"
            : BotOwner.Memory.IsUnderFire ? $"underFire(interrupted:{next})" : $"interrupted({next})";
        End(why);
    }

    public void End(string result)
    {
        Session s = _session;
        if (s == null)
        {
            return;
        }
        _session = null;
        Bot.Mover.IgnoreDoorSlow = false;
        EndDoorMods(s);
        // The tactic walks at 0.45-0.7 and crouches; SAIN's StandAndShoot never resets either, so without this
        // the bot kept slow-walking (and backing off at slow-walk speed) after the tactic ended (first raid test).
        Bot.Mover.SetTargetMoveSpeed(1f);
        Bot.Mover.SetTargetPose(1f);
        CancelFakeHeal("sessionEnd");
        if (_doorClaims.TryGetValue(ClaimKey(s.Door.Id), out DoorClaim claim) && claim.ProfileId == Bot.ProfileId)
        {
            _doorClaims.Remove(ClaimKey(s.Door.Id));
        }
        string resultKey = result.Contains("(") ? result.Substring(0, result.IndexOf('(')) : result.Split(':')[0];
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"door.end.{s.Plan}.{resultKey}");
        float time = Time.time;
        _doorCooldowns[s.Door.Id] = time + DOOR_COOLDOWN_AFTER_SESSION;
        _nextAllowedTime = time + GLOBAL_COOLDOWN;
        _cooldownFromRoll = false;
        if (time - s.StartTime < FIZZLE_TIME
            && (resultKey == "enemySpotted" || resultKey == "rushInstead" || resultKey == "interrupted" || resultKey == "goalEnemyChanged"))
        {
            // Never got going (he came back in sight / SAIN switched straight away): not a used-up door. 60s here blocked
            // the real chance a few seconds later.
            _doorCooldowns[s.Door.Id] = time + 8f;
            _nextAllowedTime = time + 3f;
            TacticDiagnostics.Count("door.fizzled");
        }
        if (resultKey == "moveTimeout" || resultKey == "stuck" || resultKey == "noPath" || resultKey == "doorDidNotOpen" || resultKey == "doorOpenFailed")
        {
            // Failed to even get going: don't chain straight into the next door (one bot started 8 sessions in a row).
            _nextAllowedTime = time + FAIL_COOLDOWN;
        }
        if (!s.IsSupport && Settings.ResumeAfterThirdParty && IsThirdPartyResult(result) && s.Enemy != null)
        {
            // Come back to this door once the third party is dealt with: short cooldown, no re-roll.
            _doorCooldowns[s.Door.Id] = time + 5f;
            _nextAllowedTime = time + 3f;
            _resumeDoorId = s.Door.Id;
            _resumeEnemyId = s.Enemy.EnemyProfileId;
            _resumeUntil = time + Settings.ResumeWindow;
            _resumeReason = result;
            TacticDiagnostics.Count("door.resumeArmed");
            if (LogOn) Log($"{Who()} door {s.Door.Id} dropped for a third party ({result}) - will resume within {Settings.ResumeWindow:0}s if the room enemy is still there");
        }
        if (LogOn) Log(
            $"{Who()} END plan={s.Plan} lastStep={s.Step} result={result} duration={time - s.StartTime:0.0}s "
                + $"jumped={s.Jumped} fakeNade={s.FakeNadeDrawn} fakeHeal={s.FakeHealStarted} enemyVisibleNow={s.Enemy?.IsVisible}"
        );
    }

    public override void Init()
    {
        if (Player != null)
        {
#if SPT5
            NativeEvents.Add<EFT.OnPlayerDead>(Player, "OnPlayerDead", Player.add_OnPlayerDead, OnOwnDeath);
#else
            Player.OnPlayerDead += OnOwnDeath;
#endif
        }
        base.Init();
    }

    /// <summary>
    /// [Death] line: what the bot was doing when it died (2026-09-28 field report: bots stand and shoot until they die).
    /// </summary>
    private void OnOwnDeath(Player player, IPlayer lastAggressor, DamageInfo damage, EBodyPart part)
    {
        try
        {
            if (player != null)
            {
#if SPT5
                NativeEvents.Remove<EFT.OnPlayerDead>(player, "OnPlayerDead", player.remove_OnPlayerDead, OnOwnDeath);
#else
                player.OnPlayerDead -= OnOwnDeath;
#endif
                // Clear any movement input (diamond step / SAIN mover) left from the last frame alive.
                player.Move(Vector2.zero);
                player.EnableSprint(false);
            }
            var decision = Bot.Decision;
            Enemy goal = Bot.GoalEnemy;
            string enemyInfo = goal == null ? "none" : $"{(goal.IsVisible ? "visible" : "notVisible")} {goal.RealDistance:0}m";
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"death.{decision.CurrentCombatDecision}");
            // zzap SimLab: the spectator can't be an enemy (bots can't react to him), so a kill by him says nothing about the
            // bot's behavior (sim 2026-10-10: the only "died while freeze-ambushing" was the spectator sniping a frozen bot).
            if (lastAggressor != null && SAIN.SimLab.SimLab.SpectatorActive && lastAggressor.ProfileId == SAIN.SimLab.SimLab.SpectatorProfileId)
            {
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"death.bySpectator.{decision.CurrentCombatDecision}");
            }
            SAIN.Components.BotControllerSpace.Classes.PlayerOutcomeLearner.OnBotKilled(Bot.ProfileId, lastAggressor?.ProfileId);
            FearModel.OnBotDied(Bot);
            bool teamKill = lastAggressor != null && Bot.Squad?.Members?.ContainsKey(lastAggressor.ProfileId) == true;
            if (teamKill)
            {
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"death.teamKill.{decision.CurrentCombatDecision}");
            }
            float decisionAge = Time.time - decision.ChangeDecisionTime;
            // 23:30 sim Factory Bot5: picked Freeze, one headshot from an unseen enemy 0.5s later. No exit condition can act that
            // fast, so the analyzer's "died while freeze-ambushing" leaves these out (death.freezeFresh).
            if (decision.CurrentCombatDecision == ECombatDecision.Freeze && decisionAge < 1.5f)
            {
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count("death.freezeFresh");
            }
            BattleStats.OnBotDied(Bot, lastAggressor, decisionAge, teamKill);
            CorpseCleanup.OnBotDied(player);
            bool sawKiller = goal != null && lastAggressor != null && goal.EnemyProfileId == lastAggressor.ProfileId && goal.Seen;
            SAIN.Components.BotControllerSpace.Classes.PlayerStyleRecorder.OnBotKilled(
                Bot, lastAggressor, part, decision.CurrentCombatDecision.ToString(), sawKiller);
            // 10/14 sim: a bot killed by its own grenade read "by=Dueleus" under its journal name Bot4 - nobody could tell.
            bool selfKill = lastAggressor != null && lastAggressor.ProfileId == Bot.ProfileId;
            if (selfKill && TacticDiagnostics.CountOn) TacticDiagnostics.Count($"death.selfKill.{damage.DamageType}");
            string deathLine = $"[Death] [{Bot.name}] ({Player?.Profile?.Nickname}) [{Bot.Info.Personality}] layer={Bot.ActiveLayer} combat={decision.CurrentCombatDecision} "
                + $"self={decision.CurrentSelfDecision} speed={Player.Velocity.magnitude:0.0} part={part} by={lastAggressor?.Profile?.Nickname} "
                + $"damage={damage.DamageType}{(selfKill ? " SELFKILL" : "")} why={decision.EnemyDecisions?.LastReason}";
            SAIN.SimLab.SimLabSceneMark.NoteDeath(Player, deathLine);
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
                $"[Death] [{Bot.name}] ({Player?.Profile?.Nickname}) [{Bot.Info.Personality}] layer={Bot.ActiveLayer} combat={decision.CurrentCombatDecision} self={decision.CurrentSelfDecision} "
                    + $"squad={decision.CurrentSquadDecision} diamond={TacticDiagnostics.GetDiamond(Bot.ProfileId)} enemy={enemyInfo} "
                    + $"underFire={BotOwner.Memory.IsUnderFire} pose={Player.PoseLevel:0.0} speed={Player.Velocity.magnitude:0.0} "
                    + $"inCover={Bot.Cover.CoverInUse?.BotInThisCover == true} part={part} by={lastAggressor?.Profile?.Nickname} damage={damage.DamageType}{(selfKill ? " SELFKILL" : "")} "
                    + $"why={decision.EnemyDecisions?.LastReason} decisionAge={decisionAge:0.0}s"
                    + (teamKill ? " TEAMKILL" : "")
                    + $" | guns: {WeaponLog.Guns(BotOwner)}"
            );
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[Death] log failed: {ex.Message}");
        }
    }

    public override void Dispose()
    {
        if (Player != null)
        {
#if SPT5
            NativeEvents.Remove<EFT.OnPlayerDead>(Player, "OnPlayerDead", Player.remove_OnPlayerDead, OnOwnDeath);
#else
            Player.OnPlayerDead -= OnOwnDeath;
#endif
        }
        if (_session != null)
        {
            End("disposed");
        }
        base.Dispose();
    }

    // ---------------------------------------------------------------- settings / logging

    /// <summary>
    /// F6 editor: Global Settings > General > Door Tactics (zzap). Read live so edits apply immediately.
    /// </summary>
    private static DoorTacticSettings Settings
    {
        get { return GlobalSettingsClass.Instance.General.DoorTactics; }
    }

    private string Who()
    {
        return $"[DoorTactic] [{Bot.name}] [{Bot.Info.Personality}]";
    }

    private static bool LogOn
    {
        get { return RaidJournal.IsOpen || Settings.DiagnosticLogs; }
    }

    private static void Log(string message)
    {
        if (RaidJournal.IsOpen) RaidJournal.Line(message);
        if (Settings.DiagnosticLogs)
        {
            Logger.LogWarning(message);
        }
    }

    private void LogVerbose(string reason)
    {
        if (!Settings.VerboseLogs)
        {
            return;
        }
        if (reason == "personalityNoTactics" || reason == "disabled" || _nextVerboseLogTime > Time.time)
        {
            return;
        }
        _nextVerboseLogTime = Time.time + VERBOSE_LOG_INTERVAL;
        Logger.LogWarning($"{Who()} not used: {reason}");
    }

    private Session _session;

    // zzap: holding a door with the wall between the gun and the door/room -> step to the first spot where it's in view.
    private PeekSpot _peek;
    private Session _peekSession;

    private bool HoldPeek(Session s)
    {
        var cc = GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (cc == null || !cc.HoldStepToOpenAngle || s.LookTarget == null)
        {
            return false;
        }
        _peek ??= new PeekSpot(Bot, "doorHold");
        if (!ReferenceEquals(_peekSession, s))
        {
            _peekSession = s;
            _peek.Reset();
        }
        return _peek.Tick(s.LookTarget.Value, s.Center, cc.HoldStepToOpenAngleMax, 0.8f);
    }
    private float _nextAllowedTime;
    private bool _cooldownFromRoll;
    private int _rollFailedDoor = -1;
    private float _nextVerboseLogTime;
    private readonly Dictionary<int, float> _doorCooldowns = new();
}
