using DrakiaXYZ.BigBrain.Brains;
using EFT;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.Layers.Combat.Solo;

internal class RushEnemyAction(BotOwner bot) : BotAction(bot, nameof(RushEnemyAction)), IBotAction
{
    public override void Update(CustomLayer.ActionData data)
    {
        Bot.Mover.SetTargetPose(1f);
        Bot.Mover.SetTargetMoveSpeed(1f);
        updateRushBehavior();
    }

    private void updateRushBehavior()
    {
        _enemy = Bot.GoalEnemy;
        VulnerableRush.TickRush(Bot, _enemy);
        if (_enemy == null)
        {
            Bot.Steering.SteerByPriority(null, true);
        }
        else if (_enemy.InLineOfSight)
        {
            _chase?.Reset();
            enemyInSight();
        }
        else
        {
            // zzap: corner chase (lean in / slow pie / jump shot / prefire) once the enemy's corner is close.
            _chase ??= new CornerChase(Bot);
            if (!_chase.Tick(_enemy))
            {
                checkUpdateMove();
            }
            if (_chase.Style == CornerChase.EStyle.None)
            {
                checkJump();
            }
        }
    }

    private void enemyInSight()
    {
        // zzap 11-30 (user, INBOX #117, Advanced Movement installed): an aggressive rusher that just got eyes on the enemy may
        // slide at it instead of dropping the sprint; mid-slide nothing to steer - OnSteeringTicked keeps aiming and firing.
        if (BotAdvancedMoves.IsMoving(Bot.Player) || BotAdvancedMoves.TryRushSlide(Bot, _enemy))
        {
            return;
        }
        if (checkJumpEnemyInSight())
        {
            return;
        }
        if (Bot.Mover.Running)
        {
            Bot.Mover.ActivePath?.RequestEndSprint(ESprintUrgency.None, "enemy in sight");
        }

        Bot.Mover.DogFight.DogFightMove(true, _enemy);
    }

    public override void OnSteeringTicked()
    {
        if (!Shoot.ShootAnyVisibleEnemies(_enemy))
        {
            if (_chase?.RunInLook == true && Bot.Steering.LookToMovingDirection(true))
            {
                // zzap 12-01: corner slide run-in - eyes down the run so the sprint holds (CornerChase.RunInLook)
                return;
            }
            if (_chase?.LookPoint != null)
            {
                // Corner chase: eyes (and the prefire) on the corner he went around.
                Bot.Steering.LookToPoint(_chase.LookPoint.Value);
                return;
            }
            Bot.Suppression.TrySuppressAnyEnemy(_enemy, Bot.EnemyController.KnownEnemies);
        }
        if (!Bot.Steering.SteerByPriority(_enemy, false))
        {
            Bot.Steering.LookToLastKnownEnemyPosition(_enemy);
        }
    }

    private void checkJump()
    {
        if (!Bot.Info.FileSettings.Move.JUMP_TOGGLE || !GlobalSettingsClass.Instance.Move.JUMP_TOGGLE)
        {
            return;
        }
        if (_shallTryJump && TryJumpTimer < Time.time && Bot.Player.IsSprintEnabled)
        {
            //&& Bot.Enemy.Path.PathDistance > 3f
            Vector3[] corners = _enemy.Path.PathCorners;
            int cornerCount = _enemy.Path.PathCornerCount;
            if (cornerCount > 2 && (corners[cornerCount - 2] - Bot.Position).sqrMagnitude < 1f)
            {
                TryJumpTimer = Time.time + 3f;
                // zzap 12-02 (user: "기존 점프샷도 되고 질주 점프 슬라이딩 샷도 되게"): Advanced Movement installed - a sprint slide
                // shot along the path past the corner instead of the jump, sometimes; otherwise the jump as before.
                if (BotAdvancedMoves.TrySprintSlideShot(Bot, _enemy, false, corners[cornerCount - 1] - corners[cornerCount - 2]))
                {
                    return;
                }
                if (Bot.Mover.TryJumpMoving(Bot.Player.Velocity, RUSH_JUMP_MIN_SPEED)) Bot.Mover.MarkJump("rush");
            }
        }
    }

