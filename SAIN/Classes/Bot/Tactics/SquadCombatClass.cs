using SAIN.Preset.Shared.Models.Enums;
using SAIN.Helpers;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap fork: squad engagement framework for a live firefight (ECombatDecision.SquadTactic, SAIN combat
/// layer, so ORBIT is unaffected). Vanilla SAIN's squad layer only acts after the bot hasn't seen its
/// enemy for 10s+, so mid-fight each squad bot fights alone. This runs for squadmates who know the enemy
/// but can't see it right now:
///   Crossfire - a teammate is shooting at the enemy: take a different angle on it (spread out).
///   CoverMate - a teammate nearby is reloading/healing: stand next to them and hold their enemy's angle.
///   Trade     - a teammate just went down: aggressive personalities push that enemy's position,
///               cautious ones take an angle on it.
/// As soon as the enemy is visible SAIN's normal StandAndShoot takes over and the behaviour ends.
/// F6: General > Squad Combat (zzap). Logs: [SquadCombat] + [Tactics] SUMMARY keys squad.*.
/// </summary>
public class SquadCombatClass : BotComponentClassBase
{
    public enum EMode
    {
        None,
        Crossfire,
        CoverMate,
        TradePush,
        TradeAngle,
        ManeuverFire,
        ManeuverFlank,
        ManeuverRear,
    }

    private const float DECISION_THROTTLE = 0.5f;
    private const float COOLDOWN_AFTER_END = 4f;
    private const float CROSSFIRE_HOLD_MAX = 20f;
    private const float COVER_HOLD_MAX = 12f;
    private const float TRADE_PUSH_MAX = 15f;
    private const float MAX_PATH_LENGTH = 35f;
    private const float ARRIVE_DIST = 0.8f;
    private const float MOVE_TIMEOUT = 12f;

    public SquadCombatClass(BotComponent bot)
        : base(bot)
    {
        CanEverTick = false;
    }

    public bool Active
    {
        get { return _session != null; }
    }

    public EMode Mode
    {
        get { return _session?.Mode ?? EMode.None; }
    }

    public Vector3? LookTarget
    {
        get { return _session?.Look; }
    }

    /// <summary>zzap (2026-11-04): squad combat on for this bot - its bot type's switch, else the ZZAP tab's.</summary>
    private bool TacticsOn => SAINZzapBotSettings.Allows(Bot.Info.Zzap?.SquadCombat ?? EZzapToggle.Global, Settings.Enabled);

    private static SquadCombatSettings Settings
    {
        get { return GlobalSettingsClass.Instance.General.SquadCombat; }
    }

    // zzap (SAIN rc3 54c05ae2): a 35 m walk can take longer than 12 s. More time only while the bot still gets closer, 20 s at most.
    private struct ApproachProgress
    {
        private float _best;
        private float _lastGain;

        public bool Expired(float elapsed, float remaining, bool mayExtend)
        {
            if (_best == 0f)
            {
                _best = remaining;
            }
            else if (remaining <= _best - 0.75f)
            {
                _best = remaining;
                _lastGain = elapsed;
            }
            return elapsed > MOVE_TIMEOUT && (!mayExtend || elapsed - _lastGain > 2f || elapsed > 20f);
        }
    }

    private sealed class Session
    {
        public EMode Mode;
        public string EnemyId;
        public Enemy Enemy;
        public Vector3 Target;
        public Vector3 Look;
        public BotComponent Mate;
        public Vector3 MateStartPos;
        public bool Arrived;
        /// <summary>zzap: counted once that the flat test alone would have called this arrived (COMET S02 3D arrival).</summary>
        public bool OtherFloorCounted;
        public ApproachProgress Approach;
        public float StartTime;
        public float ArriveTime;
        public float NextMoveOrder;
        public float HoldPose = 0.8f;
        public bool BackDoor;
        public Vector3 Doorway;
        public Vector3 HoldSpot;
        public bool Pushing;
        public bool Extended;
    }

    private Session _session;
    private float _nextDecisionTime;
    private float _cooldownUntil;

    // ---------------------------------------------------------------- decision

    /// <summary>
    /// Called from EnemyDecisionClass after the door tactic check. True while a behaviour runs or one just started.
    /// </summary>
    public bool ShallUse(Enemy enemy, out string reason)
    {
        if (_session != null)
        {
            if (enemy == null || enemy.EnemyProfileId != _session.EnemyId)
            {
                End("goalEnemyChanged");
                reason = "goalEnemyChanged";
                return false;
            }
            reason = $"active:{_session.Mode}";
            return true;
        }

        float time = Time.time;
        if (_nextDecisionTime > time)
        {
            reason = "throttled";
            return false;
        }
        _nextDecisionTime = time + DECISION_THROTTLE;
        TrackTeammates(time);

        if (!TacticsOn || _cooldownUntil > time)
        {
            reason = "disabledOrCooldown";
            return false;
        }
        if (FarFight.SkipStart(Bot, enemy, "squad"))
        {
            reason = "farFromPlayers";
            return false;
        }
        if (!Bot.Squad.BotInGroup || Bot.Squad.Members == null || Bot.Squad.Members.Count <= 1)
        {
            reason = "solo";
            return false;
        }
        if (Bot.DoorTactic.Active)
        {
            reason = "doorTacticActive";
            return false;
        }
        if (enemy == null || enemy.IsVisible || BotOwner.Memory.IsUnderFire)
        {
            reason = "visibleOrUnderFire";
            return false;
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        if (known == null || enemy.TimeSinceLastKnownUpdated > 20f)
        {
            reason = "enemyInfoStale";
            return false;
        }
        if (Flat(known.Value - Bot.Position).magnitude > Settings.MaxEnemyDistance)
        {
            reason = "enemyTooFar";
            return false;
        }

        reason = "noSquadBehaviour";
        if (Settings.Trade && TryStartTrade(enemy, known.Value, out reason))
        {
            return true;
        }
        if (Settings.Maneuver && TryManeuver(enemy, known.Value, out reason))
        {
            return true;
        }
        if (Settings.CoverTeammate && TryStartCover(enemy, out reason))
        {
            return true;
        }
        if (Settings.Crossfire && TryStartCrossfire(enemy, known.Value, out reason))
        {
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- teammate tracking (for trades)

    private readonly Dictionary<string, string> _mateEnemy = new();
    private readonly Dictionary<string, string> _mateNames = new();
    private string _downedMateEnemyId;
    private string _downedMateName;
    private float _downedTime = -1000f;

    private float _nextTrackTime;

    private void TrackTeammates(float time)
    {
        if (time < _nextTrackTime)
        {
            return;
        }
        _nextTrackTime = time + 0.5f;
        var members = Bot.Squad.Members;
        if (members == null)
        {
            return;
        }
        _stillHere.Clear();
        _killers.Clear();
        foreach (var member in members.Values)
        {
            if (member == null || Il2.Same(member, Bot))
            {
                continue;
            }
            if (member.IsDead)
            {
                // zzap: who actually killed him (his last aggressor), not just who he was aiming at - he is often shot by
                // someone else (8 sims: 8-14 teammates down per raid, 0-2 trades).
                string killer = KillerOf(member.Player);
                if (!string.IsNullOrEmpty(killer))
                {
                    _killers[member.ProfileId] = killer;
                }
                continue;
            }
            _stillHere.Add(member.ProfileId);
            _mateEnemy[member.ProfileId] = member.GoalEnemy?.EnemyProfileId;
            _mateNames[member.ProfileId] = member.name;
        }
        _gone.Clear();
        foreach (var id in _mateEnemy.Keys)
        {
            if (!_stillHere.Contains(id))
            {
                _gone.Add(id);
            }
        }
        foreach (var id in _gone)
        {
            string enemyId = _mateEnemy[id];
            _mateNames.TryGetValue(id, out string name);
            _mateEnemy.Remove(id);
            _mateNames.Remove(id);
            _killers.TryGetValue(id, out string killerId);
            _downedTime = time;
            _downedMateEnemyId = killerId ?? enemyId;
            _downedMateAimedAt = enemyId;
            _downedMateName = name;
            TacticDiagnostics.Count("squad.teammateDown");
            if (LogOn) Log($"{Who()} teammate {name} went down (killed by {killerId ?? "?"}, was fighting {enemyId ?? "nobody"})");
        }
    }

    private readonly Dictionary<string, string> _killers = new();
    private string _downedMateAimedAt;

    // Player.LastAggressor is protected - read it through a cached field ref; give up quietly if it ever changes.
#if !SPT5
    private static AccessTools.FieldRef<Player, IPlayer> _lastAggressorRef;
#endif
    private static bool _lastAggressorFailed;

    private static string KillerOf(Player player)
    {
        if (player == null || _lastAggressorFailed)
        {
            return null;
        }
        try
        {
#if SPT5
            return player.LastAggressor?.ProfileId;
#else
            _lastAggressorRef ??= AccessTools.FieldRefAccess<Player, IPlayer>("LastAggressor");
            return _lastAggressorRef(player)?.ProfileId;
#endif
        }
        catch (System.Exception ex)
        {
            _lastAggressorFailed = true;
            Logger.LogWarning($"[SAIN zzap] squad trades: can't read Player.LastAggressor ({ex.Message}) - trading the teammate's own target instead");
            return null;
        }
    }

    /// <summary>
    /// zzap: checked by the hidden-enemy decision before anything else - a teammate just went down to this enemy -> trade
    /// now. Before, the trade was only looked at deep in the decision chain (flank stance / nothing else runnable) and
    /// teammate deaths were only noticed then.
    /// </summary>
    public bool ShallTrade(Enemy enemy, out string reason)
    {
        reason = string.Empty;
        if (_session != null || !TacticsOn || !Settings.Trade)
        {
            return false;
        }
        if (!Bot.Squad.BotInGroup || Bot.Squad.Members == null || Bot.Squad.Members.Count <= 1)
        {
            return false;
        }
        float time = Time.time;
        TrackTeammates(time);
        if (time - _downedTime > Settings.TradeWindow || _downedMateEnemyId == null || _cooldownUntil > time || Bot.DoorTactic.Active)
        {
            return false;
        }
        // after TrackTeammates: a bot that comes near a player later must not take an old death for a fresh one
        if (FarFight.SkipStart(Bot, enemy, "trade"))
        {
            return false;
        }
        if (enemy == null || enemy.IsVisible || BotOwner.Memory.IsUnderFire)
        {
            return false;
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        if (known == null || enemy.TimeSinceLastKnownUpdated > 20f || Flat(known.Value - Bot.Position).magnitude > Settings.MaxEnemyDistance)
        {
            return false;
        }
        return TryStartTrade(enemy, known.Value, out reason);
    }

    private readonly HashSet<string> _stillHere = new();
    private readonly List<string> _gone = new();

    private bool TryStartTrade(Enemy enemy, Vector3 known, out string reason)
    {
        reason = string.Empty;
        if (Time.time - _downedTime > Settings.TradeWindow || _downedMateEnemyId == null)
        {
            return false;
        }
        if (_downedMateEnemyId != enemy.EnemyProfileId && _downedMateAimedAt != enemy.EnemyProfileId)
        {
            reason = "tradeOtherEnemy";
            return false;
        }
        _downedMateEnemyId = null;
        _downedMateAimedAt = null;
        bool aggressive = Bot.Info.PersonalitySettings.Rush.CanRushEnemyReloadHeal;
        if (aggressive)
        {
            if (!Bot.Mover.CanGoToPoint(known, out _, false))
            {
                reason = "tradeNoPath";
                return false;
            }
            Start(EMode.TradePush, enemy, known, known + Vector3.up * 1.3f, null, $"trade for {_downedMateName}: pushing the killer's position");
            reason = "tradePush";
            return true;
        }
        if (FindAnglePoint(enemy, known, Bot.Position, out Vector3 point, out string why))
        {
            Start(EMode.TradeAngle, enemy, point, known + Vector3.up * 1.3f, null, $"trade for {_downedMateName}: taking an angle on the killer");
            reason = "tradeAngle";
            return true;
        }
        // No better angle: hold the killer's spot from right here (gun on it, peek-spot step if a wall is in the way)
        // instead of dropping the trade.
        Start(EMode.TradeAngle, enemy, Bot.Position, known + Vector3.up * 1.3f, null, $"trade for {_downedMateName}: holding the killer's spot from here ({why})");
        reason = "tradeHoldHere";
        return true;
    }

    // ---------------------------------------------------------------- cover a reloading / healing teammate

    /// <summary>Teammate profile id -> profile id of the bot covering them (one coverer per teammate).</summary>
    private static readonly Dictionary<string, string> _coverClaims = new();

    private bool TryStartCover(Enemy enemy, out string reason)
    {
        reason = string.Empty;
        foreach (var member in Bot.Squad.Members.Values)
        {
            if (member == null || Il2.Same(member, Bot) || member.IsDead)
            {
                continue;
            }
            if (!MateBusy(member, out string busy))
            {
                continue;
            }
            if (Flat(member.Position - Bot.Position).magnitude > Settings.CoverMaxDistance)
            {
                continue;
            }
            if (_coverClaims.TryGetValue(member.ProfileId, out string coverer) && coverer != Bot.ProfileId)
            {
                continue;
            }
            Enemy theirs = member.GoalEnemy ?? enemy;
            Vector3? theirKnown = theirs.KnownPlaces.LastKnownPosition;
            if (theirKnown == null)
            {
                continue;
            }
            // Beside the teammate, offset sideways relative to their enemy, so both guns face it.
            Vector3 toEnemy = Flat(theirKnown.Value - member.Position).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, toEnemy);
            Vector3 spot = member.Position + side * 1.6f;
            if (!SampleNav(spot, out Vector3 point))
            {
                spot = member.Position - side * 1.6f;
                if (!SampleNav(spot, out point))
                {
                    continue;
                }
            }
            if (!Bot.Mover.CanGoToPoint(point, out _, true))
            {
                continue;
            }
            _coverClaims[member.ProfileId] = Bot.ProfileId;
            Start(EMode.CoverMate, enemy, point, theirKnown.Value + Vector3.up * 1.3f, member, $"covering {member.name} ({busy})");
            _session.MateStartPos = member.Position;
            reason = "coverMate";
            return true;
        }
        return false;
    }

    private static bool MateBusy(BotComponent mate, out string what)
    {
        what = string.Empty;
        var owner = mate.BotOwner;
        if (owner?.WeaponManager?.Reload?.Reloading == true)
        {
            what = "reloading";
            return true;
        }
        if (owner?.Medecine?.Using == true)
        {
            what = "healing";
            return true;
        }
        ESelfActionType self = mate.Decision.CurrentSelfDecision;
        if (self == ESelfActionType.Surgery || self == ESelfActionType.FirstAid || self == ESelfActionType.Reload)
        {
            what = self.ToString();
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- crossfire

    private static readonly List<(Vector3 point, float until)> _claimedPoints = new();
    private static readonly List<Vector3> _candidates = new();
    private static readonly float[] RING_SCALES = { 1f, 0.7f, 0.45f };
    private static readonly float[] SIDESTEPS = { 3f, 6f, 9f, 12f };

    private bool TryStartCrossfire(Enemy enemy, Vector3 known, out string reason)
    {
        reason = string.Empty;
        BotComponent engaging = null;
        foreach (var member in Bot.Squad.Members.Values)
        {
            if (member == null || Il2.Same(member, Bot) || member.IsDead)
            {
                continue;
            }
            Enemy theirs = member.GoalEnemy;
            if (theirs != null && theirs.EnemyProfileId == enemy.EnemyProfileId && theirs.IsVisible)
            {
                engaging = member;
                break;
            }
        }
        if (engaging == null)
        {
            reason = "noTeammateEngaging";
            return false;
        }
        Vector3 enemyPos = engaging.GoalEnemy.EnemyPosition;
        // zzap 2026-09-29: 17 of the crossfire attempts in one Factory raid found no spot (noLineOfSight) - the ring of points
        // 10-40m around the enemy lands behind walls indoors. Indoors: first hold the room's OTHER entrance (one mate fights
        // at the front door, this one blocks the back), then short-range angles incl. crouch height and "one step out" spots.
        bool indoor = Bot.Player.Environment == EnvironmentType.Indoor || engaging.GoalEnemy.EnemyPlayer?.Environment == EnvironmentType.Indoor;
        if (indoor && Settings.CrossfireBackDoor && FindOtherEntrance(enemyPos, engaging, out Vector3 hold, out Vector3 doorway, out float doorDist))
        {
            Start(EMode.Crossfire, enemy, hold, doorway + Vector3.up * 1.2f, engaging, $"crossfire with {engaging.name}: holding the other entrance {doorDist:0.0}m from the enemy");
            _session.BackDoor = true;
            _session.Doorway = doorway;
            _session.HoldSpot = hold;
            TacticDiagnostics.Count("squad.crossfire.backDoor");
            reason = "crossfireBackDoor";
            return true;
        }
        if (!FindAnglePoint(enemy, enemyPos, engaging.Position, out Vector3 point, out string why, indoor, out float pose))
        {
            reason = $"noCrossfirePoint({why})";
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.crossfire.noPoint.{(indoor ? "indoor" : "outdoor")}.{why}");
            return false;
        }
        Start(EMode.Crossfire, enemy, point, enemyPos + Vector3.up * 1.3f, engaging, $"crossfire with {engaging.name} ({(indoor ? "indoor" : "outdoor")}, pose {pose:0.0})");
        _session.HoldPose = pose;
        reason = "crossfire";
        return true;
    }

    /// <summary>
    /// A reachable spot at roughly our current range from the enemy, rotated away from the reference
    /// position (the engaging teammate, or ourselves for a trade), clear line of sight to the enemy,
    /// and not bunched up with any teammate or another bot's chosen spot.
    /// </summary>
    private bool FindAnglePoint(Enemy enemy, Vector3 enemyPos, Vector3 reference, out Vector3 result, out string why)
    {
        return FindAnglePoint(enemy, enemyPos, reference, out result, out why, false, out _);
    }

    private bool FindAnglePoint(Enemy enemy, Vector3 enemyPos, Vector3 reference, out Vector3 result, out string why, bool indoor, out float pose)
    {
        result = default;
        why = "none";
        pose = 0.8f;
        float bestPose = 0.8f;
        Vector3 fromEnemy = Flat(reference - enemyPos);
        if (fromEnemy.sqrMagnitude < 1f)
        {
            fromEnemy = Flat(Bot.Position - enemyPos);
        }
        float range = Mathf.Clamp(Flat(Bot.Position - enemyPos).magnitude, 10f, 40f);
        float baseAngle = Mathf.Atan2(fromEnemy.z, fromEnemy.x) * Mathf.Rad2Deg;
        float minAngle = indoor ? Mathf.Min(Settings.CrossfireMinAngle, Settings.CrossfireIndoorMinAngle) : Settings.CrossfireMinAngle;
        float bestPath = float.MaxValue;
        int tested = 0;
        int noLos = 0;
        int tooClose = 0;
        CleanClaims();

        // Candidates: (1) rotated around the enemy at three ranges, (2) sidesteps from where we stand.
        // A single ring at our own range mostly landed inside buildings/walls in the first test (Customs dorms).
        _candidates.Clear();
        foreach (float radius in RingRadii(range, indoor))
        {
            for (float offset = minAngle; offset <= 120f; offset += 15f)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float angle = (baseAngle + offset * sign) * Mathf.Deg2Rad;
                    _candidates.Add(enemyPos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius);
                }
            }
        }
        Vector3 toEnemyFromBot = Flat(enemyPos - Bot.Position);
        if (toEnemyFromBot.sqrMagnitude > 1f)
        {
            Vector3 lateral = Vector3.Cross(Vector3.up, toEnemyFromBot.normalized);
            foreach (float step in SIDESTEPS)
            {
                _candidates.Add(Bot.Position + lateral * step);
                _candidates.Add(Bot.Position - lateral * step);
            }
        }

        Vector3 refDir = fromEnemy.normalized;
        foreach (Vector3 raw in _candidates)
        {
            if (!SampleNav(raw, out Vector3 point))
            {
                continue;
            }
            Vector3 candDir = Flat(point - enemyPos);
            if (candDir.magnitude < 5f || Vector3.Angle(candDir, refDir) < minAngle)
            {
                continue;
            }
            tested++;
            if (TooCloseToTeammates(point))
            {
                tooClose++;
                continue;
            }
            if (!SightFrom(point, enemyPos, out float candPose))
            {
                noLos++;
                continue;
            }
            if (!Bot.Mover.CanGoToPoint(point, out NavMeshPath path, true))
            {
                continue;
            }
            float length = PathLength(path);
            if (length > MAX_PATH_LENGTH || length >= bestPath)
            {
                continue;
            }
            bestPath = length;
            result = point;
            bestPose = candPose;
        }
        if (bestPath < float.MaxValue)
        {
            pose = bestPose;
            _claimedPoints.Add((result, Time.time + CROSSFIRE_HOLD_MAX));
            return true;
        }
        why = tested == 0 ? "noNavmesh" : tooClose == tested ? "bunched" : noLos > 0 ? "noLineOfSight" : "noPath";
        return false;
    }

    private static IEnumerable<float> RingRadii(float range, bool indoor)
    {
        if (indoor)
        {
            yield return 4f;
            yield return 6f;
            yield return 8f;
            yield return Mathf.Clamp(range * 0.7f, 8f, 14f);
            yield break;
        }
        foreach (float scale in RING_SCALES)
        {
            yield return Mathf.Max(range * scale, 8f);
        }
    }

    /// <summary>
    /// Can the enemy be engaged from here: standing (pose 1), crouched (0.55), or by stepping 1m out sideways from the
    /// spot (hold behind the corner, pose 0.8). Enemy chest height.
    /// </summary>
    private static bool SightFrom(Vector3 point, Vector3 enemyPos, out float pose)
    {
        int mask = LayersMaskController.HighPolyWithTerrainMask;
        Vector3 target = enemyPos + Vector3.up * 1.3f;
        pose = 1f;
        if (!Physics.Linecast(point + Vector3.up * 1.5f, target, mask))
        {
            return true;
        }
        pose = 0.55f;
        if (!Physics.Linecast(point + Vector3.up * 0.95f, target, mask))
        {
            return true;
        }
        Vector3 toEnemy = Flat(enemyPos - point);
        if (toEnemy.sqrMagnitude > 0.01f)
        {
            Vector3 lateral = Vector3.Cross(Vector3.up, toEnemy.normalized);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 step = point + lateral * sign;
                if (NavMesh.SamplePosition(step, out NavMeshHit hit, 0.4f, -1) && !Physics.Linecast(hit.position + Vector3.up * 1.5f, target, mask))
                {
                    pose = 0.8f;
                    TacticDiagnostics.Count("squad.crossfire.stepOutAngle");
                    return true;
                }
            }
        }
        return false;
    }

    private readonly NavMeshPath _entryPath = new();

    /// <summary>
    /// Indoors: a spot watching a second way into the enemy's room. The teammate's route ends through one doorway (the last
    /// path corner before the enemy); try points around the enemy whose own route in ends through a doorway 3m+ away from
    /// that one, and hold 2.5m back from that doorway, watching it. Limited to 24 path calculations.
    /// </summary>
    private bool FindOtherEntrance(Vector3 enemyPos, BotComponent mate, out Vector3 hold, out Vector3 doorway, out float doorDist)
    {
        hold = default;
        doorway = default;
        doorDist = 0f;
        if (!SampleNav(enemyPos, out Vector3 enemyNav) || !SampleNav(mate.Position, out Vector3 mateNav))
        {
            return false;
        }
        if (!NavMesh.CalculatePath(mateNav, enemyNav, -1, _entryPath) || _entryPath.corners.Length < 3)
        {
            TacticDiagnostics.Count("squad.crossfire.backDoor.mateDirect");
            return false;
        }
        Vector3 entryA = _entryPath.corners[_entryPath.corners.Length - 2];
        CleanClaims();
        float best = float.MaxValue;
        int calcs = 0;
        foreach (float radius in _entranceRadii)
        {
            for (int i = 0; i < 12 && calcs < 24; i++)
            {
                float angle = i * 30f * Mathf.Deg2Rad;
                Vector3 raw = enemyPos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                if (!NavMesh.SamplePosition(raw, out NavMeshHit hit, 1f, -1))
                {
                    continue;
                }
                Vector3 cand = hit.position;
                if (Flat(cand - entryA).magnitude < 4f || Flat(cand - mate.Position).magnitude < 4f)
                {
                    continue;
                }
                calcs++;
                if (!NavMesh.CalculatePath(cand, enemyNav, -1, _entryPath) || _entryPath.status != NavMeshPathStatus.PathComplete)
                {
                    continue;
                }
                var corners = _entryPath.corners;
                if (corners.Length < 3 || PathLength(_entryPath) > 15f)
                {
                    continue;
                }
                Vector3 entryB = corners[corners.Length - 2];
                if (Flat(entryB - entryA).magnitude < 3f)
                {
                    continue;
                }
                Vector3 back = Flat(corners[corners.Length - 3] - entryB);
                float backLen = Mathf.Min(2.5f, back.magnitude);
                if (backLen < 0.8f || !SampleNav(entryB + back.normalized * backLen, out Vector3 spot))
                {
                    continue;
                }
                if (Physics.Linecast(spot + Vector3.up * 1.5f, entryB + Vector3.up * 1.2f, LayersMaskController.HighPolyWithTerrainMask))
                {
                    continue;
                }
                if (TooCloseToTeammates(spot) || !Bot.Mover.CanGoToPoint(spot, out NavMeshPath path, true))
                {
                    continue;
                }
                float length = PathLength(path);
                if (length > MAX_PATH_LENGTH || length >= best)
                {
                    continue;
                }
                best = length;
                hold = spot;
                doorway = entryB;
                doorDist = Flat(entryB - enemyPos).magnitude;
            }
        }
        if (best < float.MaxValue)
        {
            _claimedPoints.Add((hold, Time.time + CROSSFIRE_HOLD_MAX));
            return true;
        }
        TacticDiagnostics.Count("squad.crossfire.backDoor.none");
        return false;
    }

    private static readonly float[] _entranceRadii = { 5f, 8f, 11f };

    /// <summary>
    /// The back door was held for the hold time and the enemy never came out: push in through it (pincer with the mate at
    /// the front) - GigaChad/Chad/Wreckless always, Normal 60%, others once hold 15s longer, then leave. Only while the
    /// enemy is still believed inside (known within 12m of the doorway, info under 15s old). Returns false when the
    /// session ended.
    /// </summary>
    private bool BackDoorTimeUp(Session s, float time)
    {
        Vector3? known = s.Enemy.KnownPlaces.LastKnownPosition;
        bool stillInside = known != null && s.Enemy.TimeSinceLastKnownUpdated < 15f && Flat(known.Value - s.Doorway).magnitude < 12f;
        if (!stillInside)
        {
            End("backDoorHoldTimeout(enemyNotThereAnymore)");
            return false;
        }
        float chance = Bot.Info.Personality switch
        {
            EPersonality.GigaChad or EPersonality.Chad or EPersonality.Wreckless => 100f,
            EPersonality.Normal => 60f,
            _ => 0f,
        };
        if (Settings.CrossfireBackDoorPush && Random.value * 100f < chance && Bot.Memory.Health.HealthStatus != ETagStatus.BadlyInjured
            && Bot.Memory.Health.HealthStatus != ETagStatus.Dying && SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass.CalcAmmoRatio(BotOwner, out _) >= 0.5f)
        {
            // 2.5m through the doorway, toward where he was last known, then SAIN's own fight takes over when he shows.
            Vector3 inward = Flat(s.Doorway - s.HoldSpot);
            Vector3 raw = s.Doorway + (inward.sqrMagnitude > 0.01f ? inward.normalized : Flat(known.Value - s.Doorway).normalized) * 2.5f;
            if (SampleNav(raw, out Vector3 inside) && Bot.Mover.CanGoToPoint(inside, out _, true))
            {
                s.Pushing = true;
                s.Target = inside;
                s.Look = known.Value + Vector3.up * 1.3f;
                s.Arrived = false;
                s.OtherFloorCounted = false;
                s.StartTime = time;
                s.NextMoveOrder = 0f;
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.crossfire.backDoor.push.{Bot.Info.Personality}");
                if (LogOn) Log($"{Who()} enemy never came out the back door ({Settings.CrossfireBackDoorHoldTime:0}s) -> PUSH IN through it (mate {s.Mate?.name} at the front)");
                return true;
            }
        }
        // Hold on only with a fresh sign he's really in there (heard / seen in the last 8s) - otherwise it's just camping a
        // door (user: "bots camping for no reason"; it also keeps the Combat layer on and ORBIT waiting).
        if (!s.Extended && s.Enemy.TimeSinceLastKnownUpdated < 8f)
        {
            s.Extended = true;
            s.ArriveTime = time - Settings.CrossfireBackDoorHoldTime + 15f;
            TacticDiagnostics.Count("squad.crossfire.backDoor.extend");
            if (LogOn) Log($"{Who()} enemy still inside, not pushing -> hold the back door 15s longer");
            return true;
        }
        End("backDoorHoldTimeout");
        return false;
    }

    private bool TooCloseToTeammates(Vector3 point)
    {
        // zzap stage 2: against a grenade-heavy player keep more room between squadmates.
        float min = Settings.MinSpacing + SAIN.Components.BotControllerSpace.Classes.PlayerAdaptation.SpacingBonus(Bot, Bot.GoalEnemy);
        foreach (var member in Bot.Squad.Members.Values)
        {
            if (member == null || Il2.Same(member, Bot) || member.IsDead)
            {
                continue;
            }
            if (Flat(member.Position - point).magnitude < min)
            {
                return true;
            }
        }
        foreach (var claim in _claimedPoints)
        {
            if (Flat(claim.point - point).magnitude < min)
            {
                return true;
            }
        }
        return false;
    }

    private static void CleanClaims()
    {
        _claimedPoints.RemoveAll(x => x.until < Time.time);
    }

    // ---------------------------------------------------------------- execution

    private void Start(EMode mode, Enemy enemy, Vector3 target, Vector3 look, BotComponent mate, string why)
    {
        _session = new Session
        {
            Mode = mode,
            EnemyId = enemy.EnemyProfileId,
            Enemy = enemy,
            Target = target,
            Look = look,
            Mate = mate,
            StartTime = Time.time,
        };
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.start.{mode}");
        if (LogOn) Log($"{Who()} START {mode}: {why} (move {Flat(target - Bot.Position).magnitude:0.0}m)");
    }

    public void Tick()
    {
        Session s = _session;
        if (s == null)
        {
            return;
        }
        float time = Time.time;
        float elapsed = time - s.StartTime;

        // The base of fire and the rear guard hold their ground under fire (they are the ones drawing it); everyone else
        // drops the squad behaviour and fights.
        if (BotOwner.Memory.IsUnderFire && s.Mode != EMode.TradePush && s.Mode != EMode.ManeuverFire && s.Mode != EMode.ManeuverRear)
        {
            End("underFire");
            return;
        }
        if (IsManeuver(s.Mode) && !TickManeuver(s, time))
        {
            return;
        }

        switch (s.Mode)
        {
            case EMode.CoverMate:
                if (s.Mate == null || s.Mate.IsDead)
                {
                    End("mateGone");
                    return;
                }
                if (!MateBusy(s.Mate, out _) && (s.Arrived || elapsed > 3f))
                {
                    End("mateDone");
                    return;
                }
                if (elapsed > COVER_HOLD_MAX)
                {
                    End("coverTimeout");
                    return;
                }
                // 15:34 sim (bunched): the spot was fixed 1.6 m beside where the mate stood at the start; the mate moved off
                // and the coverer ended up on top of it. Mate moved 1.5 m+ or we're within 1 m of it -> end (re-picked next tick).
                if ((s.Mate.Position - s.MateStartPos).sqrMagnitude > 1.5f * 1.5f || (s.Mate.Position - Bot.Position).sqrMagnitude < 1f)
                {
                    End("mateMoved");
                    return;
                }
                break;

            case EMode.Crossfire:
            case EMode.TradeAngle:
                if (s.BackDoor)
                {
                    if (s.Pushing && s.Arrived)
                    {
                        End("backDoorPushedIn");
                        return;
                    }
                    if (!s.Pushing && s.Arrived && time - s.ArriveTime > Settings.CrossfireBackDoorHoldTime && !BackDoorTimeUp(s, time))
                    {
                        return;
                    }
                }
                else if (s.Arrived && time - s.ArriveTime > CROSSFIRE_HOLD_MAX)
                {
                    End("holdTimeout");
                    return;
                }
                if (s.Enemy.TimeSinceLastKnownUpdated > 25f)
                {
                    End("enemyInfoStale");
                    return;
                }
                break;

            case EMode.TradePush:
                if (elapsed > TRADE_PUSH_MAX)
                {
                    End("pushTimeout");
                    return;
                }
                break;
        }

        if (!s.Arrived)
        {
            // zzap (2026-11-29, from COMET by Chazut, MIT - S02 inward leg): arriving was a flat-distance test, so a bot standing
            // right above or below the spot (stairs, the floor over the room) counted as there and stopped on the wrong floor.
            // Pushing in through the back door: 3D distance (COMET); the other moves: flat, but not with a floor between (2 m+).
            float flat = Flat(s.Target - Bot.Position).magnitude;
            bool there = s.Pushing
                ? (s.Target - Bot.Position).magnitude < ARRIVE_DIST
                : flat < ARRIVE_DIST && Mathf.Abs(s.Target.y - Bot.Position.y) < 2f;
            if (flat < ARRIVE_DIST && !there && !s.OtherFloorCounted)
            {
                s.OtherFloorCounted = true;
                TacticDiagnostics.Count($"squad.arrive.otherFloor.{s.Mode}{(s.Pushing ? ".push" : string.Empty)}");
            }
            if (there)
            {
                s.Arrived = true;
                s.ArriveTime = time;
                if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.arrived.{s.Mode}");
                if (LogOn) Log($"{Who()} {s.Mode} in position after {elapsed:0.0}s");
                if (s.Mode == EMode.TradePush)
                {
                    End("reachedKillerPosition");
                    return;
                }
            }
            else if (s.Approach.Expired(elapsed, flat, !s.BackDoor && s.Enemy.TimeSinceLastKnownUpdated <= 20f))
            {
                End("moveTimeout");
                return;
            }
            else if (s.NextMoveOrder < time)
            {
                s.NextMoveOrder = time + 0.75f;
                bool sprint = s.Mode == EMode.TradePush || s.Pushing || Flat(s.Target - Bot.Position).magnitude > 8f;
                bool ok = sprint
                    ? Bot.Mover.RunToPoint(s.Target, s.Mode != EMode.TradePush, ARRIVE_DIST * 0.7f, ESprintUrgency.High)
                    : Bot.Mover.WalkToPoint(s.Target, true, ARRIVE_DIST * 0.7f);
                if (!ok)
                {
                    End("noPath");
                    return;
                }
            }
            return;
        }

        if (!HoldPeek(s))
        {
            Bot.Mover.Stop();
        }
        Bot.Mover.SetTargetPose(_peek != null && ReferenceEquals(_peekSession, s) && _peek.StandToSee ? 1f : s.HoldPose);
    }

    // zzap: holding a squad angle with the wall between the gun and the angle -> step to the first spot where it's in view.
    private SAIN.SAINComponent.Classes.Mover.PeekSpot _peek;
    private Session _peekSession;

    private bool HoldPeek(Session s)
    {
        var cc = GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (cc == null || !cc.HoldStepToOpenAngle || s.Mode == EMode.TradePush)
        {
            return false;
        }
        _peek ??= new SAIN.SAINComponent.Classes.Mover.PeekSpot(Bot, "squadHold");
        if (!ReferenceEquals(_peekSession, s))
        {
            _peekSession = s;
            _peek.Reset();
        }
        return _peek.Tick(s.Look, s.Look, cc.HoldStepToOpenAngleMax, 1.5f);
    }

    public void OnActionStopped()
    {
        if (_session == null)
        {
            return;
        }
        ECombatDecision next = Bot.Decision.CurrentCombatDecision;
        if (next == ECombatDecision.SquadTactic)
        {
            // SAINLayer restarts the current action whenever ANY decision changes (self action like reload,
            // squad decision, enemy). The combat decision is still ours, so the new action keeps this session.
            TacticDiagnostics.Count("squad.actionRestartKept");
            return;
        }
        End(next == ECombatDecision.StandAndShoot ? "enemySpotted(StandAndShoot)" : $"interrupted({next})");
    }

    public void End(string result)
    {
        Session s = _session;
        if (s == null)
        {
            return;
        }
        _session = null;
        _cooldownUntil = Time.time + COOLDOWN_AFTER_END;
        Bot.Mover.SetTargetMoveSpeed(1f);
        Bot.Mover.SetTargetPose(1f);
        if (s.Mode == EMode.CoverMate && s.Mate != null && _coverClaims.TryGetValue(s.Mate.ProfileId, out string coverer) && coverer == Bot.ProfileId)
        {
            _coverClaims.Remove(s.Mate.ProfileId);
        }
        if (s.Mode == EMode.ManeuverFlank)
        {
            OnFlankerEnded(result);
        }
        string key = result.Contains("(") ? result.Substring(0, result.IndexOf('(')) : result;
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.end.{s.Mode}.{key}");
        if (LogOn) Log($"{Who()} END {s.Mode} result={result} after {Time.time - s.StartTime:0.0}s arrived={s.Arrived}");
    }

    public override void Dispose()
    {
        End("disposed");
        base.Dispose();
    }

    // ---------------------------------------------------------------- squad maneuver (suppress + flank)
    // zzap (user 2026-10-12: "while fighting, split the squad - one suppresses, one flanks"): SAIN's own squad layer only
    // acts after the enemy has been out of sight for 10 s, and the zzap squad behaviours above are each bot on its own. Here
    // the squad shares one plan per enemy: 2+ members within 35 m on the same hidden enemy 15-80 m away -> the most
    // aggressive healthy member with ammo flanks to an angle 35 deg+ off, the rest hold and suppress his last known spot,
    // with 3+ the one farthest back watches the rear. Suppressors hold fire while the flanker is near their line. The plan
    // lives on its own (a member's session can end and restart without ending it), lasts 25 s at most, and the squad waits
    // 25 s before another one on that enemy. Plans are keyed by squad id, cleared at raid end (ClearStatic).
    private sealed class ManeuverPlan
    {
        public string Key;
        public string EnemyId;
        public string FlankerId;
        public string FlankerName;
        public string RearId;
        public readonly HashSet<string> Suppressors = new();
        public float StartTime;
        public float Until;
        public bool FlankerArrived;
        public float ConvergeUntil;
        public bool Done;
        public string DoneWhy;
        public BotComponent Flanker;
        public bool FlankerStarted;
    }

    private const float MANEUVER_TIME = 25f;
    private const float MANEUVER_COOLDOWN = 25f;
    private const float MANEUVER_CONVERGE = 5f;
    private const float MANEUVER_SQUAD_RADIUS = 35f;

    private static readonly Dictionary<string, ManeuverPlan> _plans = new();
    private static readonly Dictionary<string, float> _planCooldown = new();
    private static readonly Dictionary<string, (bool ok, float until)> _planRoll = new();
    private static readonly List<BotComponent> _maneuverMembers = new();

    /// <summary>Raid end: shared squad state (plans, cover claims, claimed angle points) must not carry into the next raid.</summary>
    public static void ClearStatic()
    {
        _plans.Clear();
        _planCooldown.Clear();
        _planRoll.Clear();
        _maneuverMembers.Clear();
        _coverClaims.Clear();
        _claimedPoints.Clear();
    }

    private static bool IsManeuver(EMode mode)
    {
        return mode == EMode.ManeuverFire || mode == EMode.ManeuverFlank || mode == EMode.ManeuverRear;
    }

    private string SquadKey
    {
        get { return Bot.Squad.SquadInfo?.Id; }
    }

    private float _nextManeuverCheck;

    /// <summary>
    /// Asked by the hidden-enemy decision before its own stances (EnemyDecisionClass.TryUtility), so a squad plan can start
    /// and every member takes its role even when its own pick would be something else. 0.5 s throttle per bot.
    /// </summary>
    public bool ShallManeuver(Enemy enemy, out string reason)
    {
        reason = string.Empty;
        if (_session != null)
        {
            return false; // a running session is kept by ShallUse
        }
        float time = Time.time;
        if (!TacticsOn || !Settings.Maneuver || time < _nextManeuverCheck || time < _cooldownUntil)
        {
            return false;
        }
        _nextManeuverCheck = time + DECISION_THROTTLE;
        if (FarFight.SkipStart(Bot, enemy, "maneuver"))
        {
            return false;
        }
        if (!Bot.Squad.BotInGroup || Bot.Squad.Members == null || Bot.Squad.Members.Count <= 1 || Bot.DoorTactic.Active)
        {
            return false;
        }
        if (enemy == null || enemy.IsVisible || BotOwner.Memory.IsUnderFire)
        {
            return false;
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        if (known == null)
        {
            return false;
        }
        return TryManeuver(enemy, known.Value, out reason);
    }

    private bool TryManeuver(Enemy enemy, Vector3 known, out string reason)
    {
        reason = string.Empty;
        string squad = SquadKey;
        if (string.IsNullOrEmpty(squad))
        {
            return false;
        }
        float time = Time.time;
        if (_plans.TryGetValue(squad, out ManeuverPlan plan) && (plan.Done || time > plan.Until))
        {
            FinishPlan(plan, plan.Done ? plan.DoneWhy : "timeout");
            plan = null;
        }
        if (plan == null && !AssessManeuver(enemy, known, squad, out plan, out reason))
        {
            return false;
        }
        if (plan.EnemyId != enemy.EnemyProfileId)
        {
            reason = "maneuverOnOtherEnemy";
            return false;
        }
        string me = Bot.ProfileId;
        if (me == plan.FlankerId)
        {
            return StartFlank(plan, enemy, known, out reason);
        }
        if (plan.FlankerArrived)
        {
            reason = "maneuverConverging";
            return false;
        }
        if (me == plan.RearId)
        {
            Vector3 away = Flat(Bot.Position - known);
            Vector3 look = Bot.Position + (away.sqrMagnitude > 0.01f ? away.normalized : -Bot.Transform.LookDirection) * 10f + Vector3.up * 1.3f;
            Start(EMode.ManeuverRear, enemy, Bot.Position, look, null, $"maneuver: rear guard while {plan.FlankerName} flanks");
            _session.Arrived = true;
            _session.ArriveTime = time;
            reason = "maneuverRear";
            return true;
        }
        if (plan.Suppressors.Contains(me))
        {
            Start(EMode.ManeuverFire, enemy, Bot.Position, known + Vector3.up * 1.3f, plan.Flanker, $"maneuver: base of fire while {plan.FlankerName} flanks");
            _session.Arrived = true;
            _session.ArriveTime = time;
            reason = "maneuverFire";
            return true;
        }
        reason = "maneuverNoRole";
        return false;
    }

    private bool AssessManeuver(Enemy enemy, Vector3 known, string squad, out ManeuverPlan plan, out string reason)
    {
        plan = null;
        float time = Time.time;
        string key = squad + ":" + enemy.EnemyProfileId;
        if (_planCooldown.TryGetValue(key, out float cd) && time < cd)
        {
            reason = "maneuverCooldown";
            return false;
        }
        float dist = Flat(known - Bot.Position).magnitude;
        if (dist < 15f || dist > 80f || enemy.TimeSinceLastKnownUpdated > 10f)
        {
            reason = "maneuverRange";
            return false;
        }
        if (SquadStorm.IsStorming(Bot, enemy) || Bot.DoorTactic.Active)
        {
            reason = "maneuverStormOrDoor";
            return false;
        }
        // members close by on the same enemy (profile id - kb 2.46), nobody seeing him right now (that's crossfire's job)
        _maneuverMembers.Clear();
        foreach (var member in Bot.Squad.Members.Values)
        {
            if (member == null || member.IsDead || (member.Position - Bot.Position).sqrMagnitude > MANEUVER_SQUAD_RADIUS * MANEUVER_SQUAD_RADIUS)
            {
                continue;
            }
            Enemy theirs = member.GoalEnemy;
            if (theirs == null || theirs.EnemyProfileId != enemy.EnemyProfileId || member.DoorTactic.Active)
            {
                continue;
            }
            if (theirs.IsVisible)
            {
                reason = "maneuverSomeoneSees";
                return false;
            }
            // zzap (SAIN rc3 54c05ae2): a mate only gets a role it can take on its next decision - by what it knows itself, not by what this
            // bot knows. The plan used to wait 3 s for a flanker who never came.
            if (!WithinContactRange(member, theirs) || member.Suppression.CurrentState >= ESuppressionState.Heavy)
            {
                TacticDiagnostics.Count("squad.maneuver.memberOut");
                continue;
            }
            _maneuverMembers.Add(member);
        }
        if (_maneuverMembers.Count < 2)
        {
            reason = "maneuverTooFew";
            return false;
        }
        if (!_planRoll.TryGetValue(key, out var roll) || time > roll.until)
        {
            roll = (Random.value * 100f < Settings.ManeuverChance, time + 30f);
            _planRoll[key] = roll;
            TacticDiagnostics.Count(roll.ok ? "squad.maneuver.rollOk" : "squad.maneuver.rollFailed");
        }
        if (!roll.ok)
        {
            reason = "maneuverRollFailed";
            return false;
        }
        // flanker: most aggressive personality first, then health, then ammo; Timmy / Rat / Coward / Turtle never flank
        BotComponent flanker = null;
        float best = float.MinValue;
        foreach (var m in _maneuverMembers)
        {
            float score = FlankScore(m);
            if (score > best)
            {
                best = score;
                flanker = m;
            }
        }
        if (flanker == null || best < 0f)
        {
            _planCooldown[key] = time + 10f;
            reason = "maneuverNoFlanker";
            TacticDiagnostics.Count("squad.maneuver.noFlanker");
            return false;
        }
        plan = new ManeuverPlan
        {
            Key = key,
            EnemyId = enemy.EnemyProfileId,
            FlankerId = flanker.ProfileId,
            FlankerName = flanker.name,
            Flanker = flanker,
            StartTime = time,
            Until = time + MANEUVER_TIME,
        };
        BotComponent rear = null;
        if (_maneuverMembers.Count >= 3)
        {
            float far = -1f;
            foreach (var m in _maneuverMembers)
            {
                if (Il2.Same(m, flanker))
                {
                    continue;
                }
                float d = Flat(m.Position - known).sqrMagnitude;
                if (d > far)
                {
                    far = d;
                    rear = m;
                }
            }
        }
        foreach (var m in _maneuverMembers)
        {
            if (Il2.Same(m, flanker) || Il2.Same(m, rear))
            {
                continue;
            }
            if (SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass.CalcAmmoRatio(m.BotOwner, out _) >= 0.33f)
            {
                plan.Suppressors.Add(m.ProfileId);
            }
        }
        if (plan.Suppressors.Count == 0 && rear != null
            && SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass.CalcAmmoRatio(rear.BotOwner, out _) >= 0.33f)
        {
            plan.Suppressors.Add(rear.ProfileId);
            rear = null;
        }
        if (plan.Suppressors.Count == 0)
        {
            _planCooldown[key] = time + 10f;
            reason = "maneuverNoSuppressor";
            TacticDiagnostics.Count("squad.maneuver.noSuppressor");
            plan = null;
            return false;
        }
        plan.RearId = rear?.ProfileId;
        _plans[squad] = plan;
        reason = "maneuverStart";
        TacticDiagnostics.Count("squad.maneuver.start");
        if (LogOn) Log($"[Maneuver] [{Bot.name}]'s squad vs {enemy.EnemyPlayer?.Profile?.Nickname} ({dist:0}m): flank {flanker.name} [{flanker.Info.Personality}], "
            + $"fire {plan.Suppressors.Count}, rear {(rear != null ? rear.name : "-")}");
        return true;
    }

    private static bool WithinContactRange(BotComponent member, Enemy enemy) =>
        enemy.KnownPlaces.LastKnownPosition is Vector3 known
        && enemy.TimeSinceLastKnownUpdated <= 20f
        && Flat(known - member.Position).sqrMagnitude <= Settings.MaxEnemyDistance * Settings.MaxEnemyDistance;

    private static float FlankScore(BotComponent m)
    {
        // the base of fire and the rear guard may hold under fire, a flanker would give up at once
        if (m.BotOwner.Memory.IsUnderFire)
        {
            return -10f;
        }
        float rank = m.Info.Personality switch
        {
            EPersonality.GigaChad or EPersonality.Chad or EPersonality.Wreckless => 2f,
            EPersonality.Normal => 1f,
            _ => -10f,
        };
        var health = m.Memory.Health.HealthStatus;
        if (health == ETagStatus.BadlyInjured || health == ETagStatus.Dying)
        {
            return -10f;
        }
        float ammo = SAIN.SAINComponent.Classes.WeaponFunction.SAINBotSuppressClass.CalcAmmoRatio(m.BotOwner, out _);
        if (ammo < 0.5f || m.Decision.CurrentSelfDecision != ESelfActionType.None)
        {
            return -10f;
        }
        return rank + (health == ETagStatus.Healthy ? 0.5f : 0f) + ammo * 0.3f;
    }

    private bool StartFlank(ManeuverPlan plan, Enemy enemy, Vector3 known, out string reason)
    {
        // angle off the base of fire: reference = the suppressors' middle (else our own spot)
        Vector3 reference = Bot.Position;
        int n = 0;
        Vector3 sum = Vector3.zero;
        foreach (var member in Bot.Squad.Members.Values)
        {
            if (member != null && !member.IsDead && plan.Suppressors.Contains(member.ProfileId))
            {
                sum += member.Position;
                n++;
            }
        }
        if (n > 0)
        {
            reference = sum / n;
        }
        bool indoor = Bot.Player.Environment == EnvironmentType.Indoor;
        if (!FindAnglePoint(enemy, known, reference, out Vector3 point, out string why, indoor, out float pose))
        {
            plan.Done = true;
            plan.DoneWhy = $"noFlankPoint({why})";
            reason = plan.DoneWhy;
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"squad.maneuver.noFlankPoint.{why}");
            return false;
        }
        Start(EMode.ManeuverFlank, enemy, point, known + Vector3.up * 1.3f, null, $"maneuver: flanking ({(indoor ? "indoor" : "outdoor")}, {plan.Suppressors.Count} on fire)");
        plan.FlankerStarted = true;
        _session.HoldPose = pose;
        reason = "maneuverFlank";
        return true;
    }

    /// <summary>Per-tick plan checks for a maneuver session. False = the session ended.</summary>
    private bool TickManeuver(Session s, float time)
    {
        string squad = SquadKey;
        if (squad == null || !_plans.TryGetValue(squad, out ManeuverPlan plan) || plan.EnemyId != s.EnemyId)
        {
            End("planGone");
            return false;
        }
        if (plan.Flanker == null || plan.Flanker.IsDead)
        {
            plan.Done = true;
            plan.DoneWhy = "flankerDown"; // the trade behaviour picks his killer up
        }
        // the flanker never took its role (busy with something else) -> nobody holds fire for nothing
        if (!plan.Done && !plan.FlankerStarted && time - plan.StartTime > 3f)
        {
            plan.Done = true;
            plan.DoneWhy = "flankerNoShow";
            TacticDiagnostics.Count("squad.maneuver.flankerNoShow");
        }
        if (plan.FlankerArrived && time > plan.ConvergeUntil)
        {
            plan.Done = true;
            plan.DoneWhy ??= "converged";
        }
        if (plan.Done || time > plan.Until)
        {
            End(plan.Done ? $"plan({plan.DoneWhy})" : "planTimeout");
            return false;
        }
        if (s.Mode == EMode.ManeuverFlank && s.Arrived && !plan.FlankerArrived)
        {
            plan.FlankerArrived = true;
            plan.ConvergeUntil = time + MANEUVER_CONVERGE;
            TacticDiagnostics.Count("squad.maneuver.flankArrived");
            if (LogOn) Log($"{Who()} [Maneuver] flanker in position after {time - plan.StartTime:0.0}s - converging");
        }
        return true;
    }

    private void OnFlankerEnded(string result)
    {
        string squad = SquadKey;
        if (squad == null || !_plans.TryGetValue(squad, out ManeuverPlan plan) || plan.FlankerId != Bot.ProfileId || plan.Done)
        {
            return;
        }
        if (result.StartsWith("enemySpotted") || plan.FlankerArrived)
        {
            // he sees him from the new angle (or got there): a few seconds for everyone to converge, then the plan ends
            if (!plan.FlankerArrived)
            {
                plan.FlankerArrived = true;
                plan.ConvergeUntil = Time.time + MANEUVER_CONVERGE;
                TacticDiagnostics.Count("squad.maneuver.flankerSpotted");
            }
            return;
        }
        plan.Done = true;
        plan.DoneWhy = $"flanker:{result}";
    }

    private void FinishPlan(ManeuverPlan plan, string why)
    {
        string squad = SquadKey;
        if (squad != null && _plans.TryGetValue(squad, out ManeuverPlan current) && ReferenceEquals(current, plan))
        {
            _plans.Remove(squad);
        }
        _planCooldown[plan.Key] = Time.time + MANEUVER_COOLDOWN;
        string key = why == null ? "unknown" : why.Contains("(") ? why.Substring(0, why.IndexOf('(')) : why.Contains(":") ? why.Substring(0, why.IndexOf(':')) : why;
        TacticDiagnostics.Count($"squad.maneuver.end.{key}");
        if (LogOn) Log($"[Maneuver] [{Bot.name}]'s squad plan over: {why} after {Time.time - plan.StartTime:0.0}s (flanker arrived {plan.FlankerArrived})");
    }

    /// <summary>
    /// For the base of fire: suppress now? Not while the flanker stands within 2 m of the line from this bot to the target
    /// (he's crossing it, or already near the enemy).
    /// </summary>
    public bool ManeuverMaySuppress(out Vector3 target)
    {
        target = default;
        Session s = _session;
        if (s == null || s.Mode != EMode.ManeuverFire || s.Enemy?.KnownPlaces?.LastKnownPosition is not Vector3 known)
        {
            return false;
        }
        target = known + Vector3.up * 1.3f;
        // the flanker is on his angle (or sees him): stop throwing rounds into that area
        string squad = SquadKey;
        if (squad != null && _plans.TryGetValue(squad, out ManeuverPlan plan) && plan.FlankerArrived)
        {
            return false;
        }
        BotComponent flanker = s.Mate;
        if (flanker == null || flanker.IsDead)
        {
            return true;
        }
        Vector3 a = Bot.Position;
        Vector3 b = known;
        Vector3 p = flanker.Position;
        Vector3 ab = Flat(b - a);
        float len2 = ab.sqrMagnitude;
        float t = len2 > 0.01f ? Mathf.Clamp01(Vector3.Dot(Flat(p - a), ab) / len2) : 0f;
        float dist = Flat(p - (a + ab * t)).magnitude;
        if (dist < 2f)
        {
            TacticDiagnostics.Count("squad.maneuver.holdFireFlanker");
            return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- helpers

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    private static bool SampleNav(Vector3 point, out Vector3 result)
    {
        if (NavMesh.SamplePosition(point, out NavMeshHit hit, 2f, -1))
        {
            result = hit.position;
            return true;
        }
        result = point;
        return false;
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

    private string Who()
    {
        return $"[SquadCombat] [{Bot.name}] [{Bot.Info.Personality}]";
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
}
