using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Mover;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Movement;

/// <summary>
/// stops sideways sprinting
/// </summary>
public class SprintLookDirPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.Sprint));
    }

    [PatchPrefix]
    public static bool Patch(BotMover __instance, bool val)
    {
        if (__instance.Sprinting == val)
        {
            return false;
        }
        BotOwner botOwner = __instance._owner;
        if (SAINEnableClass.IsBotInCombat(botOwner))
        {
            return false;
        }

        if (__instance.NoSprint)
        {
            __instance._player.EnableSprint(false);
            return false;
        }
        if (val && botOwner.Mover.HasPathAndNoComplete)
        {
            Vector3 destinationDirection = botOwner.Mover.RealDestPoint - botOwner.Position;
            destinationDirection.y = 0;
            destinationDirection.Normalize();
            Vector3 lookDirection = botOwner.LookDirection;
            lookDirection.y = 0;
            lookDirection.Normalize();
            if (Vector3.Angle(lookDirection, destinationDirection) > 20f)
            {
                val = false;
            }
        }
        __instance.Sprinting = val;
        if (val)
        {
            botOwner.SetTargetMoveSpeed(1f);
        }
        __instance._player.EnableSprint(val);
        return false;
    }
}

/// <summary>
/// Blocks pose changes when a player is sprinting for ai
/// </summary>
public class PlayerSetPosePatch : ModulePatch
{
#if SPT5
    private static readonly System.Func<MovementContext, Player> _playerField = context => context._player;
#else
    private static readonly AccessTools.FieldRef<MovementContext, Player> _playerField = AccessTools.FieldRefAccess<
        MovementContext,
        Player
    >("_player");
#endif

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MovePlayerState), nameof(MovePlayerState.ChangePose));
    }

    [PatchPrefix]
    public static bool Patch(MovePlayerState __instance)
    {
        if (_playerField(__instance.MovementContext) is Player player)
        {
            if (player.IsAI && __instance.MovementContext.IsSprintEnabled)
            {
                __instance.MovementContext.SetPoseLevel(1f, true);
                return false;
            }
            return true;
        }
        else
        {
#if DEBUG
            Logger.LogError("nope");
#endif
        }
        return true;
    }
}

/// <summary>
/// Disables the check for is ai in movement context. could break things in the future
/// </summary>
public class MovementContextIsAIPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertyGetter(typeof(MovementContext), nameof(MovementContext.IsAI));
    }

    [PatchPrefix]
    public static bool Patch(ref bool __result)
    {
        __result = false;
        return false;
    }
}

#if SPT5
/// <summary>
/// zzap fork (2026-12-27): some doors are the fixed half of a double door - the map has the door component switched off but
/// still marked operatable. EFT's own door opener (bots SAIN leaves alone, the infected of the Labs event) only looks at that
/// mark, so a bot next to one tried to open it every few seconds for the whole raid, each try an error (the component never
/// woke up, so it has no grips). Such a door is a wall: never a door to pass. SAIN's own opener already skips them.
/// </summary>
public class FixedDoorLeafPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotDoorOpener), nameof(BotDoorOpener.WantPassTheDoor));
    }

    [PatchPrefix]
    public static bool Prefix(NavMeshDoorLink infoStruct, ref bool __result)
    {
        var door = infoStruct == null ? null : infoStruct.Door;
        if (door == null || door.enabled)
        {
            return true;
        }
        __result = false;
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("door.fixedLeafSkipped");
        return false;
    }
}
#endif

/// <summary>
/// Disables can be snapped for all players, its only used for door opening and ai
/// </summary>
#if SPT5
// "return true" is one piece of code shared by hundreds of functions, so CanBeSnapped itself can not be patched. The game reads it
// only while an interaction starts, to tell the animator that the player does not have to walk up first.
public class CanBeSnappedPatch : ModulePatch
{
    internal static bool Starting;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MovementContext), nameof(MovementContext.StartInteraction));
    }

    [PatchPrefix]
    public static void PatchPrefix()
    {
        Starting = true;
    }

    [PatchPostfix]
    public static void PatchPostfix()
    {
        Starting = false;
    }
}

public class InteractionApproachedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MovementContext), nameof(MovementContext.PlayerAnimatorSetInteraction));
    }

    [PatchPrefix]
    public static void PatchPrefix(bool isInteracting, ref bool approached)
    {
        if (CanBeSnappedPatch.Starting && isInteracting)
        {
            approached = true;
        }
    }
}
#else
public class CanBeSnappedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertyGetter(typeof(Player), nameof(Player.CanBeSnapped));
    }

    [PatchPrefix]
    public static bool Patch(ref bool __result)
    {
        __result = false;
        return false;
    }
}
#endif

public class GlobalShootSettingsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // The settings' Update is compiled into the reader that calls it.
        return AccessTools.Method(typeof(BotSettingsComponents), nameof(BotSettingsComponents.Create));
    }

    [PatchPostfix]
    public static void PatchPrefix(BotSettingsComponents __result)
    {
        BotGlobalShootData __instance = __result?.Shoot;
        if (__instance == null)
        {
            return;
        }
#else
        return AccessTools.Method(typeof(BotGlobalShootData), nameof(BotGlobalShootData.Update));
    }

    [PatchPostfix]
    public static void PatchPrefix(BotGlobalShootData __instance)
    {
#endif
        //__instance.CAN_STOP_SHOOT_CAUSE_ANIMATOR = true;
        __instance.MAX_DIST_COEF = 100f;
    }
}

