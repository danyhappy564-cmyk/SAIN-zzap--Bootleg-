using SAIN.Helpers;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;
using UnityEngine;
using static SAIN.Helpers.Shoot;

namespace SAIN.Patches.Shoot.RateOfFire;

public class BotShootPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(ShootData), nameof(ShootData.Shoot));
    }

    [PatchPrefix]
    public static bool PatchPrefix(ShootData __instance, ref bool __result)
    {
        BotOwner botOwner = __instance._owner;
        if (!SAINEnableClass.GetSAIN(botOwner.ProfileId, out BotComponent bot))
        {
            return true;
        }
        __result = false;
        if (__instance.ShootController == null)
        {
            return false;
        }
        BotUnderbarrelLauncherController underbarrelLauncherController = botOwner.WeaponManager.UnderbarrelLauncherController;
        if (underbarrelLauncherController.IsActive)
        {
            if (underbarrelLauncherController.NeedToReload() && !underbarrelLauncherController.TryReload(null))
            {
                underbarrelLauncherController.TryDisable(null);
                return false;
            }
            if (!underbarrelLauncherController.CheckShootAttemptAndDisableIfNeeded())
            {
                return false;
            }
            __instance.nextFingerDownCan = Time.time - 0.1f;
        }
        if (!__instance.Shooting && __instance.nextFingerDownCan < Time.time)
        {
            bool fullAuto = bot.Info.WeaponInfo.SelectedFireMode == Weapon.EFireMode.fullauto;
            if (fullAuto)
            {
                __instance.nextFingerUpTime = Time.time + FullAutoBurstLength(bot, bot.DistanceToAimTarget);
            }

            __instance.nextFingerDownCan = Time.time + bot.Info.WeaponInfo.Firerate.CalcFirerateInterval();
            __instance.Shooting = true;
            __instance.timeFingerDown = Time.time;
            __instance.LastTriggerPressd = Time.time;
            __instance.ShootController.IsInLauncherMode();
            var gun = Il2.As<Player.FirearmController>(bot.Player.HandsController);
            if (!SAIN.SAINComponent.Classes.WeaponFunction.SingleShotRecovery.Check(bot, gun, true))
            {
                __instance.ShootController.SetTriggerPressed(true);
                if (!underbarrelLauncherController.IsActive && PressIgnored(gun))
                {
                    // Nothing was fired, so don't wait out the pause between bursts.
                    __instance.Shooting = false;
                    __instance.nextFingerDownCan = Time.time + IGNORED_PRESS_RETRY;
                    return false;
                }
            }
            botOwner.AimingManager.CurrentAiming.TriggerPressedDone();
            __result = true;
            return false;
        }
        return false;
    }

    private const float IGNORED_PRESS_RETRY = 0.1f;

    /// <summary>zzap (from SAIN 5.0.0 RC5.2, MIT): the game drops a trigger press without a word while the bot gets up, leaves a sprint, climbs or has
    /// its hands on a gun check. The bot then waited a whole burst pause for a shot that never came.</summary>
    private static bool PressIgnored(Player.FirearmController gun) =>
        gun != null && !gun.IsTriggerPressed && !Il2.Is<Player.FirearmController.FireOperationBase>(gun.CurrentOperation);
}
