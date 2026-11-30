using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Mover;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Movement;

// zzap (2026-11-30): bot slides/dives with Sage's Advanced Movement installed (BotAdvancedMoves). All three are a dictionary
// count check and nothing else while no bot slides - and no bot ever does without that mod.

/// <summary>Poses a sliding/diving bot's body with the mod's clip every frame (what its Fika add-on does for other players).</summary>
public class AdvMoveBodyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.VisualPass));

    [PatchPrefix]
    public static void PatchPrefix(Player __instance)
    {
        if (BotAdvancedMoves.AnyBody && BotAdvancedMoves.HasBody(__instance))
        {
            AdvancedMovementInterop.ApplyBody(__instance);
        }
    }
}

/// <summary>While SAIN pushes a bot through a slide/dive, its own walk input is ignored.</summary>
public class AdvMoveInputPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.Move), new[] { typeof(Vector2) });

    [PatchPrefix]
    public static void PatchPrefix(Player __instance, ref Vector2 direction)
    {
        if (BotAdvancedMoves.AnyMoving && BotAdvancedMoves.IsMoving(__instance))
        {
            direction = Vector2.zero;
        }
    }
}

/// <summary>...and it doesn't start sprinting again mid-slide.</summary>
public class AdvMoveSprintPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.EnableSprint));

    [PatchPrefix]
    public static void PatchPrefix(Player __instance, ref bool enable)
    {
        if (enable && BotAdvancedMoves.AnyMoving && BotAdvancedMoves.IsMoving(__instance))
        {
            enable = false;
        }
    }
}
