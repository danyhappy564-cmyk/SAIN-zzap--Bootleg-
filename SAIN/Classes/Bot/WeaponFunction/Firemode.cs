using SAIN.Helpers;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Info;
using UnityEngine;
using static EFT.InventoryLogic.Weapon;
using Random = UnityEngine.Random;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class Firemode
{
    public void CheckSwapFireMode(BotComponent bot, BotWeaponInfoClass weaponInfo)
    {
        if (_nextSwapTime < Time.time)
        {
            _nextSwapTime = Time.time + _swapFreq;
            Player player = bot.Player;
            if (
                Il2.Is<Player.FirearmController>(player.HandsController, out var firearmController)
                && (firearmController.IsInReloadOperation() || firearmController.IsInInteraction())
            )
            {
                return;
            }
            var manager = bot.BotOwner.WeaponManager;
            if (
                manager.Selector?.IsWeaponReady == true
                && manager.Reload?.Reloading == false
                && !bot.BotOwner.ShootData.Shooting
                && manager.Stationary?.Taken == false
            )
            {
                if (GetModeToSwap(bot.IsCheater, weaponInfo, out EFireMode mode) && CanSetMode(mode, weaponInfo))
                {
                    SetFireMode(mode, weaponInfo.CurrentWeapon, player);
                    return;
                }

                TryCheckWeapon(bot, player, bot.GoalEnemy);
            }
        }
    }

    private static bool GetModeToSwap(bool isCheater, BotWeaponInfoClass weaponInfo, out EFireMode mode)
    {
        if (weaponInfo.EWeaponClass == EWeaponClass.machinegun && weaponInfo.HasFireMode(EFireMode.fullauto))
        {
            mode = EFireMode.fullauto;
            return true;
        }

        if (isCheater)
        {
            if (weaponInfo.HasFireMode(EFireMode.fullauto))
            {
                mode = EFireMode.fullauto;
                return true;
            }
            if (weaponInfo.HasFireMode(EFireMode.burst))
            {
                mode = EFireMode.burst;
                return true;
            }
            mode = EFireMode.doublet;
            return false;
        }

        float distanceToTarget = weaponInfo.Bot.DistanceToAimTarget;
        mode = EFireMode.doublet;
        if (distanceToTarget > weaponInfo.SwapToSemiDist || GlobalSettingsClass.Instance.Shoot.ONLY_SEMIAUTO_TOGGLE)
        {
            if (weaponInfo.HasFireMode(EFireMode.single))
            {
                mode = EFireMode.single;
            }
        }
        else if (distanceToTarget <= weaponInfo.SwapToAutoDist)
        {
            if (weaponInfo.HasFireMode(EFireMode.fullauto))
            {
                mode = EFireMode.fullauto;
            }
            else if (weaponInfo.HasFireMode(EFireMode.burst))
            {
                mode = EFireMode.burst;
            }
            else if (weaponInfo.HasFireMode(EFireMode.doubleaction))
            {
                mode = EFireMode.doubleaction;
            }
        }
        return mode != EFireMode.doublet;
    }

    private static void SetFireMode(EFireMode fireMode, Weapon weapon, Player player)
    {
        if (weapon?.FireMode == null || weapon.FireMode.FireMode == fireMode)
        {
            return;
        }
        weapon.FireMode.SetFireMode(fireMode);
        player.HandsController?.FirearmsAnimator?.SetFireMode(fireMode);
    }

    public static bool CanSetMode(EFireMode fireMode, BotWeaponInfoClass weaponInfo)
    {
        return weaponInfo?.CurrentWeapon != null && weaponInfo.HasFireMode(fireMode) && !weaponInfo.IsFireModeSet(fireMode);
    }

    private void TryCheckWeapon(BotComponent bot, Player player, Enemy currentEnemy)
    {
        if (currentEnemy == null)
        {
            // zzap (SAIN 5.0.0 RC5.2): the timers start at zero, so every bot checked its gun the moment it spawned and couldn't shoot meanwhile.
            if (NextCheckTimer <= 0f)
            {
                NextCheckTimer = Time.time + Random.Range(30f, 180f);
            }
            bool due = NextCheckTimer < Time.time && (CheckMagTimer < Time.time || CheckChamberTimer < Time.time);
            if (!due || !bot.Mover.ReadyForWeaponCheck())
            {
                return;
            }
            if (CheckMagTimer < Time.time && NextCheckTimer < Time.time)
            {
                NextCheckTimer = Time.time + 30f;
                CheckMagTimer = Time.time + 360f * Random.Range(0.5f, 1.5f);
                // zzap (SAIN 5.0.0-rc4): the real hands operation. The bare animation left the gun's next check waiting for ever.
                SAIN.Helpers.Il2.As<Player.FirearmController>(player.HandsController)?.CheckAmmo();
            }
            else if (CheckChamberTimer < Time.time && NextCheckTimer < Time.time)
            {
                NextCheckTimer = Time.time + 30f;
                CheckChamberTimer = Time.time + 360f * Random.Range(0.5f, 1.5f);
                SAIN.Helpers.Il2.As<Player.FirearmController>(player.HandsController)?.CheckChamber();
            }
        }
    }

    private float CheckMagTimer;
    private float CheckChamberTimer;
    private float NextCheckTimer;
    private float _nextSwapTime;
    private float _swapFreq = 0.5f;
}
