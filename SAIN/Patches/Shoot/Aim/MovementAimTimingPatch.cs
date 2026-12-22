using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Helpers;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Shoot.Aim;

/// <summary>
/// zzap Rebuild (SAIN rc2 89aacba3): EFT calls a bot "moving" (worse aim) when it covered more than a fixed distance in one frame, so
/// at a high frame rate a running bot aimed as if it stood still. The distance is now the one of a 60 Hz frame. A prefix instead of
/// rc2's transpiler, so it also works where transpilers don't.
/// </summary>
public class MovementAimTimingPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.Move));
    }

    [PatchPrefix]
    public static void PatchPrefix(ref float speed)
    {
        float step = Time.deltaTime;
        if (step > 0f)
        {
            speed *= BotFrameTiming.ReferenceStep / step;
        }
    }
}
