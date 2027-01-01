using System.Text;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using SAIN.Helpers;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.Layers.Combat.Solo.Cover;

internal class SeekCoverAction(BotOwner bot) : BotAction(bot, nameof(SeekCoverAction)), IBotAction
{
    public override void Update(CustomLayer.ActionData data)
    {
        Enemy enemy = Bot.GoalEnemy;
        // zzap (1.1.3): withdrawing with no cover around - it runs away from the enemy, and the cover search must not turn it back.
        if (Bot.Decision.Avoidance.Escaping(Bot))
        {
            return;
        }
        Bot.Cover.UpdateCover(enemy);
        // zzap (2026-11-30): with Advanced Movement installed, a sprint to cover under fire may end in a slide.
        if (BotAdvancedMoves.IsMoving(Bot.Player) || TryCoverSlide(enemy) || TryEvasive(enemy))
        {
            return;
        }

        if (Bot.Cover.CoverInUse == null)
        {
            // zzap (SAIN 5.0.0 RC5.2): the extra "!" meant only a crawling bot, or one with no path, set its pose here.
            if (!Bot.Mover.Running && Bot.Mover.ActivePath?.Crawling != true)
            {
                Bot.Mover.Pose.SetPoseToCover(enemy);
            }

            return;
        }

        if (Bot.Info.FileSettings.Move.PRONE_TOGGLE && GlobalSettingsClass.Instance.Move.PRONE_TOGGLE)
        {
            if (
                !Bot.Cover.TrySetProneConditional(enemy)
                && enemy != null
                && enemy.IsVisible
                && Bot.Player.MovementContext.CanProne
                && Bot.Player.PoseLevel <= 0.1
                && BotOwner.WeaponManager.Reload.Reloading
            )
            {
                Bot.Mover.Prone.SetProne(true);
            }
        }
        if (!Bot.Player.IsInPronePose)
        {
            Bot.Mover.Pose.SetPoseToCover(enemy);
        }
    }

