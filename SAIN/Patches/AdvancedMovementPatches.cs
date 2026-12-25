using SAIN.Helpers;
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

    /// <summary>
    /// zzap 12-01 (sim-N: a bot off screen, 98 m from the camera, flipped 0.09 s into a slide - pelvis 80 deg off its body):
    /// VisualPass ends by setting a far bot's body animator to CullUpdateTransforms, so while nobody sees it its bones are not
    /// re-posed every frame and the clip is blended over a stale pose. While a bot's clip runs it keeps animating.
    /// </summary>
    [PatchPostfix]
    public static void PatchPostfix(Player __instance)
    {
        if (BotAdvancedMoves.AnyBody && BotAdvancedMoves.HasBody(__instance))
        {
            BotAdvancedMoves.KeepAnimating(__instance);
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

#if !SPT5 // SPT 5.0: GameMovement in MovementPatches.cs covers this.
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
#endif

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

/// <summary>
/// zzap 12-01 (user: "슬라이딩하면서 샷 진짜 못 맞추더라 + 점프샷 (완전 사기급이 아니라, 적당히는 맞추게)"): a bot's shot leaves from
/// its weapon root / fireport and flies along its look direction (AIFirearmController.WeaponDirection = LookDirection). Standing,
/// those points sit on the line the bot aimed along. While a body clip lays the torso back (slide, dive) or the jump pose lifts the
/// gun, the start point moves 0.3-0.5 m off that line and the bullet flies parallel to the aim, past the target. Only then: send
/// it from where it starts to the point the bot really aimed at (EndTargetPoint - the bot's own aim error included, the weapon's
/// dispersion kept), plus a small moving-shot spread (slide 1.0 deg, airborne 1.5 deg) so it hits sometimes, not every time.
/// Not touched when the aim point is more than 12 deg off the look (shooting at something else) or the bot is on its feet.
/// </summary>
public class AdvMoveShotPatch : ModulePatch
{
    private const float SLIDE_SPREAD = 1.0f;
    private const float AIR_SPREAD = 1.5f;
    private const float MAX_CORRECTION = 12f;

    // 12-01 sim-V (slide hits 2/31): a hit used to count only if the shooter was still sliding when the bullet landed - far
    // shots landed after the slide. Now the hit is matched to the corrected shot by time (bullet flight < 0.6 s here).
    public static readonly System.Collections.Generic.Dictionary<string, (float time, bool air, bool near)> LastShot = new();

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot));

    [PatchPrefix]
    public static void PatchPrefix(Player.FirearmController __instance, Vector3 shotPosition, ref Vector3 shotDirection)
    {
        Player player = __instance._player;
        if (player == null || !player.IsAI)
        {
            return;
        }
        bool body = BotAdvancedMoves.AnyBody && BotAdvancedMoves.HasBody(player);
        MovementContext mc = player.MovementContext;
        // 12-02 (user: "sam 모드 안 깔리면 기존 sain zzap 전투 행동 문제 없지? 잘 분리한거지?"): the jump-shot correction is part of
        // the Advanced Movement set - without the mod a jump shot flies as it always did.
        bool airborne = mc != null && (!mc.IsGrounded || Il2.Is<JumpPlayerState>(mc.CurrentState)) && AdvancedMovementInterop.PlayerMoveDetect;
        if (!body && !airborne)
        {
            return;
        }
        try
        {
            BotAimingData aim = Il2.As<BotAimingData>(player.AIData?.BotOwner?.AimingManager?.CurrentAiming);
            if (aim == null)
            {
                return;
            }
            Vector3 look = player.LookDirection;
            Vector3 to = aim.EndTargetPoint - shotPosition;
            if (to.sqrMagnitude < 1f || Vector3.Angle(look, to) > MAX_CORRECTION)
            {
                return;
            }
            // keep the weapon's own dispersion (the shot's deviation from the look)
            Vector3 dir = Quaternion.FromToRotation(look, shotDirection) * to.normalized;
            float spread = airborne ? AIR_SPREAD : SLIDE_SPREAD;
            Vector3 perp = Vector3.Cross(dir, Vector3.up);
            if (perp.sqrMagnitude < 0.0001f)
            {
                perp = Vector3.right;
            }
            perp = Quaternion.AngleAxis(Random.Range(0f, 360f), dir) * perp.normalized;
            shotDirection = (Quaternion.AngleAxis(spread * Mathf.Sqrt(Random.value), perp) * dir).normalized;
            bool near = to.magnitude < 25f;
            LastShot[player.ProfileId] = (Time.time, airborne, near);
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(airborne ? "advmove.shot.air" : "advmove.shot.move");
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count((airborne ? "advmove.shot.air" : "advmove.shot.move") + (near ? ".near" : ".far"));
        }
        catch { }
    }
}
