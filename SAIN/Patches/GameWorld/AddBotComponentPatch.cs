using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.Components.BotController;
using SAIN.Helpers;
using SPT.Reflection.Patching;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// This patch makes sure that whenever a new bot is spawned, that bot is also added in SAIN
/// </summary>
public class AddBotComponentPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.PreActivate));
    }

    [PatchPostfix]
    public static void PatchPostfix(ref BotOwner __instance)
    {
        if (BotSpawnController.Instance == null && HideoutWorld.Is(Singleton<EFT.GameWorld>.Instance))
        {
            return; // a target in the hideout's shooting range: SAIN is off there on purpose
        }
        try
        {
            BotSpawnController.Instance.AddBot(__instance);
        }
        catch (Exception ex)
        {
            Logger.LogError($" SAIN Add Bot Error: {ex}");
        }
    }
}