    public override void OnSteeringTicked()
    {
        Enemy enemy = Bot.GoalEnemy;
        // zzap (10/14 sim F8 mark #7, user: "walks slowly sideways shooting, then dies"): walking (not sprinting - legs gone)
        // to cover with the gun out of action (reloading / meds in hand), the bot still faced the enemy and went backwards at
        // 1.1 m/s. It can't shoot anyway - face the way it walks (EFT walks forward faster than backward).
        if (CantShootWhileWalkingToCover())
        {
            Bot.Aim.LoseAimTarget();
            Bot.Steering.LookToMovingDirection();
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn && Time.time > _nextFaceCount)
            {
                _nextFaceCount = Time.time + 5f;
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.faceMoveWhileBusy");
            }
            return;
        }
        if (!Shoot.ShootAnyVisibleEnemies(enemy) && !Bot.Suppression.TrySuppressAnyEnemy(enemy, Bot.EnemyController.KnownEnemies))
        {
            Bot.Aim.LoseAimTarget();
            Bot.Suppression.ResetSuppressing();
            // zzap (10/14 21:07 sim, oddity backWalk 22 of 24 in SeekCover): walking (legs broken = no sprint, or the run not
            // started yet) with the enemy out of sight 40-200 m away, the bot kept looking at the last known spot and walked
            // backwards for seconds. The close-combat rule (enemy within 30 m seen in the last 4 s -> walk facing it) and
            // fresh fire still keep the eyes on the enemy; anything else faces the walk.
            if (FaceWalkNoThreat(enemy))
            {
                Bot.Steering.LookToMovingDirection();
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn && Time.time > _nextFaceCount)
                {
                    _nextFaceCount = Time.time + 5f;
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.faceMoveNoThreat");
                }
                return;
            }
        }
        if (!Bot.Steering.SteerByPriority(enemy, false))
        {
            Bot.Steering.LookToLastKnownEnemyPosition(enemy);
        }
        checkSetLean();
    }

    private float _nextFaceCount;

    private bool CantShootWhileWalkingToCover()
    {
        var cover = CoverAhead();
        // 2026-10-20 (2nd sim, backWalk 12 of 12 in SeekCover, 8 with a leg at 0 hp): Mover.Running is "wants to sprint", which stays
        // true for a bot that can't sprint - ask whether it really sprints (a sprint faces the way it runs by itself).
        if (cover == null || cover.BotInThisCover || Bot.Player.IsSprintEnabled || Bot.Player.Velocity.magnitude < 0.5f)
        {
            return false;
        }
        if ((cover.Position - Bot.Position).sqrMagnitude < FACE_THREAT_NEAR_COVER * FACE_THREAT_NEAR_COVER)
        {
            return false;
        }
        return BotOwner.WeaponManager?.Reload?.Reloading == true || BotOwner.Medecine?.Using == true;
    }

    // 2026-10-20 (1st stage, wallStare in cover 27 -> 55 after the sprint fix): both rules read CoverInUse, which is null while
    // walking to the cover (the journal's cover=none) - so the bot faced the walk right into the cover and stood there facing its
    // wall, and the busy rule never ran at all. Read the cover it is walking to, and turn back to the threat for the last 3 m.
    private const float FACE_THREAT_NEAR_COVER = 3f;

    /// <summary>zzap 11-30 (user, INBOX #118): on the run under pressure - a desperate dive, or a zig-zag slide when running away.</summary>
    private bool TryEvasive(Enemy enemy)
    {
        if (enemy == null || !AdvancedMovementInterop.BotMotionReady || !Bot.Player.IsSprintEnabled)
        {
            return false;
        }
        var memory = BotOwner.Memory;
        bool fire = memory != null && memory.UnderFireTime > 0f && Time.time - memory.UnderFireTime < 2f;
        bool seen = enemy.IsVisible;
        if (!fire && !seen)
        {
            return false;
        }
        Vector3 threat = enemy.KnownPlaces.LastKnownPosition ?? enemy.EnemyPosition;
        CoverPoint point = Bot.Cover.CoverPoint_MovingTo;
        float coverDistance = point != null ? (point.Position - Bot.Position).magnitude : 99f;
        return BotAdvancedMoves.TryEvasiveMove(Bot, threat, coverDistance, fire ? (seen ? "fire+seen" : "fire") : "seen");
    }

    private const float COVER_SLIDE_SEEN_RANGE = 50f;
    private const float COVER_SLIDE_FACEOFF_RANGE = 20f;

    private bool TryCoverSlide(Enemy enemy)
    {
        if (!AdvancedMovementInterop.BotMotionReady || !Bot.Player.IsSprintEnabled)
        {
            return false;
        }
        CoverPoint point = Bot.Cover.CoverPoint_MovingTo;
        if (point == null || point.BotInThisCover)
        {
            return false;
        }
        var memory = BotOwner.Memory;
        // Shot at or saw the enemy in the last 3 s. (11-30 this was cut to 2 s / in sight now after w003; the user then said a
        // slide "for no reason" is fine - w003's problem was the standing body - and cover slides had become rare. Restored.)
        bool fire = memory != null && memory.UnderFireTime > 0f && Time.time - memory.UnderFireTime < 3f;
        bool seen = enemy != null && (enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 3f));
        // zzap 12-01 (user chose "A" after the journal review: 12 of 73 cover slides with the enemy 63-119 m off, unseen, no
        // shots): seeing the enemy alone counts only when it is within COVER_SLIDE_SEEN_RANGE; shots still count at any range.
        if (!fire && seen && (enemy.EnemyPosition - Bot.Position).sqrMagnitude > COVER_SLIDE_SEEN_RANGE * COVER_SLIDE_SEEN_RANGE)
        {
            return false;
        }
        // zzap 12-01 (user on factory-air-fix w011 - sliding into cover 15 m from an enemy it is looking at: "이런 상황 좋았는데 잘
        // 안나오는거 같더라"): a close face-off (enemy in sight now, within COVER_SLIDE_FACEOFF_RANGE) rolls twice the chance.
        bool faceOff = enemy != null && enemy.IsVisible && (enemy.EnemyPosition - Bot.Position).sqrMagnitude <= COVER_SLIDE_FACEOFF_RANGE * COVER_SLIDE_FACEOFF_RANGE;
        string why = (fire ? (seen ? "fire+seen" : "fire") : "seen") + (faceOff ? " face-off" : "");
        return (fire || seen) && BotAdvancedMoves.TryCoverSlide(Bot, point, point.Position, why, faceOff);
    }

    private CoverPoint CoverAhead()
    {
        return Bot.Cover.CoverInUse ?? Bot.Cover.CoverPoint_MovingTo;
    }

    private bool FaceWalkNoThreat(Enemy enemy)
    {
        if (Bot.Player.IsSprintEnabled || !Bot.Mover.Moving || Bot.Player.Velocity.magnitude < 0.5f)
        {
            return false;
        }
        var cover = CoverAhead();
        if (cover != null && (cover.BotInThisCover || (cover.Position - Bot.Position).sqrMagnitude < FACE_THREAT_NEAR_COVER * FACE_THREAT_NEAR_COVER))
        {
            return false;
        }
        var memory = BotOwner.Memory;
        if (memory != null && memory.UnderFireTime > 0f && Time.time - memory.UnderFireTime < 3f)
        {
            return false;
        }
        if (enemy == null)
        {
            return true;
        }
        if (enemy.IsVisible)
        {
            return false;
        }
        var close = GlobalSettingsClass.Instance?.General?.CloseCombat;
        float seenWithin = close?.SeenWithin ?? 4f;
        float distance = close?.Distance ?? 30f;
        return !(enemy.Seen
            && enemy.TimeSinceSeen < seenWithin
            && enemy.KnownPlaces.LastKnownPosition is Vector3 known
            && (known - Bot.Position).sqrMagnitude < distance * distance);
    }

    private void checkSetLean()
    {
        if (
            !Bot.Info.FileSettings.Move.LEAN_INCOVER_TOGGLE
            || !GlobalSettingsClass.Instance.Move.LEAN_INCOVER_TOGGLE
            || Bot.Suppression.IsSuppressed
            || Bot.Decision.CurrentSelfDecision != ESelfActionType.None
        )
        {
            Bot.Mover.Lean.FastLean(LeanSetting.None);
            CurrentLean = LeanSetting.None;
            return;
        }

        if (CurrentLean != LeanSetting.None && ShallHoldLean())
        {
            Bot.Mover.Lean.FastLean(CurrentLean);
            ChangeLeanTimer = Time.time + 0.66f;
            return;
        }

        if (ChangeLeanTimer < Time.time)
        {
            setLean();
        }
    }

    private void setLean()
    {
        LeanSetting newLean;
        switch (CurrentLean)
        {
            case LeanSetting.Left:
            case LeanSetting.Right:
                newLean = LeanSetting.None;
                ChangeLeanTimer = Time.time + Random.Range(0.75f, 4f);
                break;

            default:
                newLean = Bot.Mover.Lean.FindLeanFromBlindCornerAngle(Bot.GoalEnemy);
                //if (newLean == LeanSetting.None)
                //{
                //    newLean = EFTMath.RandomBool() ? LeanSetting.Left : LeanSetting.Right;
                //}
                ChangeLeanTimer = Time.time + Random.Range(0.5f, 2f);
                break;
        }

        if (checkLeanIntoObject(newLean))
        {
            return;
        }
        CurrentLean = newLean;
        Bot.Mover.Lean.FastLean(newLean);
    }

    private const float RAYCAST_LEAN_HITOBJECT_DIST = 0.5f;

    private bool checkLeanIntoObject(LeanSetting lean)
    {
        Vector3 headPos = Bot.Transform.EyePosition;
        Vector3 leanDirection = lean == LeanSetting.Right ? Bot.Transform.Right() : Bot.Transform.Left();
        switch (lean)
        {
            case LeanSetting.Right:
            case LeanSetting.Left:
                // zzap (SAIN 5.0.0 RC5.2): this takes an end point; a bare direction checked towards the map's origin instead of beside the head.
                return Vector.Raycast(headPos, headPos + leanDirection * RAYCAST_LEAN_HITOBJECT_DIST, LayersMaskController.HighPolyWithTerrainMask);

            default:
                return false;
        }
    }

    private bool ShallHoldLean()
    {
        if (Bot.Suppression.IsSuppressed)
        {
            return false;
        }
        Enemy enemy = Bot.GoalEnemy;
        if (enemy == null || !enemy.Seen)
        {
            return false;
        }
        if (enemy.IsVisible && enemy.CanShoot)
        {
            return true;
        }
        if (enemy.TimeSinceSeen < 3f)
        {
            return true;
        }
        return false;
    }

    private LeanSetting CurrentLean;
    private float ChangeLeanTimer;

    public override void Start()
    {
        base.Start();
        ChangeLeanTimer = Time.time + 2f;
        Bot.Mover.SetTargetMoveSpeed(1f);
        // zzap (2026-11-30): after a ShiftCover reached its point, hold that point instead of walking back to the old cover.
        // Retreat runs this action too and keeps looking for cover farther away.
        if (Bot.Decision.CurrentCombatDecision != ECombatDecision.SeekCover)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.shift.take.notSeekCover." + Bot.Decision.CurrentCombatDecision);
        }
        else if (Bot.Cover.TakeShiftedCover(Bot.GoalEnemy))
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.shift.reachedHandedOver");
        }
    }

    public override void Stop()
    {
        base.Stop();
        Bot.Mover.DogFight.ResetDogFightStatus();
        Bot.Suppression.ResetSuppressing();
        // zzap (2026-11-30, from COMET by Chazut, MIT - "Native SeekCover to ShiftCover handoff", Client/ShiftCoverOrigin.cs): hand the cover to a ShiftCover starting now.
        if (Bot.Decision.CurrentCombatDecision == ECombatDecision.ShiftCover)
        {
            Bot.Cover.StopSeekingCoverForShift(Bot.GoalEnemy);
        }
        else
        {
            Bot.Cover.StopSeekingCover();
        }
    }

    public override void BuildDebugText(StringBuilder stringBuilder)
    {
        stringBuilder.AppendLine("Cover Info");
        if (Bot == null)
        {
            return;
        }

        var cover = Bot.Cover;
        stringBuilder.AppendLabeledValue("Cover Seeking State", $"{cover.CoverSeekingState}", Color.white, Color.yellow, true);
        stringBuilder.AppendLabeledValue("Running To Cover", $"{cover.SprintingToCover}", Color.white, Color.yellow, true);
        //stringBuilder.AppendLabeledValue("CoverFinder State", $"{cover.CurrentCoverFinderState}", Color.white, Color.yellow, true);
        stringBuilder.AppendLabeledValue("Cover Count", $"{cover.CoverPoints.Count}", Color.white, Color.yellow, true);
        DebugOverlay.AddMoveData(Bot, stringBuilder);
        CoverPoint point = Bot.Cover.CoverInUse;
        if (point != null)
        {
            stringBuilder.AppendLine($"Holding In Cover [{point.HardData.Id}]");
            stringBuilder.AppendLabeledValue("Path Length Status", $"{point.PathDistanceStatus}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Straight Distance Status",
                $"{point.StraightDistanceStatus}",
                Color.white,
                Color.yellow,
                true
            );
            stringBuilder.AppendLabeledValue(
                "Height / Value",
                $"{point.CoverHeight} {point.HardData.Value}",
                Color.white,
                Color.yellow,
                true
            );
            stringBuilder.AppendLabeledValue("Path Length", $"{point.PathData.PathLength}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Distance",
                $"{point.GetDistance(Bot.Transform.NavData.Position)}",
                Color.white,
                Color.yellow,
                true
            );
        }
        point = Bot.Cover.CoverPoint_MovingTo;
        if (point != null)
        {
            stringBuilder.AppendLine($"Moving To Cover [{point.HardData.Id}]");
            stringBuilder.AppendLabeledValue("Path Length Status", $"{point.PathDistanceStatus}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue("Status", $"{point.StraightDistanceStatus}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Height / Value",
                $"{point.CoverHeight} {point.HardData.Value}",
                Color.white,
                Color.yellow,
                true
            );
            stringBuilder.AppendLabeledValue("Path Length", $"{point.PathData.PathLength}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Distance",
                $"{point.GetDistance(Bot.Transform.NavData.Position)}",
                Color.white,
                Color.yellow,
                true
            );
        }
    }
}
