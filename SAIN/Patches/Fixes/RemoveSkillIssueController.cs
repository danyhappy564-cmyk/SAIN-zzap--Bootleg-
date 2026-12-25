using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Fixes;

/// <summary>
/// This patch was added because BSG added a method that checks if people are headshot within a certain distance for certain bots
/// And if so, will stop that damage entirely.
/// </summary>
public class RemoveSkillIssueController : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // Player.ApplyShot calls the controller directly - BotOwner's method of the same name only forwards to it and is never called.
        return AccessTools.Method(typeof(BotEnemiesMissController), nameof(BotEnemiesMissController.ShouldApplyDamage));
#else
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.ShouldApplyDamage));
#endif
    }

#if SPT5
    // SPT 5.0 (IL2CPP): game methods are native code, transpilers can't rewrite them - a prefix that always says "apply" instead.
    [PatchPrefix]
    public static bool Prefix(ref bool __result)
    {
        __result = true;
        return false;
    }
#else
    [PatchTranspiler]
    public static IEnumerable<CodeInstruction> Transpile()
    {
        return [new CodeInstruction(OpCodes.Ldc_I4_1), new CodeInstruction(OpCodes.Ret)];
    }
#endif
}
