using System;
using System.Collections.Generic;
using EFT;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// zzap (2026-11-30): bot slides and dives, only with Sage's Advanced Movement installed (AdvancedMovementInterop.BotMotionReady).
/// The bot's body is posed by that mod's installed clips (slide_*, dive_in/loop/out_*); the movement is SAIN's own: while a
/// move runs, the bot's walk input is zeroed (AdvancedMovementPatches) and the body is pushed along a straight, checked lane
/// with MovementContext.DirectApplyMotion, decelerating, and stops at once when something blocks it.
/// - Dive (grenade it can't outrun): 0.67 s airborne for 5.2 m with a 0.95 m arc, 0.63 s landing slide for 1.6 m, then prone.
/// - Slide (last meters into cover): up to 5.5 m in up to 1.5 s, ends crouched.
/// Callers fall back to what they did before when Try* returns false. Ticked every frame from SAINPlugin.Update.
/// Distances and timings measured with a 3rd-person camera on bots in the 2026-11-30 check (36 clips).
/// </summary>
public static class BotAdvancedMoves
{
    private const float DIVE_AIR_TIME = 0.67f;
    private const float DIVE_AIR_DISTANCE = 5.2f;
    private const float DIVE_ARC_HEIGHT = 0.95f;
    private const float DIVE_LAND_TIME = 0.63f;
    private const float DIVE_LAND_DISTANCE = 1.6f;
    private const float DIVE_PRONE_HANDOVER = 0.35f;