    // zzap (user 2026-10-20, 2nd sim 224327 mark #4: "it looked like a jump shot on the spot"): the bunny hop jumped every
    // 0.5 s with no speed check, so a rusher that had stopped in front of its enemy hopped straight up. Every rush jump now
    // needs the bot already running (EFT keeps the take-off speed).
    private const float RUSH_JUMP_MIN_SPEED = 2f;

    /// <returns>true = a sprint slide shot started instead of the jump (the caller leaves the bot to it).</returns>
    private bool checkJumpEnemyInSight()
    {
        if (!Bot.Info.FileSettings.Move.JUMP_TOGGLE || !GlobalSettingsClass.Instance.Move.JUMP_TOGGLE)
        {
            return false;
        }
        if (_shallTryJump)
        {
            if (_shallBunnyHop)
            {
                if (Bot.Mover.TryJumpMoving(Bot.Player.Velocity, RUSH_JUMP_MIN_SPEED)) Bot.Mover.MarkJump("rush");
            }
            else if (TryJumpTimer < Time.time && Bot.Player.IsSprintEnabled)
            {
                TryJumpTimer = Time.time + 3f;
                // zzap 12-02 (user: "기존 점프샷도 되고 질주 점프 슬라이딩 샷도 되게"): Advanced Movement installed - a sprint slide
                // shot at the enemy in front instead of this jump shot, sometimes; otherwise the jump shot as before.
                if (BotAdvancedMoves.TrySprintSlideShot(Bot, _enemy, true))
                {
                    return true;
                }
                // zzap (2026-10-20, 1st-stage review): the chance roll ignored CanBunnyHop; disabled personalities must not roll or start it.
                if (Bot.Info.PersonalitySettings.Rush.CanBunnyHop && !_shallBunnyHop && SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Roll($"bunnyHop.{Bot.Info.Personality}", Bot.Info.PersonalitySettings.Rush.BunnyHopChance))
                {
                    _shallBunnyHop = true;
                }
                if (Bot.Mover.TryJumpMoving(Bot.Player.Velocity, RUSH_JUMP_MIN_SPEED)) Bot.Mover.MarkJump("rush");
            }
        }
        return false;
    }

    private void checkUpdateMove()
    {
        if (_updateMoveTime < Time.time)
        {
            if (updateMove(_enemy))
            {
                _updateMoveTime = Time.time + 2f;
                return;
            }
            _updateMoveTime = Time.time + 0.1f;
        }
    }

    private Vector3 _lastMovePos;

    private const float CHANGE_MOVE_THRESHOLD = 1f;

    private float TryJumpTimer;

    private bool updateMove(Enemy enemy)
    {
        Vector3? lastKnown = enemy.KnownPlaces.LastKnownPosition;
        if (lastKnown == null)
        {
            return false;
        }

        var sprintController = Bot.Mover;
        float pathDistance = enemy.Path.PathLength;
        if (pathDistance <= 1f && sprintController.Moving)
        {
            return true;
        }
        if (sprintController.Moving && (_lastMovePos - lastKnown.Value).sqrMagnitude < CHANGE_MOVE_THRESHOLD)
        {
            return true;
        }
        _lastMovePos = lastKnown.Value;
        if (
            pathDistance > BotOwner.Settings.FileSettings.Move.RUN_TO_COVER_MIN
            && sprintController.RunToPointByWay(enemy.Path.PathToEnemy, true, -1, ESprintUrgency.High, true)
        )
        {
            return true;
        }
        if (sprintController.Running)
        {
            return true;
        }
        if (Bot.Mover.WalkToPointByWay(enemy.Path.PathToEnemy))
        {
            return true;
        }
        return false;
    }

    private bool _shallBunnyHop = false;
    private float _updateMoveTime = 0f;

    public override void Start()
    {
        base.Start();
        _shallTryJump =
            Bot.Info.PersonalitySettings.Rush.CanJumpCorners
            //&& Bot.Decision.CurrentSquadDecision != SquadDecision.PushSuppressedEnemy
            && SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Roll($"rushJumpCorners.{Bot.Info.Personality}", Bot.Info.PersonalitySettings.Rush.JumpCornerChance);

        _shallBunnyHop = false;
    }

    private Enemy _enemy;
    private bool _shallTryJump = false;
    private CornerChase _chase;

    public override void Stop()
    {
        _chase?.Reset();
        base.Stop();
        Bot.Mover.DogFight.ResetDogFightStatus();
    }
}
