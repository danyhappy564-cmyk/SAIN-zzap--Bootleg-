using SAIN.Helpers;
using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// This patch makes sure that whenever a new game is ran, various required components from SAIN are also initialized
/// </summary>
public class AddGameWorldPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // GameWorldUnityTickListener.Create is compiled into this one. Reference types share one body, so the hideout's world
        // arrives here too and is turned away below.
        return AccessTools.Method(typeof(EFT.GameWorld), nameof(EFT.GameWorld.Create)).MakeGenericMethod(typeof(ClientLocalGameWorld));
#else
        return AccessTools.Method(typeof(GameWorldUnityTickListener), nameof(GameWorldUnityTickListener.Create));
#endif
    }

    [PatchPostfix]
#if SPT5
    public static void PatchPostfix(EFT.GameWorld __result)
    {
        EFT.GameWorld gameWorld = __result;
        if (gameWorld == null)
        {
            return;
        }
#else
    public static void PatchPostfix(GameObject gameObject, EFT.GameWorld gameWorld)
    {
#endif
        if (Il2.Is<HideoutGameWorld>(gameWorld))
        {
            return;
        }

        if (ModDetection.ProjectFikaLoaded && ModDetection.FikaInterop.IsClient())
        {
            Logger.LogInfo("Skipping SAIN gameworld initialization - player is a fika client");
            return;
        }

        try
        {
            if (GameWorldComponent.Instance != null)
            {
                Logger.LogWarning($"Old SAIN Gameworld is not null! Destroying...");
                GameWorldComponent.Instance.DestroyComponent();
            }
            GameWorldComponent gameWorldComponent = gameWorld.gameObject.AddComponent<GameWorldComponent>();
            BotManagerComponent botController = gameWorld.gameObject.AddComponent<BotManagerComponent>();
            gameWorldComponent.Init(gameWorld, botController);
            botController.Activate(gameWorldComponent);
        }
        catch (Exception ex)
        {
            Logger.LogError($" SAIN Init Gameworld Error: {ex}");
        }
    }
}
