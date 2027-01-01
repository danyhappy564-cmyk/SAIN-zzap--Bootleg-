using DrakiaXYZ.BigBrain.Brains;
using EFT;
using SAIN.Helpers;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.Models.PlayerData;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.Layers.Combat.Solo;

public class StandAndShootAction(BotOwner bot) : BotAction(bot, nameof(StandAndShootAction)), IBotAction
{
    public override void Update(CustomLayer.ActionData data)
    {
        Enemy enemy = Bot.GoalEnemy;
        if (SidestepForShot(enemy))
        {
            return;
        }
        if (_diamond != null && _diamond.Tick(enemy, 3f))
        {
            return;
        }
        //if (!shallMoveShoot)
        //{
        Bot.Mover.Pose.SetPoseToCover(enemy);
        //}
        UpdateLongRangeSidestep(enemy);
    }

    // zzap (SAIN 5.0.0-rc4, own fix by Fums): a squadmate in the line of fire made the bot stand there with its gun up until he
    // moved. After 0.75 s of that it steps 2-3 m to the side away from him, at most twice.
    private const float BLOCKED_TIME = 0.75f;
    private const float SIDESTEP_COOLDOWN = 2.5f;
    private const float SIDESTEP_TIME = 1.5f;
    private const int SIDESTEP_MAX = 2;
    private static readonly float[] _sidestepDistances = [2f, 3f];
    private float _blockedSince = -1f;
    private float _nextSidestep;
    private float _sidestepUntil;
    private int _sidesteps;

    /// <summary>True while the bot walks its side step.</summary>
    private bool SidestepForShot(Enemy enemy)
    {
        float now = Time.time;
        if (now < _sidestepUntil)
        {
            if (Bot.Mover.Moving)
            {
                return true;
            }
            _sidestepUntil = 0f;
        }
        if (enemy == null || !enemy.IsVisible || Bot.FriendlyFire.FriendlyFireStatus != FriendlyFireStatus.FriendlyBlock
            || GlobalSettingsClass.Instance?.General?.SquadCombat?.SidestepForShot != true)
        {
            _blockedSince = -1f;
            return false;
        }
        if (_blockedSince < 0f)
        {
            _blockedSince = now;
            return false;
        }
        if (now - _blockedSince < BLOCKED_TIME || now < _nextSidestep || _sidesteps >= SIDESTEP_MAX || Bot.Mover.Moving
            || Bot.Player.IsInPronePose || BotAdvancedMoves.IsMoving(Bot.Player))
        {
            return false;
        }
        _nextSidestep = now + SIDESTEP_COOLDOWN;
        _blockedSince = -1f;
        if (!TrySidestep(enemy))
        {
            TacticDiagnostics.Count("squad.sidestep.noRoom");
            return false;
        }
        _sidesteps++;
        _sidestepUntil = now + SIDESTEP_TIME;
        _diamond?.Stop();
        TacticDiagnostics.Count("squad.sidestep.done");
        return true;
    }

    private bool TrySidestep(Enemy enemy)
    {
        if (!Bot.Transform.NavData.IsOnNavMesh)
        {
            return false;
        }
        Vector3 position = Bot.Position;
        Vector3 toEnemy = enemy.EnemyPosition - position;
        toEnemy.y = 0f;
        float distance = toEnemy.magnitude;
        if (distance < 0.5f)
        {
            return false;
        }
        toEnemy /= distance;
        Vector3 right = new(toEnemy.z, 0f, -toEnemy.x);

        // Which side is he on: the squadmate between us and the enemy who is nearest the line.
        float friendSide = 0f;
        float nearest = float.MaxValue;
        var members = Bot.Squad?.Members;
        if (members != null)
        {
            foreach (var member in members.Values)
            {
                if (member == null || member == Bot || member.IsDead)
                {
                    continue;
                }
                Vector3 offset = member.Position - position;
                float along = Vector3.Dot(offset, toEnemy);
                if (along <= 0f || along > distance)
                {
                    continue;
                }
                float side = Vector3.Dot(offset, right);
                if (Mathf.Abs(side) < nearest)
                {
                    nearest = Mathf.Abs(side);
                    friendSide = side;
                }
            }
        }
        float away = friendSide > 0f ? -1f : friendSide < 0f ? 1f : EFTMath.RandomBool() ? 1f : -1f;
        return StepTo(position, right * away) || StepTo(position, right * -away);
    }

    private bool StepTo(Vector3 position, Vector3 side)
    {
        foreach (float distance in _sidestepDistances)
        {
            if (NavMesh.SamplePosition(position + side * distance, out var hit, 0.8f, -1)
                && (hit.position - position).sqrMagnitude >= 1f
                && !NavMesh.Raycast(position, hit.position, out _, -1)
                && Bot.Mover.WalkToPoint(hit.position, true))
            {
                return true;
            }
        }
        return false;
    }

    private bool shallMoveShoot = false;
    private DiamondStepper _diamond;

    private readonly LongRangeSidestep _longRange = new();

    // Some bots are calmer than others.
    private readonly float _longRangeHabit = Random.Range(0.75f, 1.25f);

    private float LongRangePause
    {
        get
        {
            return GlobalSettingsClass.Instance.Move.LONG_RANGE_SIDESTEP_PAUSE
                * Bot.Info.PersonalitySettings.General.LongRangeSidestepPauseMultiplier
                * _longRangeHabit;
        }
    }