    private const float SLIDE_MAX_TIME = 1.5f;
    private const float SLIDE_MAX_DISTANCE = 5.5f;
    private const float SLIDE_MIN_DISTANCE = 3f;
    private const float SLIDE_RELEASE_FRACTION = 0.7f;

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
    }

    private static readonly Dictionary<Player, Move> _moves = new();
    private static readonly Dictionary<Player, float> _bodyUntil = new();
    private static readonly Dictionary<string, float> _nextAllowed = new();
    private static readonly Dictionary<string, object> _rolledCover = new();
    private static readonly List<Player> _scratch = new();
    private static readonly float[] DIVE_ANGLES = [0f, 30f, -30f, 60f, -60f];

    /// <summary>A bot started a slide (false) or dive (true) in this direction - for test tools (3rd-person camera).</summary>
    public static event Action<Player, bool, Vector3> MoveStarted;

    /// <summary>Any bot is moving under our control (cheap check for the per-frame patches).</summary>
    public static bool AnyMoving => _moves.Count > 0;

    /// <summary>Any bot body clip is playing.</summary>
    public static bool AnyBody => _bodyUntil.Count > 0;

    public static bool IsMoving(Player player) => player != null && _moves.ContainsKey(player);

    public static bool HasBody(Player player) => player != null && _bodyUntil.ContainsKey(player);

    private static AdvancedMovementSettings Settings => GlobalSettingsClass.Instance?.General?.AdvancedMovement;

    /// <summary>New raid (and raid end): forget everything.</summary>
    public static void Reset()
    {
        _moves.Clear();
        _bodyUntil.Clear();
        _nextAllowed.Clear();
        _rolledCover.Clear();
    }

    // ---------------- grenade dive ----------------

    /// <summary>
    /// AvoidGrenadeAction, at the moment the bot would drop prone because it can't outrun the blast: dive away instead.
    /// </summary>
    public static bool TryGrenadeDive(BotComponent bot, Vector3 awayDirection)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.GrenadeDive || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        if (!CanStart(player, true))
        {
            return false;
        }
        Vector3 away = Flat(awayDirection);
        Vector3 lane = Vector3.zero;
        float total = DIVE_AIR_DISTANCE + DIVE_LAND_DISTANCE;
        for (int i = 0; i < DIVE_ANGLES.Length; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, DIVE_ANGLES[i], 0f) * away;
            if (LaneClear(player.Position, dir, total + 0.4f))
            {
                lane = dir;
                break;
            }
        }
        if (lane == Vector3.zero)
        {
            TacticDiagnostics.Count("advmove.dive.noLane");
            return false;
        }
        if (!Roll("advmove.dive", s.TestModeAlways ? 100f : s.GrenadeDiveChance))
        {
            return false;
        }
        Begin(bot, EKind.Dive, lane, DIVE_AIR_TIME, DIVE_AIR_DISTANCE);
        return true;
    }

    // ---------------- cover slide ----------------

    /// <summary>
    /// SeekCoverAction, every tick of a sprint to cover under pressure: slide the last meters into the cover spot.
    /// Rolled once per cover point.
    /// </summary>
    public static bool TryCoverSlide(BotComponent bot, object coverKey, Vector3 coverPosition)
    {
        AdvancedMovementSettings s = Settings;
        if (s == null || !s.CoverSlide || !AdvancedMovementInterop.BotMotionReady || bot?.Player == null)
        {
            return false;
        }
        Player player = bot.Player;
        if (!player.IsSprintEnabled || !CanStart(player, false))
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
        float length = Mathf.Min(distance - 0.3f, SLIDE_MAX_DISTANCE);
        if (!LaneClear(player.Position, dir, length + 0.3f))
        {
            return false;
        }
        _rolledCover[id] = coverKey;
        if (!Roll("advmove.slide", s.TestModeAlways ? 100f : s.CoverSlideChance))
        {
            return false;
        }
        float time = Mathf.Max(0.9f, SLIDE_MAX_TIME * length / SLIDE_MAX_DISTANCE);
        Begin(bot, EKind.Slide, dir, time, length);
        return true;
    }

    // ---------------- shared ----------------

    private static bool CanStart(Player player, bool dive)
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
        if (player.Velocity.magnitude < MIN_MOVE_SPEED)
        {
            TacticDiagnostics.Count(dive ? "advmove.dive.tooSlow" : "advmove.slide.tooSlow");
            return false;
        }
        return true;
    }

    private static bool Roll(string name, float chance)
    {
        bool hit = UnityEngine.Random.Range(0f, 100f) < chance;
        TacticDiagnostics.CountRoll(name, chance, hit);
        return hit;
    }

    /// <summary>Open lane: nothing at knee or chest height (with body width), walkable all the way, flat ground under every meter.</summary>
    private static bool LaneClear(Vector3 pos, Vector3 dir, float distance)
    {
        int mask = LayersMaskController.HighPolyWithTerrainMask;
        Vector3 knee = pos + (Vector3.up * 0.5f);
        Vector3 chest = pos + (Vector3.up * 1.1f);
        if (Physics.SphereCast(knee, LANE_RADIUS, dir, out _, distance, mask) || Physics.SphereCast(chest, LANE_RADIUS, dir, out _, distance, mask))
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

    private static void Begin(BotComponent bot, EKind kind, Vector3 dir, float time, float distance)
    {
        Player player = bot.Player;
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
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {what} {suffix} at {RaidJournal.Pos(player.Position)} {distance:0.0}m");
        }
    }

    /// <summary>Every frame (SAINPlugin.Update).</summary>
    public static void Tick()
    {
        if (_moves.Count == 0 && _bodyUntil.Count == 0)
        {
            return;
        }
        float now = Time.time;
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
                    Finish(move, false);
                    continue;
                }
                try
                {
                    Step(move, now, dt);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[AdvMove] move step failed for {player.Profile?.Nickname}: {ex.Message}");
                    Finish(move, false);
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
        float u = Mathf.Clamp01((now - move.PhaseStarted) / move.PhaseTime);
        bool airborne = move.Kind == EKind.Dive && move.Phase == 0;
        // Dive take-off: even speed with an arc. Slide and landing: decelerating (ease-out).
        float d = move.Blocked ? move.Done : airborne ? move.PhaseDistance * u : move.PhaseDistance * (1f - ((1f - u) * (1f - u)));
        float h = airborne ? DIVE_ARC_HEIGHT * Mathf.Sin(Mathf.PI * u) : 0f;
        Vector3 motion = (move.Direction * (d - move.Done)) + (Vector3.up * (h - move.Height));
        move.Done = d;
        move.Height = h;
        if (motion.sqrMagnitude > 0.000001f)
        {
            Vector3 before = player.Position;
            player.MovementContext.DirectApplyMotion(motion, dt);
            Vector3 after = player.Position;
            float planned = new Vector2(motion.x, motion.z).magnitude;
            float step = new Vector2(after.x - before.x, after.z - before.z).magnitude;
            move.Moved += step;
            if (now - move.Started > 0.15f && planned > 0.01f && step < 0.3f * planned)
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

        if (u < 1f && !(move.Blocked && !airborne))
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
            return;
        }
        Finish(move, true);
    }

    private static void Finish(Move move, bool normal)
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
        if (move.Kind == EKind.Dive)
        {
            if (normal)
            {
                try
                {
                    move.Bot?.Mover?.Prone?.SetProne(true);
                }
                catch { }
            }
            AdvancedMovementInterop.Release(player, normal ? DIVE_PRONE_HANDOVER : 0f);
        }
        else if (!move.Released)
        {
            AdvancedMovementInterop.Release(player, 0f);
        }
        _bodyUntil[player] = Time.time + BODY_TAIL;
        string what = move.Kind == EKind.Dive ? "dive" : "slide";
        TacticDiagnostics.Count($"advmove.{what}.{(normal ? "done" : "aborted")}");
        if (RaidJournal.IsOpen)
        {
            Vector3 net = player.Position - move.StartPos;
            net.y = 0f;
            RaidJournal.Line($"[AdvMove] {player.Profile?.Nickname} {what} {(normal ? "done" : "aborted")} moved={move.Moved:0.0}m net={net.magnitude:0.0}m");
        }
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }

    /// <summary>Clip suffix (numpad direction relative to the body): dive 8/4/6/2, slide 8/7/9.</summary>
    private static string Suffix(Player player, Vector3 dir, bool dive)
    {
        float angle = Vector3.SignedAngle(Flat(player.Transform.forward), Flat(dir), Vector3.up);
        float abs = Mathf.Abs(angle);
        if (!dive)
        {
            return angle < -20f ? "7" : angle > 20f ? "9" : "8";
        }
        if (abs > 135f)
        {
            return "2";
        }
        if (abs > 67.5f)
        {
            return angle > 0f ? "6" : "4";
        }
        return "8";
    }
}
