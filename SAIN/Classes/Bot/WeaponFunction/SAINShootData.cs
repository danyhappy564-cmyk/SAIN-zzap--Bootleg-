using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Info;
using UnityEngine;

namespace SAIN.SAINComponent.Classes;

public class SAINShootData : BotComponentClassBase
{
    public Enemy LastShotEnemy { get; private set; }

    public SAINShootData(BotComponent bot)
        : base(bot)
    {
        TickRequirement = ESAINTickState.OnlyBotInCombat;
    }

    public override void Init()
    {
        Bot.EnemyController.Events.OnEnemyRemoved += CheckClearEnemy;
        base.Init();
    }

    public override void ManualUpdate()
    {
        CheckEndShoot();
        base.ManualUpdate();
    }

    public override void Dispose()
    {
        Bot.EnemyController.Events.OnEnemyRemoved -= CheckClearEnemy;
        base.Dispose();
    }

    private void CheckEndShoot()
    {
        if (!_shooting)
        {
            return;
        }

        BotWeaponManager weaponManager = BotOwner.WeaponManager;
        if (weaponManager == null || !weaponManager.HaveBullets || weaponManager.Reload.Reloading)
        {
            EndShoot();
            return;
        }
        if (LastShotEnemy?.EnemyPlayer?.HealthController?.IsAlive != true)
        {
            EndShoot();
            LastShotEnemy = null;
            return;
        }
        if (!BotOwner.ShootData.Shooting)
        {
            EndShoot();
        }
    }

    private void CheckClearEnemy(string profileId, Enemy enemy)
    {
        if (LastShotEnemy == enemy)
        {
            LastShotEnemy = null;
            if (_shooting)
            {
                EndShoot();
            }
        }
    }

    public void EndShoot()
    {
        _shooting = false;
        BotOwner.ShootData?.EndShoot();
    }

    public Enemy GetEnemyToShoot(Enemy priorityEnemy = null)
    {
        if (AimAndShootAtEnemy(priorityEnemy, Bot))
        {
            UpdateADS(priorityEnemy);
            return priorityEnemy;
        }
        Enemy targetEnemy = CheckEnemiesForShootableTargets(Bot.EnemyController.VisibleEnemies);
        if (targetEnemy != null)
        {
            UpdateADS(targetEnemy);
            return targetEnemy;
        }
        UpdateADS(priorityEnemy);
        Bot.Aim.LoseAimTarget();
        return null;
    }

    public bool ShootAnyVisibleEnemies(Enemy priorityEnemy = null)
    {
        if (Bot.Decision.CurrentSelfDecision == ESelfActionType.Reload)
        {
            return false;
        }
        if (
            Bot.Mover.Running
            && (
                Bot.Mover.ActivePath.CurrentSprintStatus == EBotSprintStatus.Running
                || Bot.Mover.ActivePath.CurrentSprintStatus == EBotSprintStatus.Turning
            )
        )
        {
            return false;
        }
        return GetEnemyToShoot(priorityEnemy) != null;
    }

    private void UpdateADS(Enemy enemy)
    {
        Bot.AimDownSightsController.UpdateADSstatus(enemy);
    }

    public Enemy CheckEnemiesForShootableTargets(EnemyList VisibleEnemies)
    {
        foreach (Enemy Enemy in VisibleEnemies)
        {
            if (Enemy.IsVisible && Time.time - Enemy.Vision.LastChangeVisionTime > 0.33f && AimAndShootAtEnemy(Enemy, Bot))
            {
                return Enemy;
            }
        }

        return null;
    }

    private bool AimAndShootAtEnemy(Enemy Enemy, BotComponent bot)
    {
        if (Enemy == null)
        {
            return false;
        }

        if (Enemy.EnemyPlayer?.HealthController?.IsAlive == false)
        {
            return false;
        }

        var weaponManager = bot.BotOwner.WeaponManager;
        if (weaponManager == null)
        {
            return false;
        }

        bool reloading = weaponManager.Reload.Reloading;
        if (reloading || !weaponManager.HaveBullets)
        {
            if (!reloading && weaponManager.Selector.EquipmentSlot == EquipmentSlot.Holster && !LeaveEmptyPistol(weaponManager))
            {
                if (!weaponManager.Selector.TryChangeToMain())
                {
                    SelectWeapon(Enemy);
                }
            }

            return false;
        }

        if (!bot.Aim.CanAim)
        {
            return false;
        }

        Vector3? target = GetAimTarget(Enemy);
        if (target != null && Enemy != null)
        {
            bot.BotLight.HandleLightForEnemy(Enemy);

            if (bot.Aim.AimAtTarget(target.Value, Enemy, out bool AimComplete, bot.BotOwner.AimingManager.CurrentAiming, bot))
            {
                ShootWhenAimComplete(Enemy, bot, _calmFirstShot.Allow(bot, Enemy, AimComplete));
                return true;
            }
        }
        return false;
    }

    private void ShootWhenAimComplete(Enemy Enemy, BotComponent bot, bool AimComplete)
    {
        // zzap 8.2 (from COMET 1.3.0 A14): no shot at an enemy being let pass, nor at one not shooting at / facing a withdrawing bot.
        if (bot.Decision.Avoidance.HoldsFire(bot, Enemy))
        {
            return;
        }
        if (AimComplete)
        {
            var shootData = bot.BotOwner.ShootData;
            if (!shootData.Shooting)
            {
                LastShotEnemy = Enemy;
                _shooting = true;
                bot.BotOwner.ShootData.Shoot();
                Enemy.EnemyInfo?.SetLastShootTime();
            }
        }
    }