public class StopShootCauseAnimatorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(ShootData), nameof(ShootData.OnMoveStateChanged));
    }

    [PatchPrefix]
    public static bool PatchPostfix(ShootData __instance)
    {
        __instance.CanShootByState = true;
        return false;
    }
}

public class PoseStaminaPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Physical), nameof(Physical.ConsumePoseLevelChange));
    }

    [PatchPrefix]
    public static bool PatchPrefix(Physical __instance)
    {
        if (__instance._player.IsAI)
        {
            return false;
        }
        return true;
    }
}

/// <summary>
/// Disable specific functions in Manual Update that might be causing erratic movement in sain bots.
/// </summary>
public class BotMoverManualUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.ManualUpdate));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        if (!SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return true;
        }
        __instance.LocalAvoidance.DropOffset();
        __instance.PositionOnWayInner = __instance._owner.Position;

        //__instance.method_16();
        //__instance.method_15();
#if SPT5
        __instance.CheckPause(); // 4.1 method_14
#else
        __instance.method_14();
#endif
        //__instance.LocalAvoidance.ManualUpdate();
        return false;
    }
}

#if SPT5
/// <summary>
/// The game's own path walking and navmesh pull-back stay off while SAIN moves the bot: in combat, and during a slide or dive
/// (there the pull-back yanked the bot back to its last linked point; BotAdvancedMoves re-links it where the move ends).
/// SPT 5.0: BotMover.ManualFixedUpdate is compiled into BotOwner.UpdateManual / FixedUpdate, so its two moving steps are stopped
/// here. Its first step (CheckPathAndSetCollidersState) only sets the bot's collider state and keeps running.
/// </summary>
internal static class GameMovement
{
    public static bool Allowed(BotMover mover)
    {
        BotOwner owner = mover._owner;
        if (BotAdvancedMoves.AnyMoving && BotAdvancedMoves.IsMoving(owner?.GetPlayer))
        {
            return false;
        }
        return !SAINEnableClass.IsBotInCombat(owner);
    }
}

public class BotMoverMovePlayerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.MovePlayer));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        return GameMovement.Allowed(__instance);
    }
}

public class BotMoverNavMeshLinkerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.NavMeshLinker));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        return GameMovement.Allowed(__instance);
    }
}
#else
/// <summary>
/// Disable specific functions in Manual Update that might be causing erratic movement in sain bots if they are in combat.
/// </summary>
public class BotMoverManualFixedUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotMover), nameof(BotMover.ManualFixedUpdate));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotMover __instance)
    {
        return !SAINEnableClass.IsBotInCombat(__instance._owner);
    }
}
#endif

public class AimStaminaPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Physical), nameof(Physical.Aim));
    }

    [PatchPrefix]
    public static bool PatchPrefix(Physical __instance)
    {
        if (__instance._player.IsAI)
        {
            return false;
        }
        return true;
    }
}

public class CrawlPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotPathFinderCorePoints), nameof(BotPathFinderCorePoints.PreStartWay));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotPathFinderCorePoints __instance, ref bool __result)
    {
        if (!SAINEnableClass.IsBotInCombat(__instance._owner))
        {
            return true;
        }
        __result = false;
        return false;
    }
}

public class EncumberedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PhysicalBase), nameof(PhysicalBase.UpdateWeightLimits));
    }

    [PatchPrefix]
    public static bool PatchPrefix(PhysicalBase __instance)
    {
        //if (___bool_7)
        //{
        //    return true;
        //}
        IPlayer player = __instance._playerBridge.iPlayer;
        if (player == null)
        {
#if DEBUG
            Logger.LogWarning($"Player is Null, can't set weight limits for AI.");
#endif
            return true;
        }
        if (!player.IsAI)
        {
            return true;
        }
        if (SAINEnableClass.IsSAINDisabledForBot(player.AIData.BotOwner))
        {
            return true;
        }

        // Copy Pasted from original EFT code, there is a check to not enable weight limits for AI
        GlobalConfiguration.InertiaSettings inertia = Singleton<GlobalConfiguration>.Instance.Inertia;
        Vector3 b2 = new(
            inertia.InertiaLimitsStep * (float)__instance._playerBridge.Skills.Strength.SummaryLevel,
            inertia.InertiaLimitsStep * (float)__instance._playerBridge.Skills.Strength.SummaryLevel,
            0f
        );
        __instance.BaseInertiaLimits = inertia.InertiaLimits + b2;
        //__instance.WalkOverweightLimits = stamina.WalkOverweightLimits * d + b;
        //__instance.BaseOverweightLimits = stamina.BaseOverweightLimits * d + b;
        //__instance.SprintOverweightLimits = stamina.SprintOverweightLimits * d + b;
        //__instance.WalkSpeedOverweightLimits = stamina.WalkSpeedOverweightLimits * d + b;
        __instance.WalkOverweightLimits.Set(9000f, 10000f);
        __instance.BaseOverweightLimits.Set(9000f, 10000f);
        __instance.SprintOverweightLimits.Set(9000f, 10000f);
        __instance.WalkSpeedOverweightLimits.Set(9000f, 10000f);
        // End of CopyPaste

        return false;
    }
}
