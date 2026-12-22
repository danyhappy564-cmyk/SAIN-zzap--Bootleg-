using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.SimLab;
using SAIN.SAINComponent.Classes.Tactics;
using SAIN.SAINComponent.Classes.WeaponFunction;
using UnityEngine;

namespace SAIN.SimLab;

/// <summary>
/// zzap SimLab automatic oddity detector (user 2026-10-09: "I saw unnatural things - can't you measure them yourself instead of
/// me describing each one?"). Instead of one counter per known scene, it watches every SAIN-combat bot on the runner's 2 s tick
/// for states that look wrong to a player, whatever caused them, and records the moment (who, decision, enemy distance, where,
/// when) so a scene the user saw can be found by its raid time:
///   noShoot      - goal enemy visible and shootable within 40 m, gun loaded, no shot for 4 s+
///   backTurned   - known enemy within 12 m, bot standing still facing more than 120 deg away for 4 s+
///   hitNoReact   - shot by the enemy, then 4 s+ without moving or shooting
///   flipFlop     - combat decision changed on 4 of the last 5 samples (dithering)
///   bunched      - a squadmate within 0.8 m for 6 s+ (bodies blocking each other)
///   stalledMove  - a moving decision (cover, rush, search...) but under 0.5 m moved in 6 s
/// 10/14 (user screenshots the journal couldn't match - "the analysis journal should record things like that"):
///   backWalk       - walking 0.8 m/s+ with the look 120 deg+ off the move direction for 4 s, no enemy in sight, not shooting
///   slowUnderFire  - under fire (3 s), a moving decision out of cover, but only 0.3-2.3 m/s and no sprint for 4 s
///   doorStuck      - a moving decision, standing still within 1.5 m of a door / 1 m of an open leaf for 4 s
///   wallStare      - standing, enemy out of sight, the look ray hits something within 0.8 m for 4 s
///   ignoredGunfire - outside SAIN's combat layer (ORBIT, patrol, squad / post-combat; not Avoid Threat) while an enemy 40 m
///                    or closer in clear line of sight fired in the last 3 s - for 4 s
/// 10/20 (user, F8 mark #6: "some just stand there after a fight - why? it looks very unnatural"):
///   idleAfterFight - in SAIN's combat layer, goal enemy out of sight with no news of him for 15 s+, not hit for 10 s, no
///                    reload / meds, no shot, standing still - for 10 s
/// 10/20 (user: "implement freeze / ambush in the 1st stage too and check it for errors properly"):
///   frozenUnderFire - Freeze (hold / ambush) while being hit for 2 s+: the freeze must break when shot (REGRESSIONS P10)
///   freezeTooLong   - Freeze with the enemy out of sight for 45 s+: hold fatigue should have ended it
///   standingJump   - a jump sent while the body moved under 0.5 m/s: EFT keeps the take-off speed, so it hops straight up
///                    (user 10/20: "jump shots on the spot"). One per jump; the jump's kind (SAINMoverClass.LastJumpKind) is the reason
/// Each episode also writes the full state line (SimLabSceneMark.Describe) to the journal.
/// One episode per bot per kind until the state clears; sim raids only.
/// </summary>
public static class SimLabOddity
{
    private const int MAX_EXAMPLES_PER_KIND = 8;

    private sealed class State
    {
        public Vector3 LastPos;
        public int LastBullets = -1;
        public float LastShotOrReload = -1f;
        public readonly Queue<string> Decisions = new();
        /// <summary>12-04: "decision/reason" of the same samples as Decisions, so a flip-flop says what it flipped between.</summary>
        public readonly Queue<string> Steps = new();
        public readonly Dictionary<string, float> Since = new();
        public readonly HashSet<string> Flagged = new();
        public bool HasPos;
        public float LastSample = -1f;
        public string LastGoalId;
        public float LastJumpSeen = -1f;
    }

    private static readonly Dictionary<string, State> _states = new();
    private static readonly Dictionary<string, int> _counts = new();
    private static readonly List<SimOddity> _examples = new();
    private static readonly Dictionary<string, int> _examplesPerKind = new();

    public static void Reset()
    {
        _bulletsByPlayer.Clear();
        _lastShotByPlayer.Clear();
        _states.Clear();
        _counts.Clear();
        _examples.Clear();
        _examplesPerKind.Clear();
    }

    public static void Fill(SimBeat beat)
    {
        beat.OddityCounts = new Dictionary<string, int>(_counts);
        beat.Oddities = new List<SimOddity>(_examples);
    }

