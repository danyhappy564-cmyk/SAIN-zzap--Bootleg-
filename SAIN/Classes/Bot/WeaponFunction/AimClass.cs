using SAIN.Helpers;
using System;
using EFT;
using SAIN.Classes;
using SAIN.Components;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class AimClass : BotComponentClassBase, IBotClass
{
    public AimClass(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
    }

    public event Action<bool> OnAimAllowedOrBlocked;

    public bool CanAim { get; private set; }

    public float LastAimTime { get; set; }

    public AimStatus AimStatus
    {
        get
        {
            IBotAiming aim = BotOwner.AimingManager.CurrentAiming;
            if (Il2.Is<BotAimingData>(aim, out var aimClass))
            {
                return aimClass._status;
            }
            if (aim != null && aim.IsReady)
            {
                return AimStatus.AimComplete;
            }
            return AimStatus.NoTarget;
        }
        set
        {
            if (Il2.Is<BotAimingData>(BotOwner?.AimingManager?.CurrentAiming, out var aimClass))
            {
                aimClass._status = value;
            }
        }
    }

    public override void ManualUpdate()
    {
        checkCanAim();
        CheckLoseTarget();
        base.ManualUpdate();
    }

    public bool AimAtTarget(Vector3 shootPoint, Enemy enemy, out bool AimComplete, IBotAiming currentAiming, BotComponent bot)
    {
        BotOwner botOwner = bot.BotOwner;
        BotWeaponManager weaponManager = botOwner.WeaponManager;
        // zzap (2026-12-24, INBOX #261): seen in game right after a frozen bot was released - one of these three can be missing for a
        // moment (weapon being swapped, enemy leaving). Treated like an empty magazine: no aim and no shot this tick.
        Player enemyPlayer = enemy.EnemyPlayer;
        var weaponInfo = bot.PlayerComponent.Equipment.CurrentWeaponInfo;
        if (
            !weaponManager.HaveBullets
            || weaponManager.Reload.Reloading
            || currentAiming == null
            || enemyPlayer == null
            || weaponInfo == null
        )
        {
            botOwner.ShootData.EndShoot();
            AimComplete = false;
            Bot.Aim.LoseAimTarget();
            return false;
        }

        Vector3 firePort = bot.Transform.WeaponData.FirePort;
        // zzap (SAIN rc3 54c05ae2, RC5.2): the game flies a bot's bullet without gravity (TrajectoryCalculator.NextForBot), so the drop added
        // here lifted the aim: 30 cm at 200 m, a chest shot went for the head or over it. Left out against everybody since 1.2.0 (user
        // 2027-01-01; before, only against bots). A target that has stopped is not led any more either (TargetMotion).
        Vector3 targetVelocity = _targetMotion.Velocity(enemy, enemy.EnemyPosition, enemyPlayer.Velocity, Time.time);
        Vector3 ballisticOffset = PlayerMovementController.Util.CalculateBallisticOffset(
            firePort,
            shootPoint,
            targetVelocity,
            weaponInfo.BulletSpeed,
            0f
        );
        Vector3 aimPoint = shootPoint + ballisticOffset;

        var smoother = enemy.PositionSmoother;

        // If we weren't previously aiming, reset smoothing.
        if (AimStatus == AimStatus.NoTarget || enemy != _lastAimEnemy)
        {
            smoother.Snap(aimPoint);
            _lastAimEnemy = enemy;
        }

        // Feed desired aim point to the smoother to account for enemy movement.
        smoother.Update(aimPoint, targetVelocity, Time.deltaTime);

        // Input the final aim point to EFT's bot aim system.
#if SPT5
        // EFT 1.3.5 takes a BotAimTarget; this is always the enemy aim point (check in game: Enemy() vs plain target).
        currentAiming.SetTarget(BotAimTarget.Enemy(smoother.Position));
#else
        currentAiming.SetTarget(smoother.Position);
#endif

        if (
            !bot.FriendlyFire.UpdateFriendlyFireStatus(
                currentAiming.LastDist2Target,
                bot.Transform.WeaponData.FirePort,
                bot.Transform.WeaponData.PointDirection,
                bot
            )
        )
        {
            botOwner.ShootData.EndShoot();
            AimComplete = false;
            Bot.Aim.LoseAimTarget();
            return false;
        }
        currentAiming.NodeUpdate();
        Bot.Steering.LookToPoint(currentAiming.EndTargetPoint);
        AimComplete =
            currentAiming.IsReady
            && (botOwner.ShootData.Shooting || Bot.Steering.IsLookingAtPoint(currentAiming.EndTargetPoint, out float dot, 0.85f));
        return true;
    }

    private Enemy _lastAimEnemy;
    private TargetMotion _targetMotion;

    private void checkCanAim()
    {
        bool couldAim = CanAim;
        CanAim = canAim();
        if (couldAim != CanAim)
        {
            OnAimAllowedOrBlocked?.Invoke(CanAim);
        }
    }

    private bool canAim()
    {
        if (Player.IsSprintEnabled)
        {
            return false;
        }
        if (BotOwner.WeaponManager.Reload.Reloading)
        {
            //return false;
        }
        if (!Bot.HasEnemy)
        {
            //return false;
        }
        return true;
    }

    public void LoseAimTarget()
    {
        if (Il2.Is<BotAimingData>(BotOwner.AimingManager.CurrentAiming, out var aimClass) && aimClass._status != AimStatus.NoTarget)
        {
            aimClass._status = AimStatus.NoTarget;
        }
    }

    private void CheckLoseTarget()
    {
        var weaponManager = BotOwner.WeaponManager;
        if (!CanAim || !weaponManager.HaveBullets || weaponManager.Reload.Reloading)
        {
            LoseAimTarget();
            BotOwner.ShootData?.EndShoot();
        }
    }
}
