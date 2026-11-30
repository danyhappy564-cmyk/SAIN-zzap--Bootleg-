using System.Collections.Generic;
using System.Text;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.Layers.Combat.Solo.Cover;

internal class ShiftCoverAction(BotOwner bot) : BotAction(bot, nameof(ShiftCoverAction)), IBotAction
{
    public override void Update(CustomLayer.ActionData data)
    {
        if (NewPoint == null && FindPointToGo())
        {
            Bot.Mover.SetTargetMoveSpeed(GetSpeed());
            Bot.Mover.SetTargetPose(GetPose());
        }
        else if (NewPoint != null && NewPoint.StraightDistanceStatus == CoverStatus.InCover)
        {
            _reached = NewPoint;
            Bot.Decision.EnemyDecisions.ShiftCoverComplete = true;
        }
        else if (NewPoint != null)
        {
            Bot.Mover.SetTargetMoveSpeed(GetSpeed());
            Bot.Mover.SetTargetPose(GetPose());
            Bot.Mover.GoToCoverPoint(NewPoint, false);
        }
        else
        {
            Bot.Decision.EnemyDecisions.ShiftCoverComplete = true;
        }
    }

    public override void OnSteeringTicked()
    {
        Enemy enemy = Bot.GoalEnemy;
        if (!Shoot.ShootAnyVisibleEnemies(enemy) && !Bot.Suppression.TrySuppressAnyEnemy(enemy, Bot.EnemyController.KnownEnemies)) { }
        Bot.Steering.SteerByPriority(enemy);
    }

    private float GetSpeed()
    {
        var settings = Bot.Info.PersonalitySettings;
        return Bot.HasEnemy ? settings.Cover.MoveToCoverHasEnemySpeed : settings.Cover.MoveToCoverNoEnemySpeed;
    }

    private float GetPose()
    {
        var settings = Bot.Info.PersonalitySettings;
        return Bot.HasEnemy ? settings.Cover.MoveToCoverHasEnemyPose : settings.Cover.MoveToCoverNoEnemyPose;
    }

    private bool FindPointToGo()
    {
        if (NewPoint != null)
        {
            return true;
        }

        // zzap (2026-11-30, from COMET by Chazut, MIT - "Native SeekCover to ShiftCover handoff", Client/ShiftCoverOrigin.cs): the cover SeekCover just left, once.
        var coverInUse = Bot.Cover.CoverInUse ?? _origin;
        _origin = null;
        if (coverInUse != null)
        {
            if (NewPoint == null)
            {
                if (!UsedPoints.Contains(coverInUse))
                {
                    UsedPoints.Add(coverInUse);
                }

                List<CoverPoint> coverPoints = Bot.Cover.CoverFinder.CoverPoints;

                for (int i = 0; i < coverPoints.Count; i++)
                {
                    CoverPoint shiftCoverTarget = coverPoints[i];

                    if (shiftCoverTarget.CoverHeight > coverInUse.CoverHeight && !UsedPoints.Contains(shiftCoverTarget))
                    {
                        for (int j = 0; j < UsedPoints.Count; j++)
                        {
                            if (
                                (UsedPoints[j].Position - shiftCoverTarget.Position).sqrMagnitude > 5f
                                && Bot.Mover.GoToCoverPoint(shiftCoverTarget, false)
                            )
                            {
                                NewPoint = shiftCoverTarget;
                                return true;
                            }
                        }
                    }
                }
            }
            if (NewPoint == null)
            {
                Bot.Decision.EnemyDecisions.ShiftCoverComplete = true;
            }
        }
        return false;
    }

    public override void Start()
    {
        base.Start();
        Bot.Decision.EnemyDecisions.ShiftCoverComplete = false;
        _reached = null;
        _origin = Bot.Cover.TakeShiftOrigin(Bot.GoalEnemy);
        if (_origin != null)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.shift.originHandedOff");
        }
    }

    private CoverPoint _origin;
    private CoverPoint _reached;
    private const float SHIFT_REACHED_DIST = 3f;

    private readonly List<CoverPoint> UsedPoints = new();
    private CoverPoint NewPoint;

    public override void Stop()
    {
        base.Stop();
        // zzap (2026-11-30): hand the taller point reached to the SeekCover that follows (SAINCoverClass.TakeShiftedCover).
        // ContinueShiftCover ends the shift once the bot stops moving, usually 1-3 m short of the 1 m "in cover" mark (Customs
        // raid: 6 of 6 shifts) - stopping within 3 m counts as reached, as BotDecisionManager does for a stalled run to cover.
        CoverPoint reached = _reached;
        if (reached == null && NewPoint != null
            && (NewPoint.StraightDistanceStatus == CoverStatus.InCover || NewPoint.GetDistance(Bot.Position) < SHIFT_REACHED_DIST))
        {
            reached = NewPoint;
        }
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(
            reached != null ? "cover.shift.stop.reached" : NewPoint != null ? "cover.shift.stop.notReached" : "cover.shift.stop.noPoint");
        if (reached != null)
        {
            Bot.Cover.HandOverShiftedCover(reached, Bot.GoalEnemy);
        }
        _reached = null;
        NewPoint = null;
        _origin = null;
        UsedPoints.Clear();
    }

    public override void BuildDebugText(StringBuilder stringBuilder)
    {
        stringBuilder.AppendLine("Shift Cover Info");
        var cover = Bot.Cover;
        stringBuilder.AppendLabeledValue("CoverFinder State", $"{cover.CurrentCoverFinderState}", Color.white, Color.yellow, true);
        stringBuilder.AppendLabeledValue("Cover Count", $"{cover.CoverPoints.Count}", Color.white, Color.yellow, true);
        if (NewPoint != null)
        {
            stringBuilder.AppendLine("Cover In Use");
            stringBuilder.AppendLabeledValue("Status", $"{NewPoint.StraightDistanceStatus}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Height / Value",
                $"{NewPoint.CoverHeight} {NewPoint.HardData.Value}",
                Color.white,
                Color.yellow,
                true
            );
            stringBuilder.AppendLabeledValue("Path Length", $"{NewPoint.PathData.PathLength}", Color.white, Color.yellow, true);
            stringBuilder.AppendLabeledValue(
                "Straight Distance",
                $"{(NewPoint.Position - Bot.Position).magnitude}",
                Color.white,
                Color.yellow,
                true
            );
        }
    }
}