    /// <summary>Every 2 s for each living sim bot (already in SAIN's combat layer, brain built).</summary>
    public static void Sample(Player player, BotOwner owner, BotComponent bot, string layer, float dt)
    {
        float now = Time.time;
        if (!_states.TryGetValue(player.ProfileId, out State s))
        {
            s = new State();
            _states[player.ProfileId] = s;
        }
        if (s.LastSample >= 0f && now - s.LastSample > 3f)
        {
            // was out of SAIN's combat layer in between: start over, nothing carries across the gap
            s.Since.Clear();
            s.Flagged.Clear();
            s.Decisions.Clear();
            s.Steps.Clear();
            s.HasPos = false;
            s.LastBullets = -1;
        }
        s.LastSample = now;
        Vector3 pos = player.Position;
        float speed = s.HasPos && dt > 0f ? Vector3.Distance(pos, s.LastPos) / dt : 0f;
        s.LastPos = pos;
        s.HasPos = true;

        SAINBotSuppressClass.CalcAmmoRatio(owner, out int bullets);
        if (s.LastBullets >= 0 && bullets != s.LastBullets)
        {
            s.LastShotOrReload = now; // fewer = shot, more = reloaded: either way the bot did something with its gun
        }
        s.LastBullets = bullets;

        string decision = bot.Decision.CurrentCombatDecision.ToString();
        string reason = bot.Decision.EnemyDecisions?.LastReason ?? "-";
        // 15:34 sim (user: "if a third party joining changes who it fights, don't count it as an error"): 12 of 27 flip-flops
        // were the goal enemy changing. A new goal enemy starts the decision window over.
        string goalId = bot.GoalEnemy?.EnemyProfileId;
        if (goalId != s.LastGoalId)
        {
            if (s.LastGoalId != null && s.Decisions.Count > 0)
            {
                TacticDiagnostics.Count("oddity.flipFlop.goalChangedReset");
            }
            s.Decisions.Clear();
            s.Steps.Clear();
            s.Since.Remove("flipFlop");
            s.Flagged.Remove("flipFlop");
            s.LastGoalId = goalId;
        }
        // "None" while a squad decision runs (PushSuppressedEnemy etc.) is the squad layer acting, not a combat flip
        bool squadActing = bot.Decision.CurrentCombatDecision == ECombatDecision.None && bot.Decision.CurrentSquadDecision != ESquadDecision.None;
        if (!squadActing)
        {
            s.Decisions.Enqueue(decision);
            s.Steps.Enqueue($"{decision}/{reason}");
        }
        while (s.Decisions.Count > 5)
        {
            s.Decisions.Dequeue();
        }
        while (s.Steps.Count > 5)
        {
            s.Steps.Dequeue();
        }

        var enemy = bot.GoalEnemy;
        float enemyDist = enemy != null ? enemy.RealDistance : -1f;
        bool visible = enemy != null && enemy.IsVisible;
        float angle = 0f;
        if (enemy != null)
        {
            Vector3 to = enemy.EnemyPosition - pos;
            to.y = 0f;
            Vector3 look = bot.Transform.LookDirection;
            look.y = 0f;
            angle = to.sqrMagnitude > 0.01f && look.sqrMagnitude > 0.01f ? Vector3.Angle(look, to) : 0f;
        }
        bool gunIdle = s.LastShotOrReload < 0f || now - s.LastShotOrReload >= 4f;

        // not an oddity: a squadmate in the line of fire (the bot holds fire on purpose) or sprinting to cover
        bool mateInLine = bot.FriendlyFire?.FriendlyFireStatus == SAIN.Preset.Shared.Enums.FriendlyFireStatus.FriendlyBlock;
        // 04:55 sim: vo1ter ran to cover with its back to the enemy (134 deg) at 2.2 m/s - not a missed shot
        bool runningToCover = decision == "SeekCover" && (speed > 2.5f || reason == "keepRunToCover" || angle > 90f);
        Check(s, "noShoot", enemy != null && visible && enemy.CanShoot && enemyDist < 40f && bullets > 0 && gunIdle && !mateInLine && !runningToCover, 4f, now);
        // 10/12 sim: the only backTurned was a Freeze bot aiming at the corner an enemy 8m away (but 42m of path, other side
        // of a wall) had to come round - correct. Only count an enemy that can see us or reach us about directly.
        bool reachable = enemy != null && (enemy.InLineOfSight || enemy.Path.PathLength < enemyDist * 1.5f + 3f);
        Check(s, "backTurned", enemy != null && enemy.EnemyKnown && enemyDist < 12f && angle > 120f && speed < 0.7f && reachable, 4f, now);
        Check(s, "hitNoReact", enemy != null && enemy.Status.TimeLastShotMe > 0f && now - enemy.Status.TimeLastShotMe < 6f && speed < 0.25f && gunIdle, 4f, now);
        // a chain of different decisions (cover -> hold -> shoot -> reload) is not a flip-flop; it needs one A -> B -> A back
        Check(s, "flipFlop", Changes(s.Decisions) >= 4 && HasReversal(s.Decisions), 0f, now);
        Check(s, "bunched", MateWithin(owner, player, 0.8f), 6f, now);
        // holding in cover is a SeekCover decision too - only a decision that should be moving counts
        // reloading / healing in place is a SeekCover decision with a self action (2026-10-10 review) - not a stalled move
        bool selfAction = bot.Decision.CurrentSelfDecision != SAIN.Preset.Shared.Enums.ESelfActionType.None;
        // a SeekCover that already reached its cover sits there on purpose (10/10 Labs: 24 of 35 were FallBack bots in their
        // cover 80-160m from the enemy; the FallBack stall guard, which skips bots in cover, rightly fired 0 times)
        bool inCover = decision == "SeekCover" && bot.Cover?.CoverInUse != null;
        Check(s, "stalledMove", IsMovingDecision(decision) && !selfAction && !inCover && reason.IndexOf("Hold", StringComparison.OrdinalIgnoreCase) < 0 && speed < 0.25f, 6f, now);
        // remake5 (user 2026-10-11: "long-range snipers / DMRs shooting at the bot itself must be excluded" from the distant-gunfire
        // filter): hit by someone 80 m+ away in the last 10 s, nobody in sight, and the bot doesn't go for him (goal enemy is
        // someone else / nobody) while standing still.
        Check(s, "ignoredSniper", FarShooterIgnored(bot, now) && speed < 0.5f, 6f, now);

        // 10/14 detectors (velocity, not the 2 s distance: a bot stepping back and forth reads 0 on distance)
        Vector3 vel = player.Velocity;
        vel.y = 0f;
        float vNow = vel.magnitude;
        Vector3 lookFlat = bot.Transform.LookDirection;
        lookFlat.y = 0f;
        float moveVsLook = vNow > 0.3f && lookFlat.sqrMagnitude > 0.01f ? Vector3.Angle(vel, lookFlat) : 0f;
        bool shooting = owner.ShootData?.Shooting == true || !gunIdle;
        Check(s, "backWalk", vNow > 0.8f && moveVsLook > 120f && !visible && !shooting, 4f, now);
        bool underFire = owner.Memory != null && owner.Memory.UnderFireTime > 0f && now - owner.Memory.UnderFireTime < 3f;
        Check(s, "slowUnderFire", underFire && IsMovingDecision(decision) && !inCover && !selfAction && vNow > 0.3f && vNow < 2.3f && !player.IsSprintEnabled, 4f, now);
        bool doorNear = bot.DoorOpener != null && (bot.DoorOpener.BlockingDoorNearby(1.5f * 1.5f) || SAIN.SAINComponent.Classes.Mover.DoorLeafCheck.OpenLeafNear(pos, 1f));
        Check(s, "doorStuck", IsMovingDecision(decision) && !selfAction && vNow < 0.3f && doorNear, 4f, now);
        Vector3 eye = bot.Transform.EyePosition;
        bool wallInFace = lookFlat.sqrMagnitude > 0.01f && Physics.Raycast(eye, bot.Transform.LookDirection.normalized, 0.8f, LayersMaskController.HighPolyWithTerrainMask);
        Check(s, "wallStare", vNow < 0.3f && !visible && wallInFace, 4f, now);
        // 10/14 (user: "an enemy walked through the door right next to it - reaction far too slow"): a hostile within 3 m in
        // clear line of sight and no shot for 2 s
        bool shotRecently = s.LastShotOrReload >= 0f && now - s.LastShotOrReload < 2f;
        Check(s, "closeNoReact", HostileWithin(player, owner, 3f) && !shotRecently && bullets > 0, 2f, now);
        bool hitLately = owner.Memory != null && owner.Memory.UnderFireTime > 0f && now - owner.Memory.UnderFireTime < 10f;
        bool quiet = enemy != null && !visible && enemy.TimeSinceLastKnownUpdated >= 15f;
        Check(s, "idleAfterFight", quiet && !hitLately && !selfAction && gunIdle && vNow < 0.3f && speed < 0.25f, 10f, now);
        bool frozen = decision == "Freeze";
        bool hitNow = owner.Memory != null && owner.Memory.UnderFireTime > 0f && now - owner.Memory.UnderFireTime < 1.5f;
        Check(s, "frozenUnderFire", frozen && hitNow, 2f, now);
        Check(s, "freezeTooLong", frozen && !visible, 45f, now);

        // a jump since the last sample (one per jump; jumps are 0.5 s+ apart, a 2 s sample sees the latest)
        var mover = bot.Mover;
        if (mover != null && mover.TimeLastJumped > 0f && mover.TimeLastJumped > s.LastJumpSeen)
        {
            s.LastJumpSeen = mover.TimeLastJumped;
            // "other" = the stuck watchdog's ledge hop / path jumps: those jump from a standstill on purpose
            if (mover.LastJumpTakeoffSpeed < 0.5f && mover.LastJumpKind != "other")
            {
                Record("standingJump", player, bot, decision, $"jump:{mover.LastJumpKind}", layer, enemyDist, visible, angle, mover.LastJumpTakeoffSpeed, bullets, 0f);
            }
        }

        foreach (string kind in KINDS)
        {
            if (s.Flagged.Contains(kind) || !s.Since.TryGetValue(kind, out float since) || now - since < Need(kind))
            {
                continue;
            }
            s.Flagged.Add(kind);
            string why = reason;
            if (kind == "flipFlop")
            {
                // 12-04 (8.2 Customs 12 -> 29 flip-flops, the record had only the last decision): keep the whole window, and count
                // the pair of steps it went back and forth between so the counters show which decisions dither
                why = string.Join(" > ", s.Steps);
                TacticDiagnostics.Count("oddity.flipFlop.steps." + string.Join("|", s.Steps.Distinct().OrderBy(x => x)));
            }
            Record(kind, player, bot, decision, why, layer, enemyDist, visible, angle, speed, bullets, now - since);
        }
    }

