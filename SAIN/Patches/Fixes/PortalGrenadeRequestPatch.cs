#if SPT5
using System.Reflection;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Fixes;

/// <summary>
/// zzap (SAIN 5.0.0-rc4 by Chazut): BlockRequestPatch keeps the game from handing its own grenade orders to bots SAIN is fighting
/// with, but for grenades through doors and windows the game has that check built into the caller, where the block is never asked.
/// </summary>
internal sealed class PortalGrenadeRequestPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotGrenadeToPortal), nameof(BotGrenadeToPortal.CheckPortalsToThrow));
    }

    [PatchPrefix]
    public static bool Prefix(BotGrenadeToPortal __instance, ref bool __result)
    {
        var owner = __instance._owner;
        if (owner == null || !owner.IsAI || !SAINEnableClass.IsBotInCombat(owner.GetPlayer))
        {
            return true;
        }
        TacticDiagnostics.Count("grenade.portalOrderBlocked");
        __result = false;
        return false;
    }
}
#endif
