using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;

namespace SAIN.Patches.BotHearing;

/// <summary>
/// This patch enables registering shots in the game world, allowing bots to track if bullets flew by them
/// </summary>
public class RegisterShotPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.RegisterShot));
    }

    [PatchPrefix]
#if SPT5
    public static void PatchPrefix(Player.FirearmController __instance, Item weapon, Shot shot)
    {
        Player ____player = __instance._player; // no ____field injection under IL2CPP
#else
    public static void PatchPrefix(Player ____player, Item weapon, Shot shot)
    {
#endif
        GameWorldComponent.Instance?.RegisterShot(____player, shot, weapon);
    }
}
