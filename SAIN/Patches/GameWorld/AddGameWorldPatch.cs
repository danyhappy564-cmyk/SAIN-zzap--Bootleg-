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
        // Not GameWorld.Create<T>: every world shares that one body, and a patch on it runs the original as the patched type for all
        // of them, so the hideout was created as a ClientLocalGameWorld instead of a HideoutGameWorld.
        return AccessTools.Method(typeof(ClientLocalGameWorld), nameof(ClientLocalGameWorld.Awake));
#else
        return AccessTools.Method(typeof(GameWorldUnityTickListener), nameof(GameWorldUnityTickListener.Create));
#endif
    }

    [PatchPostfix]
#if SPT5
    public static void PatchPostfix(ClientLocalGameWorld __instance)
    {
        EFT.GameWorld gameWorld = __instance;
        if (gameWorld == null || Il2.Is<NarrateGameWorld>(gameWorld))
        {
            return;
        }
#else
    public static void PatchPostfix(GameObject gameObject, EFT.GameWorld gameWorld)
    {
#endif
        if (HideoutWorld.Is(gameWorld))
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