    // zzap (from SAIN 5.0.0 RC5.2, MIT): past 50 m a PMC used to stop dead for as long as it could see its enemy. Nearer, the diamond steps do this.
    private void UpdateLongRangeSidestep(Enemy enemy)
    {
        float now = Time.time;
        if (_longRange.Moving)
        {
            if (_longRange.Finish(now, Bot.Mover.Moving, LongRangePause, enemy?.RealDistance ?? 0f, Random.value) && Bot.Mover.Moving)
            {
                Bot.Mover.Stop();
            }

            return;
        }

        if (
            enemy == null
            || !Bot.Info.Profile.IsPMC
            || !GlobalSettingsClass.Instance.Move.LONG_RANGE_SIDESTEP_TOGGLE
            || enemy.RealDistance < LongRangeSidestep.MIN_DISTANCE
            || !enemy.IsVisible
            || Bot.Player.IsInPronePose
            || Bot.Mover.Moving
            || BotAdvancedMoves.IsMoving(Bot.Player)
            || !Bot.Transform.NavData.IsOnNavMesh
            || !_longRange.Due(now, Bot.BotOwner.ShootData.Shooting)
        )
        {
            return;
        }

        // Something to hide behind is worth more than moving about.
        if (Bot.Mover.Pose.ObjectInFront || Bot.Cover.CheckLimbsForCover(enemy))
        {
            _longRange.Blocked(now);
            return;
        }

        float distance = enemy.RealDistance;
        if (_longRange.Skip(now, LongRangePause, distance, Random.value, Random.value))
        {
            return;
        }

        int side = _longRange.Side(Random.value);
        float length = LongRangeSidestep.Length(distance, Random.value);
        if (!StepAside(enemy, side, length))
        {
            side = -side;
            if (!StepAside(enemy, side, length))
            {
                _longRange.Blocked(now);
                return;
            }
        }

        _longRange.Moved(now, side);
        TacticDiagnostics.Count("stand.longRangeSidestep");
        float hold = LongRangeSidestep.HoldFire(length, Random.value);
        if (hold > 0f)
        {
            Bot.BotOwner.ShootData.BlockFor(hold);
        }
    }

    private bool StepAside(Enemy enemy, int side, float length)
    {
        Vector3 from = Bot.Transform.NavData.Position;
        Vector3 toEnemy = enemy.EnemyPosition - from;
        toEnemy.y = 0f;
        Vector3 forward = toEnemy.normalized;
        Vector3 right = new(forward.z, 0f, -forward.x);
        // Not on a ruler: up to a third of the step goes towards the enemy or away from it.
        Vector3 wanted = from + (right * side + forward * Random.Range(-0.35f, 0.35f)).normalized * length;
        if (!NavMesh.SamplePosition(wanted, out var hit, 0.75f, -1) || Mathf.Abs(hit.position.y - from.y) > 1f)
        {
            return false;
        }

        Vector3 to = hit.position;
        if (NavMesh.Raycast(from, to, out _, -1))
        {
            return false;
        }

        // From there it has to be able to go on shooting.
        Vector3 eyes = to + (Bot.Transform.EyePosition - Bot.Position);
        if (Physics.Linecast(eyes, enemy.EnemyPosition + Vector3.up * 1.2f, LayersMaskController.HighPolyWithTerrainMask))
        {
            return false;
        }

        return Bot.Mover.WalkToPoint(to);
    }

    public override void Start()
    {
        const float STAND_AND_SHOOT_HOLDLEAN_DURATION = 0.66f;
        base.Start();
        _blockedSince = -1f;
        _nextSidestep = 0f;
        _sidestepUntil = 0f;
        _sidesteps = 0;
        Bot.Mover.SetTargetMoveSpeed(1f); // a slow speed left by the previous action (freeze peek step 0.45) must not carry over
        _diamond ??= new DiamondStepper(Bot, "StandAndShoot");
        shallMoveShoot = moveShoot(Bot.GoalEnemy);
        if (!shallMoveShoot)
        {
            Bot.Mover.Stop();
        }
        Bot.Mover.Lean.HoldLean(STAND_AND_SHOOT_HOLDLEAN_DURATION);
        _longRange.Start(Time.time, LongRangePause, Bot.GoalEnemy?.RealDistance ?? 0f, Random.value);
    }

    private bool moveShoot(Enemy enemy)
    {
        if (Bot.Player.IsInPronePose)
        {
            return false;
        }
        if (FindSwingMovePosition(Bot.Transform.NavData, enemy, out Vector3 movePosition))
        {
            return Bot.Mover.WalkToPoint(movePosition, false);
        }
        return false;
    }

    private static bool FindSwingMovePosition(PlayerNavData navData, Enemy enemy, out Vector3 movePosition)
    {
        movePosition = Vector3.zero;
        if (enemy != null && navData.IsOnNavMesh && enemy.RealDistance < 50)
        {
            float angle = UnityEngine.Random.Range(70, 110);
            if (EFTMath.RandomBool())
            {
                angle *= -1;
            }

            Vector3 directionToEnemy = enemy.EnemyDirection.normalized;
            Vector3 rotated = Vector.Rotate(directionToEnemy, 0, angle, 0);
            rotated.y = 0;
            rotated *= 6f;
            rotated += Random.insideUnitSphere;
            if (NavMesh.SamplePosition(navData.Position + rotated, out var hit, 3f, -1))
            {
                movePosition = hit.position;
                if (NavMesh.Raycast(navData.PathStart, movePosition, out var rayHit, -1))
                {
                    movePosition = rayHit.position;
                }
                if ((movePosition - navData.Position).sqrMagnitude > 0.75f)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public override void Stop()
    {
        base.Stop();
        _diamond?.Stop();
    }
}
