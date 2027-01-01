using System.Reflection;
using HarmonyLib;
using SAIN.Components;
using SAIN.Helpers;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// This patch makes sure that whenever a new world tick happens, it is also sent to SAIN's <see cref="GameWorldComponent">GameWorldComponent</see>
/// </summary>
public class WorldTickPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EFT.GameWorld), nameof(EFT.GameWorld.DoWorldTick));
    }

    [PatchPostfix]
    public static void Patch(EFT.GameWorld __instance, float dt)
    {
        if (ModDetection.ProjectFikaLoaded && ModDetection.FikaInterop.IsClient())
        {
            return;
        }

        var gameWorldComponent = GameWorldComponent.Instance;

        // zzap (SAIN 5.0.0 RC5.2 #95): the hideout's world stays alive and keeps ticking after a visit, so bots were updated twice a
        // frame in the raid after it. Only the raid's own world counts, once per frame (a physics-rate world may tick several times).
        if (gameWorldComponent == null || !Il2.Same(gameWorldComponent.GameWorld, __instance))
        {
            return;
        }
        int frame = Time.frameCount;
        if (gameWorldComponent.LastTickFrame == frame && __instance.UpdateQueue == EFT.EUpdateQueue.Update)
        {
            return;
        }
        gameWorldComponent.LastTickFrame = frame;
        gameWorldComponent.WorldTick(dt);
    }
}
