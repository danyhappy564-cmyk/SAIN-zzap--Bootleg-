#if SPT5
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace SAIN.Patches;

/// <summary>
/// zzap 1.1.3 (SAIN 5.0.0-rc4 by Chazut): while a raid loads, EFT fires dummy shots to warm the ballistics up, but the raid's world is
/// not registered yet and the shot fails ("Failed prewarm shot delegate" in every raid). The world is registered for that one call
/// and released again, so the game still registers it itself later.
/// </summary>
internal class BallisticPrewarmPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BallisticCalculatorPrewarmer), nameof(BallisticCalculatorPrewarmer.SimulateShot));
    }

    [PatchPrefix]
    public static void PatchPrefix(BallisticCalculatorPrewarmer __instance, out EFT.GameWorld __state)
    {
        __state = null;
        if (Singleton<EFT.GameWorld>.Instantiated || Singleton<EFT.GameWorld>.Instance is not null)
        {
            return;
        }
        EFT.GameWorld owner = __instance.GetComponent<EFT.GameWorld>();
        if (owner != null)
        {
            Singleton<EFT.GameWorld>.Create(owner);
            __state = owner;
        }
    }

    /// <summary>
    /// EFT hands the finished dummy shot to the raid's shot handler next. That one reads the caliber name of the round, which the dummy
    /// round does not have, so it failed there instead. Only this throwaway round gets a name.
    /// </summary>
    [PatchPostfix]
    public static void PatchPostfix(Shot __result)
    {
        AmmoTemplate round = __result?.Ammo?.Template?.TryCast<AmmoTemplate>();
        if (round != null && string.IsNullOrEmpty(round.Caliber))
        {
            round.Caliber = "Caliber556x45NATO";
        }
    }

    [PatchFinalizer]
    public static void PatchFinalizer(EFT.GameWorld __state)
    {
        if (__state is not null && Singleton<EFT.GameWorld>.Instance == __state)
        {
            Singleton<EFT.GameWorld>.TryRelease(__state);
        }
    }
}
#endif
