#if SPT5
using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Fixes;

/// <summary>
/// zzap (SAIN 5.0.0-rc4 by Chazut and ArchangelWTF): on patrol the game has a bot check its magazine about every 30 s. With SAIN's
/// lowered gun that check cannot finish, so it waits until the gun is up. The game's timer is not moved: it runs as soon as it can.
/// </summary>
internal sealed class WeaponCheckStancePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMagazineChecker), nameof(BotMagazineChecker.ManualUpdate));
    }

    [PatchPrefix]
    public static bool Prefix(BotMagazineChecker __instance)
    {
        BotOwner owner = __instance._owner;
        if (owner == null || __instance._nextPosibleCheckMagazine >= Time.time
            || owner.Settings?.FileSettings?.Patrol?.CAN_CHECK_MAGAZINE != true)
        {
            return true;
        }
        if (!SAINEnableClass.GetSAIN(owner.ProfileId, out BotComponent bot) || bot?.Mover == null)
        {
            return true;
        }
        return bot.Mover.ReadyForWeaponCheck();
    }
}
#endif
