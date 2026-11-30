using System;
using System.Collections.Generic;
using EFT;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// zzap (2026-11-30): bot slides and dives, only with Sage's Advanced Movement installed (AdvancedMovementInterop.BotMotionReady).
/// The bot's body is posed by that mod's installed clips (slide_*, dive_in/loop/out_*); the movement is SAIN's own: while a
/// move runs, the bot's walk input is zeroed (AdvancedMovementPatches) and the body is pushed along a straight, checked lane
/// with MovementContext.DirectApplyMotion, decelerating, and stops at once when something blocks it.
/// - Dive (grenade it can't outrun): 0.5 s airborne for 3 m with a 0.6 m arc, 0.5 s landing slide for 1 m, then prone for
///   at least 1.4 s (user review 11-30: a 6.8 m dive "flew too far", a ~3-4 m one looked right; getting up at once looked wrong).
/// - Slide (last meters into cover): up to 5.5 m in up to 1.5 s, ends crouched.
/// Callers fall back to what they did before when Try* returns false. Ticked every frame from SAINPlugin.Update.
/// Distances and timings measured with a 3rd-person camera on bots in the 2026-11-30 check (36 clips).
/// </summary>
public static class BotAdvancedMoves
{
    private const float DIVE_AIR_TIME = 0.5f;
    private const float DIVE_AIR_DISTANCE = 3f;
    private const float DIVE_ARC_HEIGHT = 0.6f;
    private const float DIVE_LAND_TIME = 0.5f;
    private const float DIVE_LAND_DISTANCE = 1f;
    /// <summary>Seconds a bot stays down (prone, no walking) after a dive before SAIN may get it up.</summary>
    private const float DIVE_PRONE_HOLD = 1.4f;
    /// <summary>A dive goes only where the body already faces (clip dive_*_8): a dive sideways to the body looked like
    /// a diagonal flop (user review 11-30, w005).</summary>
    private const float DIVE_MAX_BODY_ANGLE = 30f;
    private const float DIVE_PRONE_HANDOVER = 0.35f;
    /// <summary>The real grenade (not the predicted danger point) must be this close for a dive.</summary>
    private const float DIVE_MAX_GRENADE_DISTANCE = 5f;

    private const float SLIDE_MAX_TIME = 1.5f;
    private const float SLIDE_MAX_DISTANCE = 5.5f;
    private const float SLIDE_MIN_DISTANCE = 3f;
    private const float SLIDE_RELEASE_FRACTION = 0.7f;
    /// <summary>
    /// zzap 11-30 (user on sim-H w013 "너무 어색함"): the slide ended at the plan's last centimeter - after the clip let go at 70 %
    /// the ease-out kept pushing ~0.45 s at walking pace, a stand-up drifting along. End the slide at 85 % of its time (97.8 % of
    /// the distance): the clip lets go and the push stops almost together.
    /// </summary>
    private const float SLIDE_END_FRACTION = 0.85f;
    /// <summary>zzap 11-30 (user: triggers too strict): a lane blocked short of the cover still gets a slide this long or longer.</summary>
    private const float SLIDE_SHORT_MIN = 2.5f;
    /// <summary>zzap 11-30: body/look 30-60 deg off the slide - turn into it for up to this long first, then slide.</summary>
    private const float TURN_MAX_ANGLE = 60f;
    private const float TURN_TIME = 0.5f;
    /// <summary>Safety net (user review 11-30, factory-C w003: a bot glided standing upright, firing): this long into a slide the
    /// head must be down near crouch height; if the clip didn't take and the body still stands, the slide is dropped.</summary>
    private const float SLIDE_UPRIGHT_CHECK = 0.25f;
    private const float SLIDE_UPRIGHT_HEAD = 1.3f;

    // Aim must follow the slide (zzap 11-30, user review of in-game GIFs): a slide looked clumsy when the bot's upper body /
    // aim pointed far off the way it slid (diagonal clips themselves are fine). So a bot slides only when it already looks
    // within this angle of the slide direction, and while it slides or dives its look is held where its body faced at the
    // start - the direction the clip (straight or diagonal) was picked against, so legs, torso and aim stay as the clip
    // was made (user's "option B"; SAINSteeringClass.TickPlayerSteering asks TryGetMoveLook) instead of swinging to the
    // enemy mid-slide.
    private const float SLIDE_MAX_AIM_ANGLE = 30f;

    /// <summary>Seconds the body clip is still applied after the move ended (stand-up / prone blend), then it is stopped.</summary>
    private const float BODY_TAIL = 1.6f;

    private const float MIN_MOVE_SPEED = 0.5f;
    private const float LANE_RADIUS = 0.25f;
    private const float GROUND_TOLERANCE = 0.35f;
    private const float TEST_COOLDOWN = 2f;

    private enum EKind
    {
        Slide,
        Dive,
    }

    private sealed class Move
    {
        public Player Player;
        public BotComponent Bot;
        public EKind Kind;
        public Vector3 Direction;
        public string Suffix;
        public float Started;
        public int Phase;
        public float PhaseStarted;
        public float PhaseTime;
        public float PhaseDistance;
        public float Done;
        public float Height;
        public bool Released;
        public bool Blocked;
        public float Moved;
        public Vector3 StartPos;

        /// <summary>Where the current phase began - progress along <see cref="Direction"/> is measured from here.</summary>
        public Vector3 PhaseOrigin;

        /// <summary>The way the body faced when the move started - the clip (8/7/9, 8/4/6/2) is picked against it, so the look is held here.</summary>
        public Vector3 LookDirection;

        /// <summary>The slide's upright check (SLIDE_UPRIGHT_CHECK) ran.</summary>
        public bool UprightChecked;

        /// <summary>Rush slide: the look is not held - the bot keeps aiming at its enemy and fires from the hip.</summary>
        public bool TrackEnemy;
    }

    private static readonly Dictionary<Player, Move> _moves = new();
    private static readonly Dictionary<Player, float> _bodyUntil = new();
    private static readonly Dictionary<Player, float> _holdProneUntil = new();
    private static readonly Dictionary<Player, BotComponent> _holdBots = new();

    /// <summary>
    /// zzap 11-30 (user on sim-H w011: getting up after a dive "shakes" - f163-f200 went knee/prone/knee/prone at ~9 Hz). For
    /// AFTER_DIVE_WATCH after the prone hold: SAIN's lay flag may change once, further flips within PRONE_DEBOUNCE are refused
    /// (ProneClass.SetProne asks ProneToggleAllowed), and every change of prone/pose/lay/decision goes to the sim journal.
    /// </summary>
    private sealed class AfterDive
    {
        public BotComponent Bot;
        public float Start;
        public float Until;
        public float LastToggle = -9f;
        public int Blocked;
        public int Lines;
        public string Last;
    }

    private static readonly Dictionary<Player, AfterDive> _afterDive = new();
    private const float AFTER_DIVE_WATCH = 3f;
    private const float PRONE_DEBOUNCE = 0.8f;