    private static readonly string[] KINDS = { "noShoot", "backTurned", "hitNoReact", "flipFlop", "bunched", "stalledMove", "ignoredSniper",
        "backWalk", "slowUnderFire", "doorStuck", "wallStare", "closeNoReact", "idleAfterFight", "frozenUnderFire", "freezeTooLong" };

    private static bool HostileWithin(Player player, BotOwner owner, float meters)
    {
        var world = Comfort.Common.Singleton<GameWorld>.Instance;
        var group = owner.BotsGroup;
        if (world?.AllAlivePlayersList == null || group == null)
        {
            return false;
        }
        Vector3 eye = player.Position + Vector3.up * 1.4f;
        var players = world.AllAlivePlayersList;
        for (int i = 0; i < players.Count; i++)
        {
            Player other = players[i];
            if (other == null || other == player || (other.Position - player.Position).sqrMagnitude > meters * meters)
            {
                continue;
            }
            if (SimLab.SpectatorActive && SimLab.IsSpectatorPlayer(other))
            {
                continue;
            }
            if (!group.IsPlayerEnemy(other) || Physics.Linecast(eye, other.Position + Vector3.up * 1.4f, LayersMaskController.HighPolyWithTerrainMask))
            {
                continue;
            }
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- shots heard / seen by bots outside the fight

    private static readonly Dictionary<string, int> _bulletsByPlayer = new();
    private static readonly Dictionary<string, float> _lastShotByPlayer = new();

    /// <summary>Every 2 s for every sim bot: a magazine count that went down = it fired since the last sample.</summary>
    public static void NoteShots(Player player, BotOwner owner)
    {
        SAINBotSuppressClass.CalcAmmoRatio(owner, out int bullets);
        if (_bulletsByPlayer.TryGetValue(player.ProfileId, out int last) && bullets < last)
        {
            _lastShotByPlayer[player.ProfileId] = Time.time;
        }
        _bulletsByPlayer[player.ProfileId] = bullets;
    }

    /// <summary>A bot outside SAIN's combat layer (ORBIT / patrol / squad layer) with someone firing 40 m away in plain sight.</summary>
    public static void SampleOutOfCombat(Player player, BotOwner owner, string layer)
    {
        float now = Time.time;
        if (!_states.TryGetValue(player.ProfileId, out State s))
        {
            s = new State();
            _states[player.ProfileId] = s;
        }
        // 10/14 21:07 sim: 2 of 3 were a squadmate firing, the other a bot already dodging in SAIN's Avoid Threat layer -
        // only hostile shooters count, and Avoid Threat is SAIN fighting (grenade / flash dodge), not ignoring
        string shooter = layer != null && layer.Contains("Avoid Threat") ? null : NearbyShooterInSight(player, now);
        Check(s, "ignoredGunfire", shooter != null, 4f, now);
        if (!s.Flagged.Contains("ignoredGunfire") && s.Since.TryGetValue("ignoredGunfire", out float since) && now - since >= 4f)
        {
            s.Flagged.Add("ignoredGunfire");
            _counts.TryGetValue("ignoredGunfire", out int n);
            _counts["ignoredGunfire"] = n + 1;
            TacticDiagnostics.Count("oddity.ignoredGunfire");
            if (TacticDiagnostics.LogOn)
            {
                RaidJournal.Line($"[Oddity] ignoredGunfire [{player.Profile?.Nickname}] layer={layer} shooter {shooter} for {now - since:0}s | state: {SimLabSceneMark.Describe(player)}");
            }
            AddExample("ignoredGunfire", player, null, "-", "shooter " + shooter, layer, -1f, false, 0f, player.Velocity.magnitude, -1, now - since);
        }
    }

    private static string NearbyShooterInSight(Player player, float now)
    {
        var world = Comfort.Common.Singleton<GameWorld>.Instance;
        if (world?.AllAlivePlayersList == null)
        {
            return null;
        }
        Vector3 eye = player.Position + Vector3.up * 1.5f;
        var players = world.AllAlivePlayersList;
        for (int i = 0; i < players.Count; i++)
        {
            Player other = players[i];
            if (other == null || other == player || !_lastShotByPlayer.TryGetValue(other.ProfileId, out float shot) || now - shot > 3f)
            {
                continue;
            }
            float dist = Vector3.Distance(other.Position, player.Position);
            if (dist > 40f)
            {
                continue;
            }
            if (Physics.Linecast(eye, other.Position + Vector3.up * 1.4f, LayersMaskController.HighPolyWithTerrainMask))
            {
                continue;
            }
            if (player.AIData?.BotOwner?.BotsGroup?.IsPlayerEnemy(other) != true)
            {
                continue;
            }
            return $"{other.Profile?.Nickname} {dist:0}m hostile";
        }
        return null;
    }

    private static bool FarShooterIgnored(BotComponent bot, float now)
    {
        var known = bot.EnemyController?.KnownEnemies;
        if (known == null)
        {
            return false;
        }
        SAIN.SAINComponent.Classes.EnemyClasses.Enemy far = null;
        for (int i = 0; i < known.Count; i++)
        {
            var e = known[i];
            if (e == null)
            {
                continue;
            }
            if (e.IsVisible)
            {
                return false;
            }
            if (e.Status.TimeLastShotMe > 0f && now - e.Status.TimeLastShotMe < 10f && e.RealDistance > 80f)
            {
                far = e;
            }
        }
        return far != null && !ReferenceEquals(bot.GoalEnemy, far);
    }

    private static float Need(string kind)
    {
        return kind switch
        {
            "flipFlop" => 0f,
            "bunched" or "stalledMove" or "ignoredSniper" => 6f,
            "idleAfterFight" => 10f,
            "frozenUnderFire" => 2f,
            "freezeTooLong" => 45f,
            "closeNoReact" => 2f,
            _ => 4f,
        };
    }

    private static void Check(State s, string kind, bool condition, float need, float now)
    {
        if (!condition)
        {
            s.Since.Remove(kind);
            s.Flagged.Remove(kind); // state cleared: the next time is a new episode
            return;
        }
        if (!s.Since.ContainsKey(kind))
        {
            s.Since[kind] = now;
        }
    }

    private static int Changes(Queue<string> decisions)
    {
        int changes = 0;
        string last = null;
        foreach (string d in decisions)
        {
            if (last != null && d != last)
            {
                changes++;
            }
            last = d;
        }
        return changes;
    }

    private static bool HasReversal(Queue<string> decisions)
    {
        string twoBack = null;
        string last = null;
        foreach (string d in decisions)
        {
            if (twoBack != null && d == twoBack && d != last)
            {
                return true;
            }
            twoBack = last;
            last = d;
        }
        return false;
    }

    private static bool IsMovingDecision(string decision)
    {
        return decision is "SeekCover" or "ShiftCover" or "RushEnemy" or "Search" or "MoveToEngage" or "Retreat" or "RunAway" or "CreepOnEnemy";
    }

    private static bool MateWithin(BotOwner owner, Player player, float meters)
    {
        var group = owner.BotsGroup;
        if (group == null)
        {
            return false;
        }
        for (int i = 0; i < group.MembersCount; i++)
        {
            var mate = group.Member(i);
            if (mate == null || Il2.Same(mate, owner) || mate.IsDead || mate.GetPlayer == null)
            {
                continue;
            }
            if (Vector3.Distance(mate.GetPlayer.Position, player.Position) < meters)
            {
                return true;
            }
        }
        return false;
    }

    private static void Record(string kind, Player player, BotComponent bot, string decision, string reason, string layer, float enemyDist, bool visible, float angle, float speed, int bullets, float seconds)
    {
        _counts.TryGetValue(kind, out int n);
        _counts[kind] = n + 1;
        TacticDiagnostics.Count("oddity." + kind);
        if (kind is "freezeTooLong" or "frozenUnderFire" or "standingJump" && TacticDiagnostics.CountOn)
        {
            TacticDiagnostics.Count($"oddity.{kind}.{decision}.{reason}");
        }
        if (kind == "idleAfterFight" && TacticDiagnostics.CountOn)
        {
            // which decision keeps it standing (10/20: SeekCover in all 1st-stage examples, reason not in them)
            TacticDiagnostics.Count($"oddity.idleAfterFight.{decision}.{reason}");
            // and why it doesn't go looking for him instead
            var goal = bot.GoalEnemy;
            if (goal != null && bot.Search?.Decider != null)
            {
                bool want = bot.Search.Decider.WantToSearch(goal, out var why);
                TacticDiagnostics.Count($"oddity.idleAfterFight.search.{(want ? "wanted" : why.NotWantToSearchReason.ToString())}"
                    + (why.NotWantToSearchReason == SAIN.SAINComponent.Classes.Search.SearchReasonsStruct.ENotWantToSearchReason.CantStart ? $".{why.CantStartReason}" : ""));
            }
        }
        if (TacticDiagnostics.LogOn)
        {
            // 04:55 sim: 2 of 3 noShoot came right after a grenade throw - log what blocks the shot so the next sim can tell
            string extra = string.Empty;
            if (kind == "noShoot")
            {
                var owner = bot.BotOwner;
                extra = $" hands={Il2.TypeName(player.HandsController)} canShootByState={owner?.ShootData?.CanShootByState}"
                    + $" aimStatus={bot.Aim?.AimStatus} friendlyFire={bot.FriendlyFire?.FriendlyFireStatus}";
            }
            RaidJournal.Line($"[Oddity] {kind} [{player.Profile?.Nickname}] [{bot.Info.Personality}] {decision}/{reason} layer={layer} enemy={enemyDist:0.0}m visible={visible} angle={angle:0} speed={speed:0.0} bullets={bullets} for {seconds:0}s at ({player.Position.x:0},{player.Position.y:0},{player.Position.z:0}){extra} | state: {SimLabSceneMark.Describe(player)}");
        }
        AddExample(kind, player, bot, decision, reason, layer, enemyDist, visible, angle, speed, bullets, seconds);
    }

    private static void AddExample(string kind, Player player, BotComponent bot, string decision, string reason, string layer, float enemyDist, bool visible, float angle, float speed, int bullets, float seconds)
    {
        _examplesPerKind.TryGetValue(kind, out int shown);
        if (shown >= MAX_EXAMPLES_PER_KIND)
        {
            return;
        }
        _examplesPerKind[kind] = shown + 1;
        Vector3 pos = player.Position;
        _examples.Add(new SimOddity
        {
            Kind = kind,
            Name = player.Profile?.Nickname,
            Role = player.Profile?.Info?.Settings?.Role.ToString(),
            Personality = bot != null ? bot.Info.Personality.ToString() : "-",
            Decision = decision,
            Reason = reason,
            Layer = layer,
            EnemyDistance = enemyDist,
            EnemyVisible = visible,
            EnemyAngle = angle,
            Speed = speed,
            Bullets = bullets,
            Seconds = seconds,
            X = pos.x,
            Y = pos.y,
            Z = pos.z,
            RaidTime = SimLogListener.RaidSeconds,
        });
    }
}
