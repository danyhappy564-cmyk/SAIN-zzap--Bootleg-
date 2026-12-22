using SAIN.Helpers;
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
    /// <summary>zzap 12-01 (user: "a nearly dead bot lying there under fire just dies"): under fire the bot lies only this long,
    /// then gets up and runs on to its cover.</summary>
    private const float DIVE_PRONE_HOLD_UNDER_FIRE = 0.5f;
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

    /// <summary>Experiment switch (env SAIN_ADVMOVE_BODYCHECK=log): bots failing AdvMoveBodyCheck still move, only logged.</summary>
    private static readonly bool BODY_CHECK_LOG_ONLY = Environment.GetEnvironmentVariable("SAIN_ADVMOVE_BODYCHECK") == "log";
    /// <summary>Experiment switch (env SAIN_ADVMOVE_TWISTCHECK=log): bots the twist check flags still move, only logged.</summary>
    private static readonly bool TWIST_CHECK_LOG_ONLY = Environment.GetEnvironmentVariable("SAIN_ADVMOVE_TWISTCHECK") == "log";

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

        /// <summary>Desperate dive under fire: short prone hold (DIVE_PRONE_HOLD_UNDER_FIRE).</summary>
        public bool QuickRise;

        /// <summary>Corner slide with the slide jump shot rolled: jump out of it when it ends normally (JumpOut).</summary>
        public bool JumpOut;

        // zzap 12-01: how the body really looked during the move, for the journal (crouched glide = head never below ~0.9 m,
        // twisted = head below the pelvis).
        public float HeadMin = 9f;
        public float HeadOverPelvisMin = 9f;
        public float HeadAt03 = -1f;
        public string Clip = "?";
        public string StartDetail;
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

    /// <summary>Why the move that raised MoveStarted was started ("cover ...", "corner ...", "landing ..."), set just before the event.</summary>
    public static string LastMoveWhy { get; private set; }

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
        AdvMoveBodyCheck.Reset();
        _badBody.Clear();
        _jumpCarry.Clear();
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
    public static bool TryCoverSlide(BotComponent bot, object coverKey, Vector3 coverPosition, string why = null, bool faceOff = false)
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
        if (!Roll(bot, faceOff ? "advmove.slide.faceOff" : "advmove.slide", s.TestModeAlways ? 100f : Mathf.Min(100f, s.CoverSlideChance * (faceOff ? 2f : 1f))))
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
    private const float RUSH_SLIDE_MIN_SPEED = 4f;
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
        // zzap 12-01 (user chose "rush a little wider": 0 rush slides in 7 test raids - the rushers had mostly stopped sprinting
        // by the time they saw the enemy): sprinting, or running at RUSH_SLIDE_MIN_SPEED+ (not slower - a slide from a walk is
        // pushed up to speed and looks like a lunge).
        if ((!player.IsSprintEnabled && player.Velocity.magnitude < RUSH_SLIDE_MIN_SPEED) || !CanStart(player, false, bot))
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
        if (!Roll(bot, "advmove.rushSlide", s.TestModeAlways ? 100f : FastBonus(player, s.RushSlideChance)))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Begin(bot, EKind.Slide, dir, time, length, $"rush at {enemy.EnemyName} {distance:0.0}m{shortTag}", trackEnemy: true);
        return true;
    }

    // ---------------- sprint slide shot at a rush jump (12-02) ----------------

    /// <summary>Not slower: below this a slide is pushed up to speed and reads as a lunge, not a leap.</summary>
    private const float SPRINT_SLIDE_MIN_SPEED = 3f;
    /// <summary>12-01 GIF #15: at 5-6 m/s the sprint stride's flight phase makes the slide read as a leap into it.</summary>
    private const float SPRINT_SLIDE_FAST = 5f;
    private const float SPRINT_SLIDE_FAST_BONUS = 1.3f;
    private const float SPRINT_SLIDE_MAX_ENEMY = 30f;

    /// <summary>A fast sprint (SPRINT_SLIDE_FAST+) makes the leap look, so it gets a larger share.</summary>
    private static float FastBonus(Player player, float chance)
    {
        return Flat2(player.Velocity).magnitude >= SPRINT_SLIDE_FAST ? Mathf.Min(100f, chance * SPRINT_SLIDE_FAST_BONUS) : chance;
    }

    /// <summary>
    /// zzap 12-02 (user: "기존 점프샷도 되고 질주 점프 슬라이딩 샷도 되게 ... 두 가지 범위로"): RushEnemyAction, at the moment a
    /// rushing bot would jump - a jump shot at an enemy in front of it (enemyInSight) or a jump around the path's last corner
    /// before the enemy - it may instead sprint-slide (12-01 GIF #15: a leap into a slide), aiming and firing the whole way
    /// (TrackEnemy). False = the jump goes ahead as before. Rolled at each jump moment (the rush's 3 s jump timer).
    /// Lanes: the one the bot looks along first (at the enemy when in sight / the path after the corner), then its run line.
    /// No turning into it - a jump moment is one tick, the jump is the fallback.
    /// </summary>
    public static bool TrySprintSlideShot(BotComponent bot, Enemy enemy, bool enemyInSight, Vector3? lineHint = null)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.SprintSlideShot || enemy == null || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        float speed = Flat2(player.Velocity).magnitude;
        if (speed < SPRINT_SLIDE_MIN_SPEED)
        {
            Skip(bot, "sprintSlide.tooSlow", $"{speed:0.0} m/s at a rush jump");
            return false;
        }
        if (!CanStart(player, false, bot))
        {
            return false;
        }
        Vector3? target = enemyInSight ? enemy.EnemyPosition : enemy.KnownPlaces.LastKnownPosition;
        if (target == null)
        {
            return false;
        }
        Vector3 to = target.Value - player.Position;
        float vertical = Mathf.Abs(to.y);
        to.y = 0f;
        float distance = to.magnitude;
        if (vertical > 1.5f || distance > SPRINT_SLIDE_MAX_ENEMY || distance < RUSH_SLIDE_STOP_SHORT + SLIDE_SHORT_MIN)
        {
            Skip(bot, "sprintSlide.range", $"enemy {distance:0.0}m, {vertical:0.0}m up/down");
            return false;
        }
        Vector3 run = Flat(player.Velocity);
        Vector3 first = enemyInSight ? to / distance : (lineHint != null ? Flat(lineHint.Value) : run);
        Vector3 dir = Vector3.zero;
        float length = 0f;
        string shortTag = null;
        string refused = "";
        foreach (Vector3 candidate in new[] { first, run })
        {
            if (Vector3.Angle(run, candidate) > CORNER_SLIDE_RUN_ANGLE)
            {
                refused += $" {(candidate == run ? "run" : "line")}:{Vector3.Angle(run, candidate):0}deg-off-run";
                continue;
            }
            float look = Vector3.Angle(Flat(player.LookDirection), candidate);
            float body = Vector3.Angle(Flat(player.Transform.forward), candidate);
            if (look > SLIDE_MAX_AIM_ANGLE || body > SLIDE_MAX_AIM_ANGLE)
            {
                refused += $" {(candidate == run ? "run" : "line")}:look{look:0}/body{body:0}";
                continue;
            }
            // stop short of the enemy on a lane that points at him
            float along = Vector3.Dot(to, candidate);
            float l = along > 0f && Vector3.Angle(to, candidate) < 30f ? Mathf.Min(SLIDE_MAX_DISTANCE, along - RUSH_SLIDE_STOP_SHORT) : SLIDE_MAX_DISTANCE;
            if (l < SLIDE_SHORT_MIN)
            {
                refused += $" {(candidate == run ? "run" : "line")}:enemy-too-close";
                continue;
            }
            string tag = ShortenLane(player, candidate, ref l);
            if (tag == null)
            {
                refused += $" {(candidate == run ? "run" : "line")}:blocked";
                continue;
            }
            dir = candidate;
            length = l;
            shortTag = tag + (candidate == run && first != run ? " run-line" : "");
            break;
        }
        if (shortTag == null)
        {
            Skip(bot, "sprintSlide.noLane", $"enemy {distance:0.0}m ({(enemyInSight ? "in sight" : "corner")}):{refused}");
            return false;
        }
        if (!Roll(bot, enemyInSight ? "advmove.sprintSlide.front" : "advmove.sprintSlide.corner", s.TestModeAlways ? 100f : FastBonus(player, s.SprintSlideShotChance)))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        return Begin(bot, EKind.Slide, dir, time, length, $"sprint slide shot ({(enemyInSight ? "front" : "corner")}) at {enemy.EnemyName} {distance:0.0}m {speed:0.0}m/s{shortTag}", trackEnemy: true) != null;
    }

    // ---------------- corner slide / jump into slide / slide jump shot (12-01) ----------------

    private const float CORNER_SLIDE_MAX_START = 6f;
    /// <summary>12-01 sim-R: chasers slowed to 2-2.5 m/s at the corner; the chase now asks for a sprint, this is the floor.</summary>
    private const float CORNER_SLIDE_MIN_SPEED = 3.0f;
    /// <summary>12-01 sim-R (4 of 4 lanes blocked): the straight line to the path's corner point grazes the wall the path bends
    /// around - the run direction (within this of the corner) is tried first.</summary>
    private const float CORNER_SLIDE_RUN_ANGLE = 60f;
    private const float CORNER_SLIDE_PAST = 0.8f;
    private const float SLIDE_JUMP_SPEED = 4.5f;
    private const float SLIDE_JUMP_BODY = 1.1f;

    /// <summary>
    /// zzap 12-01 (user: "코너 돌 때 슬라이딩 (압박 및 카운터용)"): CornerChase Slide style - a pushy bot chasing an enemy that just
    /// broke sight around a corner sprints at the corner and slides the last meters past it, low, eyes on where he went (the
    /// chase's look point; it fires as soon as he shows - TrackEnemy). Called every tick of the run-in; false = not yet / not
    /// possible (the chase walks the corner in instead). Rolled once per corner (the style pick is the chance).
    /// </summary>
    public static bool TryCornerSlide(BotComponent bot, Enemy enemy, Vector3 corner, bool jumpOut)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.CornerSlide || enemy == null || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        if (!player.IsSprintEnabled && Flat2(player.Velocity).magnitude < CORNER_SLIDE_MIN_SPEED)
        {
            Skip(bot, "cornerSlide.tooSlow", $"{Flat2(player.Velocity).magnitude:0.0} m/s, not sprinting");
            return false;
        }
        if (!CanStart(player, false, bot))
        {
            return false;
        }
        // 12-01 sim-T (63 "1.0-1.2 m up/down" on flat floors): the chase's corner is a visibility node, stacked up to eye height
        // over the path - compare the floor under it.
        float cornerFloor = NavMesh.SamplePosition(corner, out NavMeshHit floorHit, 2f, NavMesh.AllAreas) ? floorHit.position.y : corner.y;
        Vector3 to = corner - player.Position;
        float vertical = Mathf.Abs(cornerFloor - player.Position.y);
        to.y = 0f;
        float distance = to.magnitude;
        if (distance < SLIDE_MIN_DISTANCE || distance > CORNER_SLIDE_MAX_START)
        {
            return false;
        }
        if (vertical > GROUND_TOLERANCE + 0.3f)
        {
            Skip(bot, "cornerSlide.height", $"corner {distance:0.0}m is {vertical:0.0}m up/down");
            return false;
        }
        Vector3 toCorner = to / distance;
        Vector3 run = Flat(player.Velocity);
        if (Vector3.Angle(run, toCorner) > CORNER_SLIDE_RUN_ANGLE)
        {
            Skip(bot, "cornerSlide.runOff", $"corner {distance:0.0}m is {Vector3.Angle(run, toCorner):0} deg off the run");
            return false;
        }
        // The run direction first (the path's own line), then straight at the corner point.
        Vector3 dir = Vector3.zero;
        float length = 0f;
        string shortTag = null;
        foreach (Vector3 candidate in new[] { run, toCorner })
        {
            float along = Mathf.Max(SLIDE_MIN_DISTANCE, Vector3.Dot(to, candidate));
            float l = Mathf.Min(SLIDE_MAX_DISTANCE, along + CORNER_SLIDE_PAST);
            string tag = ShortenLane(player, candidate, ref l);
            if (tag != null)
            {
                dir = candidate;
                length = l;
                shortTag = tag + (candidate == run ? " run-line" : " at-corner");
                break;
            }
        }
        if (shortTag == null)
        {
            Skip(bot, "cornerSlide.noLane", $"corner {distance:0.0}m, run line and corner line blocked within {SLIDE_SHORT_MIN:0.0}m");
            return false;
        }
        if (!Facing(bot, player, dir, "cornerSlide", $"corner {distance:0.0}m"))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Move move = Begin(bot, EKind.Slide, dir, time, length, $"corner after {enemy.EnemyName} {distance:0.0}m{(jumpOut ? " jump-out" : "")}{shortTag}", trackEnemy: true);
        if (move != null)
        {
            move.JumpOut = jumpOut;
        }
        return move != null;
    }

    /// <summary>
    /// zzap 12-01 (user: "슬라이딩 점프샷"): a corner slide that ended normally jumps on past the corner with the slide's speed
    /// (SLIDE_JUMP_SPEED along the slide) and the mod's slide-jump clip. The jump is the bot's own (SAINMoverClass.TryJump: its
    /// air-shot habit decides whether it fires in the air); only the take-off speed is set, on EFT's jump state.
    /// </summary>
    private static void JumpOut(Move move)
    {
        Player player = move.Player;
        BotComponent bot = move.Bot;
        string detail;
        try
        {
            player.MovementContext.SetPoseLevel(1f, true);
            bot?.BotOwner?.Mover?.SetPose(1f);
        }
        catch { }
        if (bot?.Mover == null || !bot.Mover.TryJump())
        {
            detail = "jump refused (can't jump now)";
            TacticDiagnostics.Count("advmove.slideJump.refused");
        }
        else
        {
            SetJumpSpeed(player, move.Direction);
            _jumpCarry[player] = new JumpCarry { Dir = move.Direction, Until = Time.time + 0.3f };
            if (AdvancedMovementInterop.Play(player, "slide_jump_" + move.Suffix, false, 0.1f))
            {
                AdvancedMovementInterop.Release(player, 0.35f);
                _bodyUntil[player] = Time.time + SLIDE_JUMP_BODY;
            }
            bot.Mover.MarkJump("slideJump");
            TacticDiagnostics.Count("advmove.slideJump.jumped");
            detail = $"jumped, state={player.MovementContext?.CurrentState?.Name}";
        }
        if (RaidJournal.IsOpen)
        {
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} slide jump-out: {detail} {Context(bot, move.Direction)}");
        }
    }

    private struct JumpCarry
    {
        public Vector3 Dir;
        public float Until;
    }

    private static readonly Dictionary<Player, JumpCarry> _jumpCarry = new();

    /// <summary>EFT's jump keeps the take-off speed it read on entering the jump state; after a slide that is almost nothing.</summary>
    private static void SetJumpSpeed(Player player, Vector3 dir)
    {
        try
        {
            if (Il2.Is<JumpPlayerState>(player.MovementContext?.CurrentState, out var jump) && jump._initialMagnitude < SLIDE_JUMP_SPEED - 0.1f)
            {
                jump._initialNormalizedDirection = dir;
                jump._initialMagnitude = SLIDE_JUMP_SPEED;
                jump._currentMagnitude = SLIDE_JUMP_SPEED;
            }
        }
        catch { }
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

    private const float DESPERATE_SEEN_RANGE = 40f;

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
        // zzap 12-01 (user chose "A": dying bots dove with nobody shooting for 18-20 s, w018/w023): badly hurt alone is not enough -
        // shot at (why has "fire") or the enemy in sight within DESPERATE_SEEN_RANGE. Hit hard (DesperateDiveHits) always counts.
        bool hitHard = hits >= Mathf.RoundToInt(s.DesperateDiveHits);
        float threatDistance = Vector3.Distance(threat, player.Position);
        if (!hitHard && (why == null || !why.Contains("fire")) && threatDistance > DESPERATE_SEEN_RANGE)
        {
            Skip(bot, "desperateDive.calm", $"{health} hits2s={hits}, not shot at, enemy {threatDistance:0}m > {DESPERATE_SEEN_RANGE:0}m");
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
        // zzap 12-01 (user chose 1+2: a dying bot lying in the shooter's sight just dies): under fire only a landing out of the
        // enemy's sight - no hidden landing, no dive (keeps running). The in-sight landing is left to the close, not-yet-shooting case.
        bool underFire = hitHard || (why != null && why.Contains("fire"));
        for (int pass = 0; pass < (underFire ? 1 : 2) && lane == Vector3.zero; pass++)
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
            Skip(bot, underFire ? "desperateDive.noHiddenLanding" : "desperateDive.noLane", underFire
                ? $"{health} hits2s={hits}: under fire and no landing out of the enemy's sight within {DIVE_MAX_BODY_ANGLE:0} deg - keeps running"
                : $"{health} hits2s={hits}: no open lane within {DIVE_MAX_BODY_ANGLE:0} deg of the body with room to lie down");
            return false;
        }
        if (!Roll(bot, "advmove.desperateDive", s.TestModeAlways ? 100f : s.DesperateDiveChance))
        {
            return false;
        }
        Begin(bot, EKind.Dive, lane, DIVE_AIR_TIME, DIVE_AIR_DISTANCE, $"desperate {health} hits={hits} {why}{(landsInSight ? " landing-in-sight" : "")}{(underFire ? " quick-rise" : "")}");
        if (underFire && _moves.TryGetValue(player, out Move begun))
        {
            begun.QuickRise = true;
        }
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
        if (_badBody.Contains(player))
        {
            Skip(bot, dive ? "dive.body" : "slide.body", "this bot's body went wrong in an earlier move this raid", player);
            return false;
        }
        // zzap 12-01 (user on sim-J w006/w013/w017/w018 crouched glides, w014 twisted dive): only bots whose skeleton the clips
        // really reach (AdvMoveBodyCheck) - checked once per bot, the result goes to the journal.
        AdvMoveBodyCheck.Result body = AdvMoveBodyCheck.Get(player, out bool freshCheck);
        if (freshCheck && RaidJournal.IsOpen)
        {
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} body-check {(body.Ok ? "" : "BAD ")}{body.Detail}");
        }
        if (body != null && body.Ok && body.Twist)
        {
            Skip(bot, dive ? "dive.twist" : "slide.twist", "clips would be laid twisted on this body: " + body.TwistDetail, player);
            if (!TWIST_CHECK_LOG_ONLY)
            {
                return false;
            }
        }
        if (body != null && !body.Ok)
        {
            Skip(bot, dive ? "dive.body" : "slide.body", "clips would not reach this body: " + body.Detail, player);
            if (!BODY_CHECK_LOG_ONLY)
            {
                return false;
            }
        }
        // Meds out or being used (sim-H w001: a dying bot dove with the first-aid kit in its hands, decision FirstAid) - no slide/dive
        // in the middle of healing (user 11-30 "막고").
        if (Il2.Is<IMedsController>(player.HandsController) || player.AIData?.BotOwner?.Medecine?.Using == true)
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
            sb.Append(" hands=").Append(Il2.TypeName(player.HandsController) ?? "-");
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

    private static Move Begin(BotComponent bot, EKind kind, Vector3 dir, float time, float distance, string why = null, bool trackEnemy = false)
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
            return null;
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
            LastMoveWhy = why;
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
        return move;
    }

    private static void GoProne(BotComponent bot, Player player)
    {
        try
        {
            bot?.Mover?.Prone?.SetProne(true);
            MovementContext mc = player.MovementContext;
            if (!mc.IsInPronePose && Il2.Is<MovementState>(mc.CurrentState, out var state))
            {
                state.Prone();
            }
        }
        catch { }
    }

    /// <summary>zzap 12-01: the body animator updates every frame while the clip runs (see AdvMoveBodyPatch postfix).</summary>
    public static void KeepAnimating(Player player)
    {
        try
        {
            if (player.BodyAnimatorCommon != null)
            {
                player.BodyAnimatorCommon.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
        }
        catch { }
    }

    private static void SetMoveBase(Player player)
    {
        KeepAnimating(player);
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
        if (_moves.Count == 0 && _bodyUntil.Count == 0 && _holdProneUntil.Count == 0 && _afterDive.Count == 0 && _jumpCarry.Count == 0)
        {
            return;
        }
        float now = Time.time;
        if (_jumpCarry.Count > 0)
        {
            // The jump state may be entered a frame after TryJump and read the (slow) body speed then: set it again.
            _scratch.Clear();
            foreach (var pair in _jumpCarry)
            {
                if (pair.Key == null || now > pair.Value.Until)
                {
                    _scratch.Add(pair.Key);
                }
                else
                {
                    SetJumpSpeed(pair.Key, pair.Value.Dir);
                }
            }
            foreach (Player player in _scratch)
            {
                _jumpCarry.Remove(player);
            }
        }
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
        if (SamplePose(move, player, now))
        {
            return;
        }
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
#if SPT5
            move.Bot?.BotOwner?.Mover?.SetPlayerToNavMesh(player.Position, Vector3.zero, out _); // 1.3.5 adds deltaMove, onTerrain
#else
            move.Bot?.BotOwner?.Mover?.SetPlayerToNavMesh(player.Position);
#endif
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
                _holdProneUntil[player] = Time.time + (move.QuickRise ? DIVE_PRONE_HOLD_UNDER_FIRE : DIVE_PRONE_HOLD);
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
        _bodyUntil[player] = Time.time + (move.Kind == EKind.Dive && normal ? Mathf.Min(BODY_TAIL, (move.QuickRise ? DIVE_PRONE_HOLD_UNDER_FIRE : DIVE_PRONE_HOLD) - 0.2f) : BODY_TAIL);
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
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {what} {(normal ? "done" : "aborted")}{(reason != null ? " (" + reason + ")" : "")} {Time.time - move.Started:0.00}s moved={move.Moved:0.0}m net={net.magnitude:0.0}m blocked={move.Blocked} prone={player.IsInPronePose} head={HeadHeight(player):0.00}m pose={player.MovementContext?.PoseLevel:0.00} body: headMin={move.HeadMin:0.00}m head@0.3s={move.HeadAt03:0.00}m headOverPelvisMin={move.HeadOverPelvisMin:0.00}m clip={move.Clip} {move.StartDetail}");
        }
        // A blocked slide ends at the obstacle - no jump into it.
        if (normal && move.JumpOut && move.Kind == EKind.Slide && !move.Blocked)
        {
            JumpOut(move);
        }
    }

    /// <summary>zzap 12-01 (user: these poses must never show): head this far below the pelvis = the body flipped over (sim-L
    /// _-novichok-_ -0.24 m, w014); a slide whose head is still this high 0.3 s in did not go down (copied-skeleton glides
    /// 0.91-0.93 m, normal slides 0.71-0.79 m).</summary>
    private const float FLIP_HEAD_UNDER_PELVIS = -0.1f;
    private const float DIVE_LAND_FLIP = -0.3f;
    private const float SLIDE_NOT_DOWN_HEAD = 0.85f;
    /// <summary>Only in this window (sim-O: Lvl55Raids934 was cut at 1.24 s - the head rises again as the slide ends).</summary>
    private const float SLIDE_NOT_DOWN_CHECK = 0.3f;

    /// <summary>zzap 12-01 (narrowing the flips): how the body and the frames the clip is laid on stood when it flipped.</summary>
    private static string FlipDetail(Player player, Transform pelvis, Move move, float since)
    {
        try
        {
            MovementContext mc = player.MovementContext;
            Vector3 charFwd = Flat(mc.TransformForwardVector);
            Vector3 bodyFwd = Flat(player.Transform.forward);
            Vector3 pelvisFwd = Flat(pelvis.forward);
            float camDist = 0f;
            try
            {
                camDist = Camera.main != null ? Vector3.Distance(Camera.main.transform.position, player.Position) : -1f;
            }
            catch { camDist = -1f; }
            return $"| at {since:0.00}s pelvisUp={Vector3.Dot(pelvis.up, Vector3.up):0.00} pelvisRight={Vector3.Dot(pelvis.right, Vector3.up):0.00} "
                + $"clipFrame-vs-body={Vector3.SignedAngle(bodyFwd, charFwd, Vector3.up):0} pelvis-vs-body={Vector3.SignedAngle(bodyFwd, pelvisFwd, Vector3.up):0} "
                + $"slideDir-vs-body={Vector3.SignedAngle(bodyFwd, move.Direction, Vector3.up):0} state={mc.CurrentState?.Name} v={player.Velocity.magnitude:0.0} "
                + $"visible={player.IsVisible} cam={camDist:0}m hands={Il2.TypeName(player.HandsController)}";
        }
        catch (Exception ex)
        {
            return "| detail failed: " + ex.Message;
        }
    }

    /// <summary>Bots whose body showed a flip or a slide that didn't go down: no more moves for them this raid.</summary>
    private static readonly HashSet<Player> _badBody = new();

    /// <summary>
    /// Every step: lowest head, head-over-pelvis (negative = upside down), head 0.3 s in, and whether the mod's clip runs.
    /// zzap 12-01: a flipped body or a slide that stays crouched is cut at once (clip stopped, move aborted, the bot never moves
    /// again this raid) - true when the move was ended.
    /// </summary>
    private static bool SamplePose(Move move, Player player, float now)
    {
        try
        {
            Transform head = player.PlayerBones?.Head?.Original;
            Transform pelvis = player.PlayerBones?.Pelvis?.Original;
            if (head == null)
            {
                return false;
            }
            float h = head.position.y - player.Position.y;
            float since = now - move.Started;
            if (since >= 0.1f)
            {
                move.HeadMin = Mathf.Min(move.HeadMin, h);
                if (pelvis != null)
                {
                    move.HeadOverPelvisMin = Mathf.Min(move.HeadOverPelvisMin, head.position.y - pelvis.position.y);
                }
            }
            if (move.HeadAt03 < 0f && since >= 0.3f)
            {
                move.HeadAt03 = h;
            }
            if (move.StartDetail == null && since >= 0.09f && pelvis != null)
            {
                move.StartDetail = FlipDetail(player, pelvis, move, since);
            }
            if (move.Clip == "?" && since >= 0.1f)
            {
                bool? active = AdvancedMovementInterop.ClipActive(player);
                move.Clip = active == null ? "unknown" : active.Value ? "on" : "OFF";
            }
            string bad = null;
            // From the first step on (sim-M: Coco was already 0.23 m upside down at 0.10 s).
            // 12-01 sim-R w054 (filmed: a normal dive, cut on landing): a dive lands belly-down head first, the head on the
            // ground 0.15 m under the hips - only past DIVE_LAND_FLIP is a landing body upside down.
            float flipLimit = move.Kind == EKind.Dive && move.Phase == 1 ? DIVE_LAND_FLIP : FLIP_HEAD_UNDER_PELVIS;
            if (pelvis != null && head.position.y - pelvis.position.y < flipLimit)
            {
                bad = $"body flipped (head {head.position.y - pelvis.position.y:0.00} m under the pelvis) {FlipDetail(player, pelvis, move, since)}";
            }
            else if (move.Kind == EKind.Slide && !move.Released && since >= SLIDE_NOT_DOWN_CHECK && since < SLIDE_NOT_DOWN_CHECK + 0.25f && h > SLIDE_NOT_DOWN_HEAD)
            {
                bad = $"slide did not go down (head {h:0.00} m after {since:0.00}s)";
            }
            if (bad == null)
            {
                return false;
            }
            _badBody.Add(player);
            TacticDiagnostics.Count("advmove.badBody");
            if (RaidJournal.IsOpen)
            {
                RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {(move.Kind == EKind.Dive ? "dive" : "slide")} cut: {bad} - clip stopped, no more moves for this bot this raid");
            }
            AdvancedMovementInterop.Stop(player);
            _holdProneUntil.Remove(player);
            Finish(move, false, "bad body pose");
            _bodyUntil.Remove(player);
            return true;
        }
        catch
        {
            return false;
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