    /// <summary>ProneClass.SetProne: false = ignore this change (a flip right after another one, just after a dive).</summary>
    public static bool ProneToggleAllowed(BotComponent bot, bool value)
    {
        Player player = bot?.Player;
        if (player == null || _afterDive.Count == 0 || !_afterDive.TryGetValue(player, out AfterDive a))
        {
            return true;
        }
        bool current = bot.BotOwner?.BotLay?.IsLay ?? value;
        if (current == value)
        {
            return true;
        }
        float now = Time.time;
        if (now - a.LastToggle < PRONE_DEBOUNCE)
        {
            a.Blocked++;
            TacticDiagnostics.Count("advmove.dive.proneFlipBlocked");
            return false;
        }
        a.LastToggle = now;
        return true;
    }

    private static void WatchAfterDive(float now)
    {
        _scratch.Clear();
        foreach (var pair in _afterDive)
        {
            Player player = pair.Key;
            AfterDive a = pair.Value;
            if (player == null || now > a.Until || player.HealthController?.IsAlive != true)
            {
                if (player != null && RaidJournal.IsOpen)
                {
                    RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} after-dive end: flips refused={a.Blocked}");
                }
                _scratch.Add(player);
                continue;
            }
            if (!RaidJournal.IsOpen || a.Lines >= 25)
            {
                continue;
            }
            var mc = player.MovementContext;
            float pose = mc?.PoseLevel ?? 1f;
            string state = $"prone={(player.IsInPronePose ? 1 : 0)} pose={(Mathf.Round(pose * 4f) / 4f):0.00} lay={(a.Bot?.BotOwner?.BotLay?.IsLay == true ? 1 : 0)} state={mc?.CurrentState?.Name} dec={a.Bot?.Decision?.CurrentCombatDecision}/{a.Bot?.Decision?.CurrentSelfDecision}";
            if (state != a.Last)
            {
                a.Last = state;
                a.Lines++;
                RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} after-dive +{now - a.Start:0.00}s {state}");
            }
        }
        foreach (Player player in _scratch)
        {
            _afterDive.Remove(player);
        }
    }
    private static readonly Dictionary<string, float> _nextAllowed = new();
    private static readonly Dictionary<string, object> _rolledCover = new();
    private static readonly Dictionary<Player, Turn> _turns = new();

    private struct Turn
    {
        public Vector3 Dir;
        public float Until;
    }
    private static readonly List<Player> _scratch = new();
    private static readonly float[] DIVE_ANGLES = [0f, 30f, -30f, 60f, -60f];

    /// <summary>A bot started a slide (false) or dive (true) in this direction - for test tools (3rd-person camera).</summary>
    public static event Action<Player, bool, Vector3> MoveStarted;

    /// <summary>Any bot is moving under our control (cheap check for the per-frame patches).</summary>
    public static bool AnyMoving => _moves.Count > 0;

    /// <summary>Any bot body clip is playing.</summary>
    public static bool AnyBody => _bodyUntil.Count > 0;

    public static bool IsMoving(Player player) => player != null && _moves.ContainsKey(player);

    /// <summary>Moving, or lying where a dive ended (DIVE_PRONE_HOLD): walk input and sprint stay off.</summary>
    public static bool IsBusy(Player player) => player != null && (_moves.ContainsKey(player) || _holdProneUntil.ContainsKey(player));

    /// <summary>Cheap check for the per-frame patches.</summary>
    public static bool AnyBusy => _moves.Count > 0 || _holdProneUntil.Count > 0;

    public static bool HasBody(Player player) => player != null && _bodyUntil.ContainsKey(player);

    private static AdvancedMovementSettings Settings => GlobalSettingsClass.Instance?.General?.AdvancedMovement;

    /// <summary>New raid (and raid end): forget everything.</summary>
    public static void Reset()
    {
        _moves.Clear();
        _bodyUntil.Clear();
        _holdProneUntil.Clear();
        _holdBots.Clear();
        _nextAllowed.Clear();
        _rolledCover.Clear();
        _nextEvasive.Clear();
        _zigLeft.Clear();
        _hits.Clear();
        _skipLogged.Clear();
        _turns.Clear();
        _afterDive.Clear();
    }

    // ---------------- grenade dive ----------------

    /// <summary>
    /// AvoidGrenadeAction, at the moment the bot would drop prone because it can't outrun the blast: dive away instead.
    /// </summary>
    public static bool TryGrenadeDive(BotComponent bot, Vector3 awayDirection, Vector3? grenadePosition)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.GrenadeDive || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        // The urgent check runs on the predicted danger point and a fixed 3.5 s fuse guess, so a late or far grenade still
        // tripped it - bots dove with the grenade well away (user review 11-30). Dive only for the real thing, close by.
        float grenadeDistance = grenadePosition == null ? -1f : (grenadePosition.Value - player.Position).magnitude;
        if (grenadePosition == null || grenadeDistance > DIVE_MAX_GRENADE_DISTANCE)
        {
            Skip(bot, "dive.grenadeFar", grenadePosition == null ? "grenade=none(own or gone)" : $"grenade {grenadeDistance:0.0}m > {DIVE_MAX_GRENADE_DISTANCE:0}m");
            return false;
        }
        // Healing, or a condition that forbids lying down: the dive would end crouched or standing, not prone.
        MovementContext mc = player.MovementContext;
        if (mc == null
            || mc.PhysicalConditionIs(EPhysicalCondition.UsingMeds)
            || mc.PhysicalConditionIs(EPhysicalCondition.HealingLegs)
            || mc.PhysicalConditionIs(EPhysicalCondition.ProneDisabled))
        {
            Skip(bot, "dive.cantProne", "healing or prone disabled");
            return false;
        }
        if (!CanStart(player, true, bot))
        {
            return false;
        }
        Vector3 away = Flat(awayDirection);
        Vector3 lane = Vector3.zero;
        float total = DIVE_AIR_DISTANCE + DIVE_LAND_DISTANCE;
        Vector3 body = Flat(player.Transform.forward);
        for (int i = 0; i < DIVE_ANGLES.Length; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, DIVE_ANGLES[i], 0f) * away;
            if (Vector3.Angle(body, dir) > DIVE_MAX_BODY_ANGLE)
            {
                continue;
            }
            if (LaneClear(player.Position, dir, total + 0.4f, dive: true) && ProneRoom(player.Position + (dir * total), dir))
            {
                lane = dir;
                break;
            }
        }
        if (lane == Vector3.zero)
        {
            // no open lane the body faces, or nowhere to lie down at the end: it just goes prone as before
            Skip(bot, "dive.noLane", $"no clear lane within {DIVE_MAX_BODY_ANGLE:0} deg of the body (away vs body {Vector3.Angle(body, away):0} deg) or no room to lie down");
            return false;
        }
        if (!Roll(bot, "advmove.dive", s.TestModeAlways ? 100f : s.GrenadeDiveChance))
        {
            return false;
        }
        Begin(bot, EKind.Dive, lane, DIVE_AIR_TIME, DIVE_AIR_DISTANCE, $"grenade {grenadeDistance:0.0}m");
        return true;
    }

    // ---------------- cover slide ----------------

    /// <summary>
    /// SeekCoverAction, every tick of a sprint to cover under pressure: slide the last meters into the cover spot.
    /// Rolled once per cover point.
    /// </summary>
    public static bool TryCoverSlide(BotComponent bot, object coverKey, Vector3 coverPosition, string why = null)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.CoverSlide || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        if (!player.IsSprintEnabled || !CanStart(player, false, bot))
        {
            return false;
        }
        Vector3 to = coverPosition - player.Position;
        float vertical = Mathf.Abs(to.y);
        to.y = 0f;
        float distance = to.magnitude;
        if (distance < SLIDE_MIN_DISTANCE || distance > SLIDE_MAX_DISTANCE + 0.5f || vertical > GROUND_TOLERANCE)
        {
            return false;
        }
        Vector3 dir = to / distance;
        // Only when the bot already runs that way - no sideways or backwards slides.
        if (Vector3.Dot(Flat(player.Velocity), dir) < 0.85f)
        {
            return false;
        }
        string id = player.ProfileId;
        if (_rolledCover.TryGetValue(id, out object rolled) && ReferenceEquals(rolled, coverKey))
        {
            return false;
        }
        // ...and look and legs face that way (a knee clip played 49 deg off the travel read as a crouched glide - factory-G
        // w004). 30-60 deg off: turn into it first (checked before the once-per-cover roll).
        if (!Facing(bot, player, dir, "slide", $"cover {distance:0.0}m ({why})"))
        {
            return false;
        }
        float length = Mathf.Min(distance - 0.3f, SLIDE_MAX_DISTANCE);
        string shortTag = ShortenLane(player, dir, ref length);
        if (shortTag == null)
        {
            Skip(bot, "slide.noLane", $"cover {distance:0.0}m, lane blocked within {SLIDE_SHORT_MIN:0.0}m ({why})");
            return false;
        }
        _rolledCover[id] = coverKey;
        if (!Roll(bot, "advmove.slide", s.TestModeAlways ? 100f : s.CoverSlideChance))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Begin(bot, EKind.Slide, dir, time, length, $"cover {distance:0.0}m under {why}{shortTag}");
        return true;
    }

    // ---------------- rush slide (#117) ----------------

    private const float RUSH_SLIDE_MIN_ENEMY = 5.5f;
    private const float RUSH_SLIDE_MAX_ENEMY = 12f;
    /// <summary>The slide stops this far short of the enemy.</summary>
    private const float RUSH_SLIDE_STOP_SHORT = 2.5f;

    /// <summary>
    /// zzap 11-30 (user, INBOX #117): RushEnemyAction, the moment a rushing aggressive bot gets eyes on its enemy (where it
    /// used to drop the sprint): slide at the enemy, aiming at it the whole way and firing from the hip (no ADS while moving).
    /// Rolled once per enemy.
    /// </summary>
    public static bool TryRushSlide(BotComponent bot, Enemy enemy)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.RushSlide || enemy == null || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        EPersonality personality = bot.Info.Personality;
        if (personality != EPersonality.GigaChad && personality != EPersonality.Chad && personality != EPersonality.Wreckless)
        {
            return false;
        }
        Player player = bot.Player;
        if (!player.IsSprintEnabled || !CanStart(player, false, bot))
        {
            return false;
        }
        Vector3 to = enemy.EnemyPosition - player.Position;
        float vertical = Mathf.Abs(to.y);
        to.y = 0f;
        float distance = to.magnitude;
        if (distance < RUSH_SLIDE_MIN_ENEMY || distance > RUSH_SLIDE_MAX_ENEMY || vertical > 1.5f)
        {
            return false;
        }
        Vector3 dir = to / distance;
        if (Vector3.Dot(Flat(player.Velocity), dir) < 0.8f)
        {
            return false;
        }
        string id = player.ProfileId;
        if (_rolledCover.TryGetValue(id, out object rolled) && ReferenceEquals(rolled, enemy))
        {
            return false;
        }
        if (!Facing(bot, player, dir, "rushSlide", $"enemy {distance:0.0}m"))
        {
            return false;
        }
        float length = Mathf.Min(SLIDE_MAX_DISTANCE, distance - RUSH_SLIDE_STOP_SHORT);
        string shortTag = length < SLIDE_SHORT_MIN ? null : ShortenLane(player, dir, ref length);
        if (shortTag == null)
        {
            Skip(bot, "rushSlide.noLane", $"enemy {distance:0.0}m, lane blocked within {SLIDE_SHORT_MIN:0.0}m");
            return false;
        }
        _rolledCover[id] = enemy;
        if (!Roll(bot, "advmove.rushSlide", s.TestModeAlways ? 100f : s.RushSlideChance))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Begin(bot, EKind.Slide, dir, time, length, $"rush at {enemy.EnemyName} {distance:0.0}m{shortTag}", trackEnemy: true);
        return true;
    }

    // ---------------- retreat slide / desperate dive (#118) ----------------

    private const float EVASIVE_ROLL_INTERVAL = 1.5f;
    private const float RETREAT_SLIDE_DISTANCE = 4.5f;
    private const float RETREAT_ZIG_ANGLE = 20f;
    private const float RETREAT_WIDE_ANGLE = 35f;
    private const float HIT_WINDOW = 2f;

    private static readonly Dictionary<string, float> _nextEvasive = new();
    private static readonly Dictionary<string, bool> _zigLeft = new();
    private static readonly Dictionary<string, float[]> _hits = new();

    /// <summary>BotHitByEnemyClass.GetHit: remember the last few hit times (desperate dive).</summary>
    public static void NoteHit(Player player)
    {
        if (player == null || Settings?.DesperateDive != true)
        {
            return;
        }
        if (!_hits.TryGetValue(player.ProfileId, out float[] times))
        {
            times = new float[10];
            _hits[player.ProfileId] = times;
        }
        int oldest = 0;
        for (int i = 1; i < times.Length; i++)
        {
            if (times[i] < times[oldest])
            {
                oldest = i;
            }
        }
        times[oldest] = Time.time;
    }

    private static int HitsRecently(Player player)
    {
        if (!_hits.TryGetValue(player.ProfileId, out float[] times))
        {
            return 0;
        }
        int n = 0;
        float since = Time.time - HIT_WINDOW;
        for (int i = 0; i < times.Length; i++)
        {
            if (times[i] > 0f && times[i] >= since)
            {
                n++;
            }
        }
        return n;
    }

    /// <summary>
    /// zzap 11-30 (user, INBOX #118): SeekCoverAction, every tick of a sprint under pressure (shot at in the last 2 s or the enemy
    /// in sight). Desperate (badly hurt / dying, or hit DesperateDiveHits times in 2 s): dive ahead out of the enemy's sight and
    /// go prone. Running away: slide on the way, alternating sides so a chain zig-zags. Rolled at most every 1.5 s.
    /// </summary>
    public static bool TryEvasiveMove(BotComponent bot, Vector3 threat, float coverDistance, string why)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || (!s.RetreatSlide && !s.DesperateDive) || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        if (!player.IsSprintEnabled)
        {
            return false;
        }
        string id = player.ProfileId;
        float now = Time.time;
        if (_nextEvasive.TryGetValue(id, out float next) && now < next)
        {
            return false;
        }
        _nextEvasive[id] = now + EVASIVE_ROLL_INTERVAL;
        if (s.DesperateDive && TryDesperateDive(bot, s, threat, why))
        {
            return true;
        }
        return s.RetreatSlide && TryRetreatSlide(bot, s, threat, coverDistance, why);
    }

    private static bool TryDesperateDive(BotComponent bot, AdvancedMovementSettings s, Vector3 threat, string why)
    {
        Player player = bot.Player;
        ETagStatus health = bot.Memory?.Health?.HealthStatus ?? ETagStatus.Healthy;
        int hits = HitsRecently(player);
        bool desperate = health == ETagStatus.BadlyInjured || health == ETagStatus.Dying || hits >= Mathf.RoundToInt(s.DesperateDiveHits);
        if (!desperate)
        {
            return false;
        }
        if (!CanLieDown(player))
        {
            Skip(bot, "desperateDive.cantProne", $"{health} hits2s={hits}, healing or prone disabled");
            return false;
        }
        if (!CanStart(player, true, bot))
        {
            return false;
        }
        Vector3 run = Flat(player.Velocity);
        Vector3 body = Flat(player.Transform.forward);
        Vector3 eye = threat + (Vector3.up * 1.5f);
        float total = DIVE_AIR_DISTANCE + DIVE_LAND_DISTANCE;
        Vector3 lane = Vector3.zero;
        bool landsInSight = false;
        // A landing out of the enemy's sight first; failing that (sim-H: 14 refusals, some at 7-10 hits in 2 s - user 11-30
        // "too strict") any open landing - lying flat still shrinks the target.
        for (int pass = 0; pass < 2 && lane == Vector3.zero; pass++)
        {
            for (int i = 0; i < DIVE_ANGLES.Length; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, DIVE_ANGLES[i], 0f) * run;
                if (Vector3.Angle(body, dir) > DIVE_MAX_BODY_ANGLE)
                {
                    continue;
                }
                Vector3 landing = player.Position + (dir * total);
                if (pass == 0 && !Physics.Linecast(eye, landing + (Vector3.up * 0.35f), LaneMask))
                {
                    continue;
                }
                if (LaneClear(player.Position, dir, total + 0.4f, dive: true) && ProneRoom(landing, dir))
                {
                    lane = dir;
                    landsInSight = pass == 1;
                    break;
                }
            }
        }
        if (lane == Vector3.zero)
        {
            Skip(bot, "desperateDive.noLane", $"{health} hits2s={hits}: no open lane within {DIVE_MAX_BODY_ANGLE:0} deg of the body with room to lie down");
            return false;
        }
        if (!Roll(bot, "advmove.desperateDive", s.TestModeAlways ? 100f : s.DesperateDiveChance))
        {
            return false;
        }
        Begin(bot, EKind.Dive, lane, DIVE_AIR_TIME, DIVE_AIR_DISTANCE, $"desperate {health} hits={hits} {why}{(landsInSight ? " landing-in-sight" : "")}");
        return true;
    }

    private static bool TryRetreatSlide(BotComponent bot, AdvancedMovementSettings s, Vector3 threat, float coverDistance, string why)
    {
        Player player = bot.Player;
        // the cover slide (TryCoverSlide) takes the last meters into cover
        if (coverDistance < SLIDE_MAX_DISTANCE + 2f || !CanStart(player, false))
        {
            return false;
        }
        Vector3 run = Flat(player.Velocity);
        Vector3 away = Flat(player.Position - threat);
        if (Vector3.Dot(run, away) < 0.5f)
        {
            return false; // not running away
        }
        string id = player.ProfileId;
        bool left = !_zigLeft.TryGetValue(id, out bool wasLeft) || !wasLeft;
        float side = left ? -RETREAT_ZIG_ANGLE : RETREAT_ZIG_ANGLE;
        Vector3 body = Flat(player.Transform.forward);
        // zzap 11-30 (user: too strict): wider zig (+-35 deg) and shorter lanes are tried too; a lane up to 60 deg off the body
        // turns the bot into it first.
        float wide = left ? -RETREAT_WIDE_ANGLE : RETREAT_WIDE_ANGLE;
        float[] tries = [side, -side, wide, -wide, 0f];
        Vector3 lane = Vector3.zero;
        float laneAngle = 0f;
        float length = RETREAT_SLIDE_DISTANCE;
        string shortTag = "";
        for (int i = 0; i < tries.Length; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, tries[i], 0f) * run;
            if (Vector3.Angle(body, dir) > TURN_MAX_ANGLE)
            {
                continue;
            }
            float l = RETREAT_SLIDE_DISTANCE;
            string tag = ShortenLane(player, dir, ref l);
            if (tag != null)
            {
                lane = dir;
                laneAngle = tries[i];
                length = l;
                shortTag = tag;
                break;
            }
        }
        if (lane == Vector3.zero)
        {
            Skip(bot, "retreatSlide.noLane", $"cover {coverDistance:0.0}m ({why}): no lane of {SLIDE_SHORT_MIN:0.0}m+ within {TURN_MAX_ANGLE:0} deg of the body");
            return false;
        }
        if (!Facing(bot, player, lane, "retreatSlide", $"cover {coverDistance:0.0}m ({why})"))
        {
            _nextEvasive[id] = Time.time + TURN_TIME + 0.05f; // try again right after the turn
            return false;
        }
        if (!Roll(bot, "advmove.retreatSlide", s.TestModeAlways ? 100f : s.RetreatSlideChance))
        {
            return false;
        }
        _zigLeft[id] = laneAngle < 0f || (laneAngle == 0f && left);
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Begin(bot, EKind.Slide, lane, time, length, "retreat " + why + shortTag);
        return true;
    }

    /// <summary>Healing, or a condition that forbids lying down: a dive would end crouched or standing, not prone.</summary>
    /// <summary>
    /// True when look and body are within SLIDE_MAX_AIM_ANGLE of the slide. 30-60 deg off: the steering turns the bot into it
    /// for up to TURN_TIME (TryGetMoveLook) and the caller tries again next tick; past that, a refusal.
    /// </summary>
    private static bool Facing(BotComponent bot, Player player, Vector3 dir, string kind, string detail)
    {
        float look = Vector3.Angle(Flat(player.LookDirection), dir);
        float body = Vector3.Angle(Flat(player.Transform.forward), dir);
        if (look <= SLIDE_MAX_AIM_ANGLE && body <= SLIDE_MAX_AIM_ANGLE)
        {
            _turns.Remove(player);
            return true;
        }
        float now = Time.time;
        if (look <= TURN_MAX_ANGLE && body <= TURN_MAX_ANGLE)
        {
            if (_turns.TryGetValue(player, out Turn turn))
            {
                if (now <= turn.Until)
                {
                    turn.Dir = dir;
                    _turns[player] = turn;
                    return false;
                }
                if (now <= turn.Until + 1f)
                {
                    Skip(bot, kind + ".turnFailed", $"{detail}, still look {look:0} body {body:0} deg off after {TURN_TIME:0.0}s");
                    return false;
                }
            }
            _turns[player] = new Turn { Dir = dir, Until = now + TURN_TIME };
            Skip(bot, kind + ".turn", $"{detail}, look {look:0} body {body:0} deg off - turning into the slide");
            return false;
        }
        Skip(bot, kind + ".off", $"{detail}, look {look:0} body {body:0} deg off > {TURN_MAX_ANGLE:0}");
        return false;
    }

    /// <summary>
    /// The full lane is clear: "" (length kept). Blocked further on but clear for at least SLIDE_SHORT_MIN: length cut to the
    /// clear part and " short N m". Otherwise null.
    /// </summary>
    private static string ShortenLane(Player player, Vector3 dir, ref float length)
    {
        Vector3 pos = player.Position;
        if (LaneClear(pos, dir, length + 0.3f))
        {
            return "";
        }
        float clear = ClearLength(pos, dir, length + 0.3f) - 0.4f;
        if (clear < SLIDE_SHORT_MIN || !LaneClear(pos, dir, clear + 0.2f))
        {
            return null;
        }
        float planned = length;
        length = Mathf.Min(length, clear);
        return $" short {length:0.0}/{planned:0.0}m";
    }

    /// <summary>How far along dir the slide lane (LaneClear's tests) is open, up to max.</summary>
    private static float ClearLength(Vector3 pos, Vector3 dir, float max)
    {
        int mask = LaneMask;
        float limit = max;
        if (Physics.SphereCast(pos + (Vector3.up * 0.5f), LANE_RADIUS, dir, out RaycastHit k, max, mask))
        {
            limit = Mathf.Min(limit, k.distance);
        }
        if (Physics.SphereCast(pos + (Vector3.up * 1.1f), LANE_RADIUS, dir, out RaycastHit c, max, mask))
        {
            limit = Mathf.Min(limit, c.distance);
        }
        if (NavMesh.Raycast(pos, pos + (dir * max), out NavMeshHit nav, NavMesh.AllAreas))
        {
            limit = Mathf.Min(limit, Flatten(nav.position - pos).magnitude);
        }
        for (float d = 0.5f; d <= limit + 0.01f; d += 0.5f)
        {
            Vector3 probe = pos + (dir * d) + (Vector3.up * 1f);
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 1f + GROUND_TOLERANCE + 0.2f, mask) || Mathf.Abs(hit.point.y - pos.y) > GROUND_TOLERANCE)
            {
                limit = d - 0.5f;
                break;
            }
        }
        return limit;
    }

    private static bool CanLieDown(Player player)
    {
        MovementContext mc = player.MovementContext;
        return mc != null
            && !mc.PhysicalConditionIs(EPhysicalCondition.UsingMeds)
            && !mc.PhysicalConditionIs(EPhysicalCondition.HealingLegs)
            && !mc.PhysicalConditionIs(EPhysicalCondition.ProneDisabled);
    }

    // ---------------- shared ----------------

    private static bool CanStart(Player player, bool dive, BotComponent bot = null)
    {
        if (_moves.ContainsKey(player) || _bodyUntil.ContainsKey(player))
        {
            return false;
        }
        if (_nextAllowed.TryGetValue(player.ProfileId, out float next) && Time.time < next)
        {
            return false;
        }
        var mc = player.MovementContext;
        if (mc == null || !mc.IsGrounded || player.IsInPronePose || player.HealthController?.IsAlive != true)
        {
            return false;
        }
        // zzap 11-30 (user review of in-game GIFs: Tagilla's body looked broken): bots with their own animations or gimmicks
        // never get these clips (infected, Killa, Tagilla - hard rule); every other bot type has its own on/off in the
        // settings page (bosses, cultists and other special bots off by default).
        string category = RoleCategory(player);
        if (!RoleAllowed(category))
        {
            Skip(bot, (dive ? "dive.role." : "slide.role.") + category, $"bot type '{category}' switched off", player);
            return false;
        }
        // Meds out or being used (sim-H w001: a dying bot dove with the first-aid kit in its hands, decision FirstAid) - no slide/dive
        // in the middle of healing (user 11-30 "막고").
        if (player.HandsController is IMedsController || player.AIData?.BotOwner?.Medecine?.Using == true)
        {
            Skip(bot, dive ? "dive.meds" : "slide.meds", "meds in hands / healing", player);
            return false;
        }
        if (player.Velocity.magnitude < MIN_MOVE_SPEED)
        {
            Skip(bot, dive ? "dive.tooSlow" : "slide.tooSlow", $"speed {player.Velocity.magnitude:0.0} < {MIN_MOVE_SPEED:0.0} m/s", player);
            return false;
        }
        return true;
    }

    private static bool Roll(BotComponent bot, string name, float chance)
    {
        bool hit = UnityEngine.Random.Range(0f, 100f) < chance;
        TacticDiagnostics.CountRoll(name, chance, hit);
        // zzap 11-30 (user: the sim journal must say why a move did or did not happen, so a scene never has to be re-measured)
        if (!hit && RaidJournal.IsOpen)
        {
            RaidJournal.Line($"[AdvMove] {bot?.Player?.Profile?.Nickname} roll {name} {chance:0}% miss {Context(bot, Vector3.zero)}");
        }
        return hit;
    }

    private static readonly Dictionary<string, float> _skipLogged = new();
    private const float SKIP_LOG_INTERVAL = 4f;

    /// <summary>
    /// zzap 11-30 (user): a refused slide/dive is counted (TacticDiagnostics) and written to the sim journal with the reason and the
    /// bot's situation - at most once per 4 s per bot and reason, so a sprint that fails the same check every tick stays one line.
    /// </summary>
    private static void Skip(BotComponent bot, string reason, string detail, Player player = null)
    {
        TacticDiagnostics.Count("advmove." + reason);
        if (!RaidJournal.IsOpen)
        {
            return;
        }
        player ??= bot?.Player;
        if (player == null)
        {
            return;
        }
        string key = player.ProfileId + "|" + reason;
        float now = Time.time;
        if (_skipLogged.TryGetValue(key, out float last) && now - last < SKIP_LOG_INTERVAL)
        {
            return;
        }
        _skipLogged[key] = now;
        RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} skip {reason}: {detail} {Context(bot, Vector3.zero)}");
    }

    /// <summary>The bot's situation for the journal: what SAIN decided, the enemy, pressure, health, motion and body/look vs the move.</summary>
    private static string Context(BotComponent bot, Vector3 dir)
    {
        try
        {
            Player player = bot?.Player;
            if (player == null)
            {
                return "";
            }
            var sb = new System.Text.StringBuilder(160);
            sb.Append("| pers=").Append(bot.Info?.Personality);
            var d = bot.Decision;
            if (d != null)
            {
                sb.Append(" dec=").Append(d.CurrentCombatDecision);
                if (d.CurrentSquadDecision.ToString() != "None") sb.Append('/').Append(d.CurrentSquadDecision);
                if (d.CurrentSelfDecision.ToString() != "None") sb.Append('/').Append(d.CurrentSelfDecision);
            }
            Enemy enemy = bot.GoalEnemy;
            if (enemy != null)
            {
                sb.Append(" enemy=").Append(enemy.EnemyName).Append(' ').Append(enemy.RealDistance.ToString("0.0")).Append("m vis=").Append(enemy.IsVisible ? 1 : 0);
            }
            var memory = bot.BotOwner?.Memory;
            float fire = memory != null && memory.UnderFireTime > 0f ? Time.time - memory.UnderFireTime : -1f;
            sb.Append(" shotAt=").Append(fire < 0f || fire > 30f ? "-" : fire.ToString("0.0") + "s");
            sb.Append(" hp=").Append(bot.Memory?.Health?.HealthStatus).Append(" hits2s=").Append(HitsRecently(player));
            sb.Append(" v=").Append(Flat2(player.Velocity).magnitude.ToString("0.0"));
            sb.Append(" sprint=").Append(player.IsSprintEnabled ? 1 : 0);
            sb.Append(" pose=").Append((player.MovementContext?.PoseLevel ?? 1f).ToString("0.00"));
            if (dir != Vector3.zero)
            {
                sb.Append(" body=").Append(Vector3.SignedAngle(Flat(player.Transform.forward), dir, Vector3.up).ToString("0"));
                sb.Append(" look=").Append(Vector3.SignedAngle(Flat(player.LookDirection), dir, Vector3.up).ToString("0"));
            }
            sb.Append(" hands=").Append(player.HandsController?.GetType().Name ?? "-");
            if (Settings?.TestModeAlways == true) sb.Append(" TEST100");
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return "| context error " + ex.Message;
        }
    }

    private static Vector3 Flat2(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    /// <summary>Bot type group for the per-type switches (role name of WildSpawnType; "blocked" = never).</summary>
    private static string RoleCategory(Player player)
    {
        string role;
        try
        {
            role = player.Profile?.Info?.Settings?.Role.ToString();
        }
        catch
        {
            return "blocked";
        }
        if (string.IsNullOrEmpty(role))
        {
            return "blocked";
        }
        role = role.ToLowerInvariant();
        // own animations / gimmicks: infected (incl. zombie Tagilla), Killa's slide, Tagilla's hammer (incl. Labyrinth agro)
        if (role.StartsWith("infected") || role.StartsWith("bosskilla") || role.StartsWith("bosstagilla"))
        {
            return "blocked";
        }
        if (role == "pmcbot")
        {
            return "raider";
        }
        if (role.StartsWith("pmc"))
        {
            return "pmc";
        }
        if (role == "exusec")
        {
            return "rogue";
        }
        if (role == "assault" || role == "assaultgroup" || role == "cursedassault")
        {
            return "scav";
        }
        if (role.StartsWith("follower") || role == "tagillahelperagro")
        {
            return "follower";
        }
        if (role.StartsWith("boss"))
        {
            return "boss";
        }
        if (role.StartsWith("sectant"))
        {
            return "cultist";
        }
        return "other";
    }

    private static bool RoleAllowed(string category)
    {
        var settings = Settings;
        if (settings == null)
        {
            return false;
        }
        return category switch
        {
            "pmc" => settings.AllowPmc,
            "scav" => settings.AllowScav,
            "raider" => settings.AllowRaider,
            "rogue" => settings.AllowRogue,
            "follower" => settings.AllowFollowers,
            "boss" => settings.AllowBosses,
            "cultist" => settings.AllowCultists,
            "other" => settings.AllowOtherSpecial,
            _ => false,
        };
    }

    /// <summary>Open lane: nothing at knee or chest height (with body width), walkable all the way, flat ground under every meter.</summary>
    // zzap 11-30 (user review: a dive hit an object and the bot flew off): the lane missed low-poly player colliders and
    // anything above the chest, while a dive rises to ~1.9 m. Check the player-collision layers too, and head height.
    private static int LaneMask => LayersMaskController.HighPolyWithTerrainMask | LayersMaskController.PlayerStaticCollisionsMask;

    private static bool LaneClear(Vector3 pos, Vector3 dir, float distance, bool dive = false)
    {
        int mask = LaneMask;
        Vector3 knee = pos + (Vector3.up * 0.5f);
        Vector3 chest = pos + (Vector3.up * 1.1f);
        if (Physics.SphereCast(knee, LANE_RADIUS, dir, out _, distance, mask) || Physics.SphereCast(chest, LANE_RADIUS, dir, out _, distance, mask))
        {
            return false;
        }
        if (dive && Physics.SphereCast(pos + (Vector3.up * 1.7f), LANE_RADIUS + 0.1f, dir, out _, distance, mask))
        {
            return false;
        }
        if (NavMesh.Raycast(pos, pos + (dir * distance), out _, NavMesh.AllAreas))
        {
            return false;
        }
        for (float d = 1f; d <= distance + 0.01f; d += 1f)
        {
            Vector3 probe = pos + (dir * Mathf.Min(d, distance)) + (Vector3.up * 1f);
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 1f + GROUND_TOLERANCE + 0.2f, mask))
            {
                return false;
            }
            if (Mathf.Abs(hit.point.y - pos.y) > GROUND_TOLERANCE)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Room to lie down at the landing spot, in the dive direction (the game's own prone test needs about 1.7 m along the
    /// body, front plus back, at knee height). Without it the game refuses prone and the bot ended a dive crouched
    /// (2026-11-30 camera check: 3 of 6 dives).
    /// </summary>
    private static bool ProneRoom(Vector3 landing, Vector3 dir)
    {
        int mask = LaneMask;
        Vector3 knee = landing + (Vector3.up * 0.4f);
        float front = Physics.SphereCast(knee, 0.25f, dir, out RaycastHit hf, 1.3f, mask) ? hf.distance : 1.55f;
        float back = Physics.SphereCast(knee, 0.25f, -dir, out RaycastHit hb, 1.3f, mask) ? hb.distance : 1.55f;
        return front >= 0.5f && front + back >= 1.8f;
    }

    private static void Begin(BotComponent bot, EKind kind, Vector3 dir, float time, float distance, string why = null, bool trackEnemy = false)
    {
        Player player = bot.Player;
        // The situation as it was when SAIN chose the move - before the clip and Mover.Stop() turn the sprint off (sim-H: every START said sprint=0).
        string context = RaidJournal.IsOpen ? Context(bot, dir) : null;
        _turns.Remove(player);
        string suffix = Suffix(player, dir, kind == EKind.Dive);
        bool ok;
        if (kind == EKind.Dive)
        {
            ok = AdvancedMovementInterop.Play(player, "dive_in_" + suffix, false, 0.08f) && AdvancedMovementInterop.Then(player, "dive_loop_" + suffix, true);
        }
        else
        {
            try
            {
                bot.BotOwner?.SetPose(0f);
            }
            catch { }
            ok = AdvancedMovementInterop.Play(player, "slide_" + suffix);
        }
        if (!ok)
        {
            return;
        }
        try
        {
            player.EnableSprint(false);
        }
        catch { }
        // zzap 11-30 (user review: the same straight slide looked seated in one clip and lying flat in another, a dive stood on
        // its hands): the mod's clips are made over a crouched, idle body - that is how it poses a player (pose 0, animator
        // base layer reset to idle). The bots kept their standing run / reload base underneath (pose stayed 1.0 in every
        // filmed slide), and what showed depended on that base. Give them the same base.
        SetMoveBase(player);
        try
        {
            bot.BotOwner?.Mover?.SetPose(0f); // AdvMoveBotPosePatch keeps it there until the move ends
        }
        catch { }
        // ...and stop the bot's path: EFT's BotMover pulls a bot that leaves its path back to the last linked point (more
        // than 0.3 m off) and re-links an off-mesh bot to the navmesh every 0.3 s - both yanked dives back (w001: 1 m of 3).
        try
        {
            bot.BotOwner?.Mover?.Stop();
        }
        catch { }
        var move = new Move
        {
            Player = player,
            Bot = bot,
            Kind = kind,
            Direction = dir,
            Suffix = suffix,
            Started = Time.time,
            Phase = 0,
            PhaseStarted = Time.time,
            PhaseTime = time,
            PhaseDistance = distance,
            StartPos = player.Position,
            PhaseOrigin = player.Position,
            LookDirection = Flat(player.Transform.forward),
            TrackEnemy = trackEnemy,
        };
        _moves[player] = move;
        _bodyUntil[player] = float.MaxValue;
        string what = kind == EKind.Dive ? "dive" : "slide";
        TacticDiagnostics.Count($"advmove.{what}.started");
        try
        {
            MoveStarted?.Invoke(player, kind == EKind.Dive, dir);
        }
        catch { }
        if (RaidJournal.IsOpen)
        {
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {what} {suffix} START why={why ?? "-"} wall={DateTime.Now:HH:mm:ss.fff} at {RaidJournal.Pos(player.Position)} {distance:0.0}m {context}");
        }
        if (Settings?.TestModeAlways == true)
        {
            Logger.LogWarning($"[AdvMove] test: {player.Profile?.Nickname} {what}_{suffix} start v={player.Velocity.magnitude:0.0} pose={player.MovementContext?.PoseLevel:0.00} state={player.MovementContext?.CurrentState?.Name} {distance:0.0}m{(why != null ? " why=" + why : "")}");
        }
    }

    private static void GoProne(BotComponent bot, Player player)
    {
        try
        {
            bot?.Mover?.Prone?.SetProne(true);
            MovementContext mc = player.MovementContext;
            if (!mc.IsInPronePose && mc.CurrentState is MovementState state)
            {
                state.Prone();
            }
        }
        catch { }
    }

    private static void SetMoveBase(Player player)
    {
        try
        {
            MovementContext mc = player.MovementContext;
            mc.SetPoseLevel(0f, true);
            if (mc.States.TryGetValue(EPlayerState.Idle, out BaseMovementState idle) && idle != null)
            {
                mc.PlayerAnimator?.Animator?.Play(idle.AnimatorStateHash, 0, 0f);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[AdvMove] move base pose failed: {ex.Message}");
        }
    }

    /// <summary>
    /// While a bot slides or dives: the direction it should look - where its body faced when the move started (see SLIDE_MAX_AIM_ANGLE).
    /// SAINSteeringClass.TickPlayerSteering uses it in place of its own target.
    /// </summary>
    public static bool TryGetMoveLook(Player player, out Vector3 look)
    {
        if (player != null && _moves.TryGetValue(player, out Move move))
        {
            if (move.TrackEnemy)
            {
                look = Vector3.zero;
                return false;
            }
            look = move.LookDirection;
            return true;
        }
        // turning into a slide (Facing)
        if (player != null && _turns.TryGetValue(player, out Turn turn) && Time.time <= turn.Until)
        {
            look = turn.Dir;
            return true;
        }
        look = Vector3.zero;
        return false;
    }

    /// <summary>Every frame (SAINPlugin.Update).</summary>
    public static void Tick()
    {
        if (_moves.Count == 0 && _bodyUntil.Count == 0 && _holdProneUntil.Count == 0 && _afterDive.Count == 0)
        {
            return;
        }
        float now = Time.time;
        if (_holdProneUntil.Count > 0)
        {
            _scratch.Clear();
            foreach (var pair in _holdProneUntil)
            {
                if (pair.Key == null || now > pair.Value || pair.Key.HealthController?.IsAlive != true)
                {
                    _scratch.Add(pair.Key);
                }
                else
                {
                    _holdBots.TryGetValue(pair.Key, out BotComponent holdBot);
                    GoProne(holdBot, pair.Key);
                }
            }
            foreach (Player player in _scratch)
            {
                if (player != null && player.HealthController?.IsAlive == true)
                {
                    _holdBots.TryGetValue(player, out BotComponent heldBot);
                    _afterDive[player] = new AfterDive { Bot = heldBot, Start = now, Until = now + AFTER_DIVE_WATCH };
                }
                _holdProneUntil.Remove(player);
                _holdBots.Remove(player);
            }
        }
        if (_afterDive.Count > 0)
        {
            WatchAfterDive(now);
        }
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);

        if (_moves.Count > 0)
        {
            _scratch.Clear();
            _scratch.AddRange(_moves.Keys);
            foreach (Player player in _scratch)
            {
                Move move = _moves[player];
                if (player == null || player.HealthController?.IsAlive != true || !AdvancedMovementInterop.BotMotionReady)
                {
                    // zzap 12-01 (sim-K: two "aborted" lines with no reason - both bots were killed mid-slide): say why.
                    Finish(move, false, player == null ? "player gone" : player.HealthController?.IsAlive != true ? "died" : "mod link off");
                    continue;
                }
                try
                {
                    Step(move, now, dt);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[AdvMove] move step failed for {player.Profile?.Nickname}: {ex.Message}");
                    Finish(move, false, "step failed: " + ex.Message);
                }
            }
        }

        if (_bodyUntil.Count > 0)
        {
            _scratch.Clear();
            foreach (var pair in _bodyUntil)
            {
                if (pair.Key == null || now > pair.Value)
                {
                    _scratch.Add(pair.Key);
                }
            }
            foreach (Player player in _scratch)
            {
                _bodyUntil.Remove(player);
                if (player != null)
                {
                    AdvancedMovementInterop.Stop(player);
                }
            }
        }
    }

    private static void Step(Move move, float now, float dt)
    {
        Player player = move.Player;
        if (player.MovementContext.PoseLevel > 0.05f)
        {
            player.MovementContext.SetPoseLevel(0f, true);
        }
        if (move.Kind == EKind.Slide && !move.UprightChecked && now - move.Started >= SLIDE_UPRIGHT_CHECK)
        {
            move.UprightChecked = true;
            float head = HeadHeight(player);
            if (head > SLIDE_UPRIGHT_HEAD)
            {
                TacticDiagnostics.Count("advmove.slide.upright");
                if (RaidJournal.IsOpen)
                {
                    RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} slide dropped: still upright after {SLIDE_UPRIGHT_CHECK:0.00}s (head {head:0.00}m > {SLIDE_UPRIGHT_HEAD:0.0}m) {Context(move.Bot, move.Direction)}");
                }
                if (Settings?.TestModeAlways == true)
                {
                    Logger.LogWarning($"[AdvMove] test: {player.Profile?.Nickname} slide upright head={head:0.00}m - dropped");
                }
                Finish(move, false, "upright");
                return;
            }
        }
        float u = Mathf.Clamp01((now - move.PhaseStarted) / move.PhaseTime);
        bool airborne = move.Kind == EKind.Dive && move.Phase == 0;
        // Dive take-off: even speed with an arc. Slide and landing: decelerating (ease-out).
        float d = move.Blocked ? move.Done : airborne ? move.PhaseDistance * u : move.PhaseDistance * (1f - ((1f - u) * (1f - u)));
        float h = airborne ? DIVE_ARC_HEIGHT * Mathf.Sin(Mathf.PI * u) : 0f;
        // Closed loop on the ground (zzap 11-30, in-game filming): a bot still carries its run's inertia, which EFT adds on top
        // of this push, so an open-loop push of the planned distance overshot cover by 1-1.5 m (start speed 9.6-10.3 m/s instead
        // of 7.3) and the bot then walked back to the cover point. Push only the gap between the planned and the real progress
        // along the direction - a negative gap holds the bot back on the plan - so it ends where the plan ends.
        float progress = Vector3.Dot(Flatten(player.Position - move.PhaseOrigin), move.Direction);
        float plannedStep = d - move.Done;
        // Per frame: at most twice the planned step forward (no lunge after a slow start), at most 0.1 m back (no snap).
        float gap = move.Blocked ? 0f : Mathf.Clamp(d - progress, -0.1f, Mathf.Max(0f, plannedStep) * 2f + 0.02f);
        Vector3 motion = (move.Direction * gap) + (Vector3.up * (h - move.Height));
        move.Done = d;
        move.Height = h;
        if (motion.sqrMagnitude > 0.000001f)
        {
            Vector3 before = player.Position;
            player.MovementContext.DirectApplyMotion(motion, dt);
            Vector3 after = player.Position;
            float step = new Vector2(after.x - before.x, after.z - before.z).magnitude;
            move.Moved += step;
            // Blocked: the push asked for a real forward step and the bot hardly moved (a wall, not the plan holding it back).
            float forward = Vector3.Dot(Flatten(after - before), move.Direction);
            if (now - move.Started > 0.15f && gap > 0.01f && plannedStep > 0.01f && forward < 0.3f * Mathf.Min(gap, plannedStep * 2f))
            {
                move.Blocked = true;
                TacticDiagnostics.Count(move.Kind == EKind.Dive ? "advmove.dive.blocked" : "advmove.slide.blocked");
            }
        }

        if (move.Kind == EKind.Slide && !move.Released && u >= SLIDE_RELEASE_FRACTION)
        {
            AdvancedMovementInterop.Release(player, 0f);
            move.Released = true;
        }

        if (u < (move.Kind == EKind.Slide ? SLIDE_END_FRACTION : 1f) && !(move.Blocked && !airborne))
        {
            return;
        }
        if (move.Kind == EKind.Dive && move.Phase == 0)
        {
            // Land: belly slide, then prone.
            AdvancedMovementInterop.Play(player, "dive_out_" + move.Suffix, false, 0.08f);
            move.Phase = 1;
            move.PhaseStarted = now;
            move.PhaseTime = DIVE_LAND_TIME;
            move.PhaseDistance = move.Blocked ? 0f : DIVE_LAND_DISTANCE;
            move.Done = 0f;
            move.Height = 0f;
            move.Blocked = false;
            move.PhaseOrigin = player.Position;
            // zzap 11-30 (user: after a dive the body sat up, then lay down - "flops"): EFT's prone transition runs from a crouch
            // and takes ~0.4 s. Started only when the landing ended, it showed as sit-then-lie once the clip let go; started at
            // touch-down it plays under the landing clip, and the body is already down when the clip is released.
            GoProne(move.Bot, player);
            return;
        }
        Finish(move, true);
    }

    private static void Finish(Move move, bool normal, string reason = null)
    {
        Player player = move.Player;
        _moves.Remove(player);
        if (player == null)
        {
            _bodyUntil.Remove(player);
            return;
        }
        AdvancedMovementSettings s = Settings;
        _nextAllowed[player.ProfileId] = Time.time + (s == null ? 12f : s.TestModeAlways ? TEST_COOLDOWN : s.CooldownSeconds);
        // Re-link to the navmesh where the move ended, so BotMover doesn't pull the bot back to where it started.
        try
        {
            move.Bot?.BotOwner?.Mover?.SetPlayerToNavMesh(player.Position);
        }
        catch { }
        if (move.Kind == EKind.Dive)
        {
            if (normal)
            {
                // zzap 11-30 (filming: IsInPronePose stayed false after every dive - the lying body was only the clip's tail, and
                // the bot stood up as it faded): SAIN's lay flag alone doesn't put EFT's body down. Go prone through the movement
                // state, the way the mod does it for a player, and hold it (Tick).
                GoProne(move.Bot, player);
                _holdProneUntil[player] = Time.time + DIVE_PRONE_HOLD;
                _holdBots[player] = move.Bot;
            }
            AdvancedMovementInterop.Release(player, normal ? DIVE_PRONE_HANDOVER : 0f);
        }
        else if (!move.Released)
        {
            AdvancedMovementInterop.Release(player, 0f);
        }
        // A dive's clip is stopped while the body is still held prone (hold 1.4 s): stopped 0.2 s into EFT's stand-up
        // (old BODY_TAIL 1.6 s) it cut into the get-up animation (sim-H w011 shaking).
        _bodyUntil[player] = Time.time + (move.Kind == EKind.Dive && normal ? Mathf.Min(BODY_TAIL, DIVE_PRONE_HOLD - 0.2f) : BODY_TAIL);
        string what = move.Kind == EKind.Dive ? "dive" : "slide";
        TacticDiagnostics.Count($"advmove.{what}.{(normal ? "done" : "aborted")}");
        if (s?.TestModeAlways == true)
        {
            Vector3 flat = player.Position - move.StartPos;
            flat.y = 0f;
            Logger.LogWarning($"[AdvMove] test: {player.Profile?.Nickname} {what} {(normal ? "done" : "aborted")} {Time.time - move.Started:0.00}s moved={move.Moved:0.0}m net={flat.magnitude:0.0}m blocked={move.Blocked} pose={player.MovementContext?.PoseLevel:0.00} prone={player.IsInPronePose} head={HeadHeight(player):0.00}m");
        }
        if (RaidJournal.IsOpen)
        {
            Vector3 net = player.Position - move.StartPos;
            net.y = 0f;
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {what} {(normal ? "done" : "aborted")}{(reason != null ? " (" + reason + ")" : "")} {Time.time - move.Started:0.00}s moved={move.Moved:0.0}m net={net.magnitude:0.0}m blocked={move.Blocked} prone={player.IsInPronePose} head={HeadHeight(player):0.00}m pose={player.MovementContext?.PoseLevel:0.00}");
        }
    }

    /// <summary>Head bone height above the feet (standing ~1.6 m, crouched slide ~1 m); 0 if unknown.</summary>
    private static float HeadHeight(Player player)
    {
        try
        {
            Transform head = player.PlayerBones?.Head?.Original;
            return head != null ? head.position.y - player.Position.y : 0f;
        }
        catch
        {
            return 0f;
        }
    }

    private static Vector3 Flatten(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }

    /// <summary>Clip suffix (numpad direction relative to the body): dive 8 (it only goes where the body faces), slide 7/9 (bots skip the lying slide_8).</summary>
    private static string Suffix(Player player, Vector3 dir, bool dive)
    {
        float angle = Vector3.SignedAngle(Flat(player.Transform.forward), Flat(dir), Vector3.up);
        float abs = Mathf.Abs(angle);
        if (!dive)
        {
            // zzap 11-30 (user review, "lying slide" in C-w002 / F-w001): the mod's straight clip slide_8 is a feet-first slide
            // lying on the back - every filmed slide_8 lay flat, every slide_7/9 was a low one-knee slide. Bots use the knee
            // clips only; a straight slide takes the one on the side the body is already turned to.
            return angle < 0f ? "7" : "9";
        }
        // dives go only where the body faces (DIVE_MAX_BODY_ANGLE)
        return "8";
    }
}
