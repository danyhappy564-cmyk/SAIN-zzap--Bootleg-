using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// This patch makes sure that whenever a new bot is activated, that bot is also activated in SAIN
/// </summary>
public class ActivateBotComponentPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // EFT 1.3.5 names it: 4.1 method_10 (components activate, PreActive -> Active) = Activate()
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Activate));
#else
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.method_10));
#endif
    }

    [PatchPostfix]
    public static void PatchPostfix(ref BotOwner __instance)
    {
        var component = __instance.GetComponent<BotComponent>();

        if (component != null)
        {
            component.Activate(__instance);
        }
    }
}
