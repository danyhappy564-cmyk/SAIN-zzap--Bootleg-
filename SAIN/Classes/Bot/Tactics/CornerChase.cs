using System.Collections.Generic;
using EFT;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.WeaponFunction;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap fork: corner chase. In a close fight the enemy breaks line of sight around a corner (user: "he jumps out to the
/// right"). Vanilla SAIN mostly stayed put or walked the path hugging the wall, muzzle first. Now pushy bots follow him
/// (RushEnemy decision, reason "cornerChase") and take the corner one of four ways, picked once per lost-sight episode:
///   Prefire  - only when sure he's right at the corner (last seen under 2.5s ago or heard there) AND the magazine has
///              enough rounds left to fire and still fight (no reloading once inside): shoots the corner while stepping out.
///   JumpShot - bunny-hop around the corner if there is headroom (GigaChad/Chad/Wreckless).
///   LeanIn   - hold the lean toward the corner side (E for a right corner) and walk in.
///   Pie      - swing wide first (keep distance from the wall) and slice the corner slowly with the lean held.
/// F6: General > Close Combat (zzap) > Corner Chase. Logged as [Chase].
/// </summary>
public sealed class CornerChase(BotComponent bot)
{
    public enum EStyle
    {
        None,
        Prefire,
        JumpShot,
        LeanIn,
        Pie,

        /// <summary>zzap 12-01 (Advanced Movement installed): sprint in and slide past the corner, low, eyes on where he went.</summary>
        Slide,
    }

    private readonly BotComponent Bot = bot;
    private bool _slid;
    private bool _slideMissed;
    private bool _slideJumpOut;
    private float _nextSprintAsk;
    private float _episodeSeenTime = -1f;
    private EStyle _style;
    private LeanSetting _side;
    private bool _jumped;
    private float _prefireStart = -1f;
    private bool _prefireDone;
    private Vector3? _widePoint;
    private bool _wideReached;

    /// <summary>Slide style running in at the corner: look where it runs so the path keeps the sprint (RushEnemyAction steering).</summary>
    public bool RunInLook { get; private set; }
    private EStyle _pickedStyle = EStyle.None;
    private float _pickedSeenTime = -1f;

    public EStyle Style
    {
        get { return _style; }
    }

    /// <summary>Where the bot should look while the chase drives it (the corner, or the spot it prefires into).</summary>
    public Vector3? LookPoint { get; private set; }

    private static CloseCombatSettings Settings
    {
        get { return GlobalSettingsClass.Instance?.General?.CloseCombat; }
    }

    private static readonly Dictionary<EPersonality, float> _chaseChance = new()
    {
        { EPersonality.GigaChad, 90f },
        { EPersonality.Chad, 75f },
        { EPersonality.Wreckless, 85f },
        { EPersonality.Normal, 40f },
    };

    private static readonly Dictionary<string, (float seenTime, bool chase)> _rolls = new();

    /// <summary>
    /// Decision hook (EnemyDecisionClass.shallRushEnemy): the enemy was fought close and just broke sight. Rolled once per
    /// lost-sight episode per bot (personality chance); stays on until the window runs out or the enemy shows up again.
    /// </summary>
    public static bool ShallChase(BotComponent bot, Enemy enemy, out string reason)
    {
        reason = string.Empty;
        var settings = Settings;
        if (settings == null || !settings.CornerChase || enemy == null || enemy.IsVisible || !enemy.Seen)
        {
            return false;
        }
        float sinceSeen = enemy.TimeSinceSeen;
        if (sinceSeen < 0.3f || sinceSeen > settings.CornerChaseWindow)
        {
            return false;
        }
        if (enemy.Path.PathLength > settings.CornerChaseMaxDistance || bot.BotOwner.Memory.IsUnderFire)
        {
            return false;
        }
        if (bot.Decision.CurrentSelfDecision != ESelfActionType.None)
        {
            return false;
        }
        if (!_chaseChance.TryGetValue(bot.Info.Personality, out float chance))
        {
            return false;
        }
        float seenTime = Time.time - sinceSeen;
        string id = bot.ProfileId;
        if (!_rolls.TryGetValue(id, out var roll) || Mathf.Abs(roll.seenTime - seenTime) > 0.2f)
        {
            // Situation on top of personality (user 2026-09-29): chase a weak or hurt enemy more, a well-geared one less;
            // don't chase hurt or low on ammo.
            var why = new System.Text.StringBuilder();
            float weakness = SquadStorm.Weakness(bot, enemy, out string weakWhy);
            if (weakness >= 0.4f)
            {
                chance *= 1.3f;
                why.Append($"he's weak/hurt ({weakWhy}) x1.3; ");
            }
            else if (weakness < 0.15f)
            {
                chance *= 0.8f;
                why.Append("he's well geared x0.8; ");
            }
            if (bot.Memory.Health.HealthStatus != ETagStatus.Healthy)
            {
                chance *= 0.5f;
                why.Append("I'm hurt x0.5; ");
            }
            if (SAINBotSuppressClass.CalcAmmoRatio(bot.BotOwner, out _) < 0.6f)
            {
                chance *= 0.6f;
                why.Append("mag under 60% x0.6; ");
            }
            roll = (seenTime, TacticDiagnostics.Roll("cornerChase", chance));
            _rolls[id] = roll;
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count(roll.chase ? $"chase.start.{bot.Info.Personality}" : "chase.rollFailed");
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
                $"[Chase] [{bot.name}] [{bot.Info.Personality}] {(roll.chase ? "CHASE" : "let him go")} ({Mathf.Min(chance, 100f):0}%) because: {bot.Info.Personality} base; {why}");
        }
        if (roll.chase)
        {
            reason = "cornerChase";
        }
        return roll.chase;
    }

    public void Reset()
    {
        _episodeSeenTime = -1f;
        _style = EStyle.None;
        LookPoint = null;
        _widePoint = null;
        if (_prefireStart > 0f)
        {
            Bot.ManualShoot.Reset();
        }
        _prefireStart = -1f;
    }

    /// <summary>
    /// Every frame while the enemy is out of sight in RushEnemyAction. Returns true while it drives the movement itself
    /// (walking to the wide pie point) so the action skips its own re-path.
    /// </summary>
    public bool Tick(Enemy enemy)
    {
        var settings = Settings;
        LookPoint = null;
        RunInLook = false;
        if (settings == null || !settings.CornerChase || enemy == null || !enemy.Seen || Bot.Player?.HealthController?.IsAlive != true)
        {
            return false;
        }
        float seenTime = Time.time - enemy.TimeSinceSeen;
        if (_episodeSeenTime < 0f || Mathf.Abs(seenTime - _episodeSeenTime) > 0.2f)
        {
            Reset();
            _episodeSeenTime = seenTime;
            // 12-01 sim-V: the action restarts (decision flicker) re-rolled the same lost-sight episode - a slide/jump picked
            // 27 m out was gone by the corner. Same episode (same last-seen time): keep the pick and its progress flags.
            if (_pickedStyle != EStyle.None && Mathf.Abs(seenTime - _pickedSeenTime) < 0.2f)
            {
                _style = _pickedStyle;
            }
            else
            {
                PickStyle(settings, enemy);
                _pickedStyle = _style;
                _pickedSeenTime = seenTime;
            }
        }
        Vector3? lastKnown = enemy.LastKnownPosition;
        Vector3? cornerOpt = enemy.VisiblePathPoint ?? lastKnown;
        if (cornerOpt == null)
        {
            return false;
        }
        Vector3 corner = cornerOpt.Value;
        float cornerDist = (corner - Bot.Position).magnitude;
        if (cornerDist > 7f)
        {
            // Slide style: build up the sprint on the way (look down the run, ask the path to sprint) - by the 3-6 m slide
            // window it is too late to start one (12-01 sim-U).
            if (_style == EStyle.Slide && !_slid && !_slideMissed && cornerDist < 20f)
            {
                RunInLook = true;
                if (!Bot.Player.IsSprintEnabled && Time.time > _nextSprintAsk)
                {
                    _nextSprintAsk = Time.time + 0.5f;
                    Bot.Mover.ActivePath?.RequestStartSprint(ESprintUrgency.High, "cornerSlide");
                }
            }
            return false;
        }
        if (!_styleCounted)
        {
            // Counted when the style actually comes into play (within 7m of the corner), not at every sight break -
            // "chase.style.*" used to read as executions and didn't match chase.prefire.fired / chase.jumpShot.jumped.
            _styleCounted = true;
            if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"chase.style.{_style}");
        }
        LookPoint = SAIN.SAINComponent.Classes.Mover.SAINSteeringClass.PastCorner(Bot.Transform.WeaponRoot, corner, lastKnown, Bot.Transform.LookDirection);
        if (OwnGrenadeTracker.Threatens(Bot.ProfileId, corner) || OwnGrenadeTracker.Threatens(Bot.ProfileId, Bot.Position))
        {
            // Our own grenade is live by the corner: hold the angle until it goes off.
            Bot.Mover.Stop();
            TacticDiagnostics.Count("chase.waitOwnNade");
            return true;
        }
        LeanSetting side = Bot.Mover.Lean.FindLeanFromBlindCornerAngle(enemy);
        if (side != LeanSetting.None)
        {
            _side = side;
        }
        LookPoint = SAIN.SAINComponent.Classes.Mover.SAINSteeringClass.PastCorner(Bot.Transform.WeaponRoot, corner, lastKnown, Bot.Transform.LookDirection);

        // Only the jump shot (and a slide not yet slid) keeps sprinting into the corner.
        bool runIn = _style == EStyle.JumpShot || (_style == EStyle.Slide && !_slid && !_slideMissed);
        if (!runIn && Bot.Mover.Running)
        {
            Bot.Mover.ActivePath?.RequestEndSprint(ESprintUrgency.None, "corner chase");
        }
        if (!runIn && _side != LeanSetting.None && !SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.IsMoving(Bot.Player))
        {
            Bot.Mover.Lean.FastLean(_side);
            Bot.Mover.Lean.HoldLean(0.3f);
        }

        switch (_style)
        {
            case EStyle.Pie:
                Bot.Mover.SetTargetMoveSpeed(settings.CornerChasePieSpeed);
                return TickPie(corner);

            case EStyle.LeanIn:
                Bot.Mover.SetTargetMoveSpeed(0.7f);
                return false;

            case EStyle.JumpShot:
                return TickJumpShot(cornerDist, enemy);

            case EStyle.Slide:
                // 12-01 sim-U (113 "not sprinting" refusals): SAIN's path drops the sprint while the look is off the run
                // (BotPathData.GetSprintStatus -> Turning), and the chase held the look on the corner. Run in looking where it
                // runs; the corner look comes back once the slide starts (TrackEnemy keeps the aim free during it).
                RunInLook = !_slid && !_slideMissed && !SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.IsMoving(Bot.Player);
                if (RunInLook)
                {
                    LookPoint = null;
                }
                return TickSlide(enemy, corner, cornerDist);

            case EStyle.Prefire:
                Bot.Mover.SetTargetMoveSpeed(0.6f);
                if (lastKnown != null && cornerDist < 4f)
                {
                    // zzap (SAIN 5.0.0-rc4 by Chazut): at the height and spot his chest was last open, if that was here and just now.
                    Vector3 aim = lastKnown.Value + Vector3.up * 1.2f;
                    if (enemy.Vision.EnemyParts.TryGetLastClearChest(Time.time, 2.5f, out Vector3 chest)
                        && new Vector2(chest.x - corner.x, chest.z - corner.z).sqrMagnitude < 9f)
                    {
                        aim = chest;
                        if (_prefireStart < 0f && !_chestAimCounted)
                        {
                            _chestAimCounted = true;
                            TacticDiagnostics.Count("chase.prefire.atLastSeenChest");
                        }
                    }
                    Vector3 target = SAIN.SAINComponent.Classes.Mover.SAINSteeringClass.ClampPitch(Bot.Transform.WeaponRoot, aim, Bot.Transform.LookDirection);
                    LookPoint = target;
                    TickPrefire(settings, enemy, target);
                }
                return false;
        }
        return false;
    }

    private bool _styleCounted;
    private bool _chestAimCounted;

    // zzap (user 2026-10-10: "the jump shot aims badly and the jump length is awkward"): the hop came at a fixed 1.8m from the
    // corner whatever the speed, and the bot fired in the air (EFT's spread while airborne is huge). Now: take off so the peak
    // is at the corner (distance from the run speed), no shooting in the air, and on landing stop for a moment to fire
    // planted (same steadying as the diamond step plant) before carrying on.
    private float _jumpTime;
    private float _landPlantUntil;
    private bool _tooSlowCounted;

    /// <summary>
    /// zzap 12-01 (user: "코너 돌 때 슬라이딩 (압박 및 카운터용)"): run at the corner and slide past it (BotAdvancedMoves.TryCornerSlide,
    /// 3-6 m out). Not possible by 2.5 m (too slow, lane blocked, body off the corner): walk it in, leaning, like LeanIn.
    /// </summary>
    private bool TickSlide(Enemy enemy, Vector3 corner, float cornerDist)
    {
        if (SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.IsMoving(Bot.Player))
        {
            return true;
        }
        if (_slid || _slideMissed)
        {
            Bot.Mover.SetTargetMoveSpeed(0.7f);
            return false;
        }
        Bot.Mover.SetTargetMoveSpeed(1f);
        // 12-01 sim-R: the chasers reached the corner at 2-2.5 m/s (no sprint) - run it in.
        if (!Bot.Player.IsSprintEnabled && cornerDist > 3f && Time.time > _nextSprintAsk)
        {
            _nextSprintAsk = Time.time + 0.5f;
            Bot.Mover.ActivePath?.RequestStartSprint(ESprintUrgency.High, "cornerSlide");
        }
        if (SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.TryCornerSlide(Bot, enemy, corner, _slideJumpOut))
        {
            _slid = true;
            TacticDiagnostics.Count(_slideJumpOut ? "chase.slide.slidJumpOut" : "chase.slide.slid");
            return true;
        }
        if (cornerDist < 2.5f)
        {
            _slideMissed = true;
            TacticDiagnostics.Count("chase.slide.missed");
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Chase] [{Bot.name}] corner slide missed (speed {Bot.Player.Velocity.magnitude:0.0} m/s at {cornerDist:0.0}m) - walking it in");
        }
        return false;
    }

    private bool TickJumpShot(float cornerDist, Enemy enemy)
    {
        float time = Time.time;
        var player = Bot.Player;
        if (_landPlantUntil > 0f)
        {
            if (time < _landPlantUntil)
            {
                player.Move(Vector2.zero);
                Bot.BotOwner.AimingManager?.CurrentAiming?.Move(0f);
                return true;
            }
            _landPlantUntil = 0f;
            return false;
        }
        Bot.Mover.SetTargetMoveSpeed(1f);
        if (_jumped)
        {
            // landed: plant to shoot
            if (SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.IsMoving(player))
            {
                return true;
            }
            if (_jumpTime > 0f && time - _jumpTime > 0.25f && player.MovementContext.IsGrounded)
            {
                _jumpTime = 0f;
                _landPlantUntil = time + Random.Range(0.3f, 0.45f);
                player.Move(Vector2.zero);
                TacticDiagnostics.Count("chase.jumpShot.landedPlant");
            }
            return false;
        }
        Vector3 v = player.Velocity;
        v.y = 0f;
        float takeOff = Mathf.Clamp(v.magnitude * 0.42f, 1.6f, 3f); // ~0.42s to the top of a sprint hop
        // zzap (user 2026-10-20: "the corner jump shot feels like a standing jump"): at the corner the bot had often slowed
        // down (path corner, door slow-down) and the hop went straight up - EFT keeps the take-off speed. Only hop from a run
        // (2.2 m/s+); slower, it rounds the corner on foot.
        if (cornerDist < takeOff && player.MovementContext.IsGrounded && v.magnitude < 2.2f && !_tooSlowCounted)
        {
            _tooSlowCounted = true;
            TacticDiagnostics.Count("chase.jumpShot.tooSlow");
        }
        if (cornerDist < takeOff && player.MovementContext.IsGrounded && Bot.Mover.TryJumpMoving(v, 2.2f))
        {
            _jumped = true;
            _jumpTime = time;
            // zzap (user 2026-10-21): no extra "never in the air" block here - TryJump already holds fire for the bots whose air-shot
            // roll (JumpAirShotChance, once per enemy) said hold, and lets the others shoot; this line blocked every one of them.
            TacticDiagnostics.Count("chase.jumpShot.jumped");
            Bot.Mover.MarkJump("jumpShot");
        }
        return false;
    }

    private void PickStyle(CloseCombatSettings settings, Enemy enemy)
    {
        _styleCounted = false;
        _tooSlowCounted = false;
        _jumped = false;
        _jumpTime = 0f;
        _landPlantUntil = 0f;
        _prefireDone = false;
        _chestAimCounted = false;
        _wideReached = false;
        _slid = false;
        _slideMissed = false;
        _slideJumpOut = false;
        _side = Bot.Mover.Lean.FindLeanFromBlindCornerAngle(enemy);
        EPersonality personality = Bot.Info.Personality;
        bool pusher = personality == EPersonality.GigaChad || personality == EPersonality.Chad || personality == EPersonality.Wreckless;

        bool confident = false;
        Vector3? lastKnown = enemy.LastKnownPosition;
        Vector3? corner = enemy.VisiblePathPoint;
        if (lastKnown != null && corner != null && (lastKnown.Value - corner.Value).magnitude < 3f)
        {
            var hearing = enemy.Hearing;
            bool heardThere =
                hearing != null && Time.time - hearing.LastHeardSoundTime < 2f && (hearing.LastHeardSoundPosition - corner.Value).magnitude < 4f;
            confident = enemy.TimeSinceSeen < 2.5f || heardThere;
        }
        SAINBotSuppressClass.CalcAmmoRatio(Bot.BotOwner, out int rounds);
        int max = Bot.BotOwner.WeaponManager?.Reload?.MaxBulletCount ?? 0;
        int needed = Mathf.Max(Mathf.RoundToInt(settings.CornerChasePrefireMinRounds), Mathf.CeilToInt(max * 0.4f));
        bool ammoOk = rounds >= needed;
        bool headroom = !Physics.Raycast(Bot.Position + Vector3.up * 1.7f, Vector3.up, 0.7f, LayersMaskController.HighPolyWithTerrainMask);

        // Situation-weighted pick (user 2026-09-29: "not just a random roll - in which situation is which move better, and
        // why"). Each style gets a weight from what the bot knows; the log lists the weights and the reasons.
        float ammoRatio = max > 0 ? rounds / (float)max : 0f;
        var health = Bot.Memory.Health.HealthStatus;
        bool hurt = health == ETagStatus.Injured || health == ETagStatus.BadlyInjured || health == ETagStatus.Dying;
        float lastShotAtMe = enemy.Status.TimeLastShotAtMe;
        bool heHoldsAngle = lastShotAtMe > 0f && Time.time - lastShotAtMe < 3f;
        float weakness = SquadStorm.Weakness(Bot, enemy, out string weakWhy);
        bool fleeing = false;
        if (enemy.EnemyPlayer != null && lastKnown != null)
        {
            Vector3 away = lastKnown.Value - Bot.Position;
            away.y = 0f;
            fleeing = away.sqrMagnitude > 0.01f && Vector3.Dot(enemy.EnemyPlayer.Velocity, away.normalized) > 1.5f;
        }
        var reasons = new System.Text.StringBuilder();
        float wPrefire = 0f, wJump = 0f, wLean = 1f, wPie = 1f;
        if (confident && ammoOk)
        {
            wPrefire = 1.5f * settings.CornerChasePrefireChance / 60f;
            reasons.Append("sure he's at the corner + mag ok -> prefire; ");
            if (enemy.TimeSinceSeen < 1.5f)
            {
                wPrefire += 1.5f;
                reasons.Append("saw him <1.5s ago -> prefire++; ");
            }
            if (heHoldsAngle)
            {
                wPrefire += 1f;
                reasons.Append("he was shooting at me -> he's holding it, prefire+; ");
            }
        }
        // AM test mode (TestModeAlways, sim only): every personality may jump/slide, so the in-game check gets samples
        bool amTest = GlobalSettingsClass.Instance?.General?.AdvancedMovement?.TestModeAlways == true && AdvancedMovementInterop.BotMotionReady;
        if (headroom && (pusher || amTest))
        {
            wJump = 1f * settings.CornerChaseJumpChance / 30f;
            if (heHoldsAngle)
            {
                wJump += 1.5f;
                reasons.Append("he holds the angle -> jump shot beats a held angle; ");
            }
            if (hurt)
            {
                wJump *= 0.4f;
            }
        }
        if (!hurt && ammoRatio > 0.6f)
        {
            wLean += 1f;
            reasons.Append("healthy + ammo -> lean in; ");
        }
        if (fleeing)
        {
            wLean += 1.5f;
            reasons.Append("he's running away -> push fast (lean in); ");
        }
        if (personality == EPersonality.GigaChad || personality == EPersonality.Wreckless)
        {
            wLean += 1f;
        }
        if (hurt || ammoRatio < 0.6f)
        {
            wPie += 2f;
            reasons.Append("hurt/low ammo -> slow pie; ");
        }
        if (weakness < 0.2f)
        {
            wPie += 1.5f;
            reasons.Append($"he's well geared ({weakWhy}) -> careful pie; ");
        }
        else if (weakness >= 0.5f)
        {
            wLean += 1f;
            reasons.Append($"he's weak ({weakWhy}) -> push; ");
        }
        if (personality == EPersonality.Normal)
        {
            wPie += 0.5f;
        }
        // zzap 12-01 (user: "코너 돌 때 슬라이딩 (압박 및 카운터용)", Advanced Movement installed): a pusher may slide past the
        // corner - low and fast under a held angle (counter), or running after a fleeing enemy (pressure). Not hurt (a slide
        // ends crouched in the open).
        var am = GlobalSettingsClass.Instance?.General?.AdvancedMovement;
        float wSlide = 0f;
        if (am != null && am.CornerSlide && (pusher || amTest) && !hurt && AdvancedMovementInterop.BotMotionReady)
        {
            // test mode: often, but the jump shot (and its landing slide) still comes up
            wSlide = am.TestModeAlways ? 2f : am.CornerSlideWeight / 30f;
            if (heHoldsAngle)
            {
                wSlide += 1f;
                reasons.Append("he holds the angle -> a low slide under his aim; ");
            }
            if (fleeing)
            {
                wSlide += 1f;
                reasons.Append("he's running away -> slide after him; ");
            }
            // 12-01 sim-V: picked 2.6 m from the corner standing still -> 0 m/s, missed. A slide needs a run-up.
            Vector3? at = corner ?? lastKnown;
            Vector3 vel = Bot.Player.Velocity;
            vel.y = 0f;
            float atDist = at != null ? (at.Value - Bot.Position).magnitude : 0f;
            if (atDist < 6f && vel.magnitude < 2.5f)
            {
                wSlide = 0f;
                reasons.Append($"corner {atDist:0.0}m at {vel.magnitude:0.0} m/s -> no run-up for a slide; ");
            }
        }
        float total = wPrefire + wJump + wLean + wPie + wSlide;
        float roll = Random.value * total;
        _style = roll < wPrefire ? EStyle.Prefire
            : roll < wPrefire + wJump ? EStyle.JumpShot
            : roll < wPrefire + wJump + wSlide ? EStyle.Slide
            : roll < wPrefire + wJump + wSlide + wLean ? EStyle.LeanIn
            : EStyle.Pie;
        if (am != null && AdvancedMovementInterop.BotMotionReady)
        {
            // Rolled with the style (once per lost-sight episode); the jump needs headroom.
            if (_style == EStyle.Slide && am.SlideJump && headroom)
            {
                _slideJumpOut = TacticDiagnostics.Roll("chase.slideJump", am.TestModeAlways ? 100f : am.SlideJumpChance);
            }
        }
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
            $"[Chase] [{Bot.name}] [{personality}] enemy broke sight {enemy.TimeSinceSeen:0.0}s ago, corner {(corner != null ? (corner.Value - Bot.Position).magnitude : -1f):0.0}m {_side} -> {_style}{(_slideJumpOut ? "+jumpOut" : "")} "
                + $"(weights prefire {wPrefire:0.0} / jump {wJump:0.0} / slide {wSlide:0.0} / lean {wLean:0.0} / pie {wPie:0.0}; mag {rounds}/{max}, headroom {headroom}) because: {reasons}"
        );
    }

    private bool TickPie(Vector3 corner)
    {
        if (_wideReached || _side == LeanSetting.None)
        {
            return false;
        }
        if (_widePoint == null)
        {
            // Swing to the side away from the wall, a bit short of the corner, then slice in.
            Vector3 toCorner = corner - Bot.Position;
            toCorner.y = 0f;
            if (toCorner.sqrMagnitude < 0.25f)
            {
                _wideReached = true;
                return false;
            }
            toCorner.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, toCorner);
            Vector3 away = _side == LeanSetting.Right ? -right : right;
            Vector3 wanted = corner - toCorner * 1.2f + away * 1.8f;
            if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.8f, -1) && Bot.Mover.WalkToPoint(hit.position))
            {
                _widePoint = hit.position;
                TacticDiagnostics.Count("chase.pie.wide");
            }
            else
            {
                _wideReached = true;
                return false;
            }
        }
        if ((_widePoint.Value - Bot.Position).magnitude < 0.6f)
        {
            _wideReached = true;
            return false;
        }
        return true;
    }

    private void TickPrefire(CloseCombatSettings settings, Enemy enemy, Vector3 target)
    {
        if (_prefireDone)
        {
            return;
        }
        float ratio = SAINBotSuppressClass.CalcAmmoRatio(Bot.BotOwner, out int rounds);
        int max = Bot.BotOwner.WeaponManager?.Reload?.MaxBulletCount ?? 0;
        // Keep enough in the magazine to win the fight that follows.
        int reserve = Mathf.Max(5, Mathf.CeilToInt(max * 0.3f));
        if (rounds <= reserve || ratio <= 0f || (_prefireStart > 0f && Time.time - _prefireStart > 1.5f))
        {
            _prefireDone = true;
            Bot.ManualShoot.Reset();
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Chase] [{Bot.name}] prefire stop: mag {rounds}/{max} (keeps {reserve})");
            return;
        }
        if (Bot.ManualShoot.TryShoot(enemy, target, true, EShootReason.Suppress) && _prefireStart < 0f)
        {
            _prefireStart = Time.time;
            TacticDiagnostics.Count("chase.prefire.fired");
        }
    }
}
