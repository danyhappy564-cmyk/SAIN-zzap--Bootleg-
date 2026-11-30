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
        if (BotAdvancedMoves.AnyBusy && BotAdvancedMoves.IsBusy(__instance))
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
        if (enable && BotAdvancedMoves.AnyBusy && BotAdvancedMoves.IsBusy(__instance))
        {
            enable = false;
        }
    }
}

/// <summary>
/// zzap 11-30: EFT's BotMover, every physics frame, pulls a bot that left its path back to the last linked point and
/// re-links an off-navmesh bot (teleporting it when the sample fails) - mid-dive (in the air) and mid-slide that yanked the
/// bot back. While SAIN pushes a bot through a move it skips that; BotAdvancedMoves re-links it where the move ends.
/// </summary>
public class AdvMoveBotMoverPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.ManualFixedUpdate));

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        if (!BotAdvancedMoves.AnyMoving)
        {
            return true;
        }
        return !BotAdvancedMoves.IsMoving(__instance._owner?.GetPlayer);
    }
}

/// <summary>
/// zzap 11-30: BotMover eases the body to its TargetPose every frame and SAIN keeps that at standing, so a sliding/diving
/// bot was stood back up at once (pose 1.0 in every filmed slide) under a clip made for a crouched body. While a move runs,
/// the target stays crouched.
/// </summary>
public class AdvMoveBotPosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMover), nameof(BotMover.SetPose), new[] { typeof(float) });

    [PatchPrefix]
    public static void PatchPrefix(BotMover __instance, ref float targetPose)
    {
        if (BotAdvancedMoves.AnyMoving && BotAdvancedMoves.IsMoving(__instance._owner?.GetPlayer))
        {
            targetPose = 0f;
        }
    }
}