    /// <summary>
    /// zzap: empty pistol in hand. BSG's TryChangeToMain only goes back when the enemy is far, and SelectWeapon picks by
    /// distance without looking at ammo - so up close the bot kept an empty pistol or bounced between guns (user report
    /// 2026-09-29). Main gun with rounds in it (or ammo to reload) comes first; if the pistol can be reloaded, let it.
    /// True = handled here.
    /// </summary>
    private bool LeaveEmptyPistol(BotWeaponManager weaponManager)
    {
        if (_nextChangeWeaponTime > Time.time)
        {
            return true;
        }
        var selector = weaponManager.Selector;
        var main = weaponManager.MainWeaponInfo;
        var pistol = weaponManager.PistolWeaponInfo;
        // Each gun's own ammo (WeaponLog): BulletCount / CheckHaveAmmoForReload answer for the gun in hand (the pistol) and
        // the latter can change weapon by itself when it finds nothing - main.BulletCount here always read the empty pistol.
        var player = weaponManager.Selector._owner?.GetPlayer;
        bool mainLoaded = main != null && SAIN.SAINComponent.Classes.Tactics.WeaponLog.LoadedRounds(main.weapon) > 0;
        bool pistolReloadable = pistol != null && SAIN.SAINComponent.Classes.Tactics.WeaponLog.HasAmmoFor(player, pistol.weapon);
        bool mainReloadable = main != null && SAIN.SAINComponent.Classes.Tactics.WeaponLog.HasAmmoFor(player, main.weapon);
        if (mainLoaded || (!pistolReloadable && mainReloadable))
        {
            _nextChangeWeaponTime = Time.time + 1f;
            selector._nextChangeTime = 0f;
            if (selector.TryChangeToSlot(selector._mainWeapon, true))
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(mainLoaded ? "weapon.emptyPistol.toLoadedMain" : "weapon.emptyPistol.toMainReload");
            }
            return true;
        }
        return pistolReloadable;
    }

    private void SelectWeapon(Enemy Enemy)
    {
        FindOptimalWeaponForDistance(Enemy.RealDistance);
        if (CurrentSlot != optimalSlot)
        {
            TryChangeWeapon(optimalSlot);
        }
    }

    private EquipmentSlot CurrentSlot
    {
        get { return BotOwner.WeaponManager.Selector.EquipmentSlot; }
    }

    private void TryChangeWeapon(EquipmentSlot slot)
    {
        if (_nextChangeWeaponTime < Time.time)
        {
            var selector = BotOwner?.WeaponManager?.Selector;
            if (selector != null)
            {
                _nextChangeWeaponTime = Time.time + 1f;
                switch (slot)
                {
                    case EquipmentSlot.FirstPrimaryWeapon:
                        selector.TryChangeToMain();
                        break;

                    case EquipmentSlot.SecondPrimaryWeapon:
                        selector.ChangeToSecond();
                        break;

                    case EquipmentSlot.Holster:
                        selector.TryChangeWeapon(true);
                        break;

                    default:
                        break;
                }
            }
        }
    }

    private void FindOptimalWeaponForDistance(float distance)
    {
        if (_nextCheckOptimalTime < Time.time)
        {
            _nextCheckOptimalTime = Time.time + 0.5f;

            var equipment = Bot.PlayerComponent.Equipment;

            float? primaryEngageDist = null;
            var primary = equipment.PrimaryWeapon;
            if (IsWeaponDurableEnough(primary))
            {
                primaryEngageDist = primary.EngagementDistance;
            }

            float? secondaryEngageDist = null;
            var secondary = equipment.SecondaryWeapon;
            if (IsWeaponDurableEnough(secondary))
            {
                secondaryEngageDist = secondary.EngagementDistance;
            }

            float? holsterEngageDist = null;
            var holster = equipment.HolsterWeapon;
            if (IsWeaponDurableEnough(holster))
            {
                holsterEngageDist = holster.EngagementDistance;
            }

            float minDifference = float.MaxValue;
            optimalSlot = EquipmentSlot.FirstPrimaryWeapon;

            if (primaryEngageDist.HasValue)
            {
                minDifference = Mathf.Abs(distance - primaryEngageDist.Value);
            }

            if (secondaryEngageDist.HasValue)
            {
                float difference = Mathf.Abs(distance - secondaryEngageDist.Value);
                if (difference < minDifference)
                {
                    minDifference = difference;
                    optimalSlot = EquipmentSlot.SecondPrimaryWeapon;
                }
            }

            if (!BotOwner.WeaponManager.HaveBullets && holsterEngageDist.HasValue)
            {
                float difference = Mathf.Abs(distance - holsterEngageDist.Value);
                if (difference < minDifference)
                {
                    optimalSlot = EquipmentSlot.Holster;
                }
            }
        }
    }

    private static bool IsWeaponDurableEnough(WeaponInfo info, float min = 0.5f)
    {
        return info != null && info.Durability > min && info.Weapon.ChamberAmmoCount > 0;
    }

    private static Vector3? GetAimTarget(Enemy enemy)
    {
        if (enemy != null && enemy.IsVisible && enemy.CanShoot)
        {
            return enemy.AimTarget.GetPointToShoot() ?? GetEnemyPartToShoot(enemy.EnemyInfo);
        }
        return null;
    }

    private static Vector3? GetEnemyPartToShoot(EnemyInfo enemy)
    {
        if (enemy != null)
        {
            if (enemy.Distance < 6f)
            {
                return enemy.GetBodyPartPosition();
            }
            else
            {
                return enemy.GetPartToShoot();
            }
        }
        return null;
    }

    private readonly SAIN.SAINComponent.Classes.WeaponFunction.CalmFirstShot _calmFirstShot = new();
    private bool _shooting;
    private EquipmentSlot optimalSlot;
    private float _nextCheckOptimalTime;
    private float _nextChangeWeaponTime;
}
