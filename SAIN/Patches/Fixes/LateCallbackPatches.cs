#if SPT5
using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;
using RaidWorld = EFT.GameWorld;

namespace SAIN.Patches.Fixes;

/// <summary>
/// zzap (SAIN 5.0.0-rc4 by Chazut and ArchangelWTF): first aid, surgery or a weapon change that ends while the raid is being taken
/// down still calls the bot's weapon manager, which is gone by then. Only during that take-down is the late call dropped.
/// </summary>
internal static class LateCallback
{
    internal static bool TornDown(BotOwner owner)
    {
        return owner?.WeaponManager is { _disposed: true, Selector: null }
            && Singleton<AbstractGame>.Instance?.Status is GameStatus.SoftStopping or GameStatus.Stopping or GameStatus.Stopped;
    }
}

internal sealed class LateFirstAidPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotFirstAid.__c__DisplayClass42_0), nameof(BotFirstAid.__c__DisplayClass42_0._ApplyToSelf_b__1));
    }

    [PatchPrefix]
    public static bool Prefix(BotFirstAid.__c__DisplayClass42_0 __instance)
    {
        if (!LateCallback.TornDown(__instance?.__4__this?._owner))
        {
            return true;
        }
        TacticDiagnostics.Count("deadBug.lateFirstAid");
        return false;
    }
}

internal sealed class LateSurgeryPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(BotSurgicalKit.__c__DisplayClass11_0),
            nameof(BotSurgicalKit.__c__DisplayClass11_0._ApplyToCurrentPart_b__1)
        );
    }

    [PatchPrefix]
    public static bool Prefix(BotSurgicalKit.__c__DisplayClass11_0 __instance)
    {
        if (!LateCallback.TornDown(__instance?.__4__this?._owner))
        {
            return true;
        }
        TacticDiagnostics.Count("deadBug.lateSurgery");
        return false;
    }
}

/// <summary>A weapon that finishes coming up. SafeWeaponTakenPatch covers the other way into the same place.</summary>
internal sealed class LateWeaponDrawPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(BotWeaponSelector.__c__DisplayClass58_0),
            nameof(BotWeaponSelector.__c__DisplayClass58_0._TryChangeToSlot_b__0)
        );
    }

    [PatchPrefix]
    public static bool Prefix(BotWeaponSelector.__c__DisplayClass58_0 __instance)
    {
        BotOwner owner = __instance?.__4__this?._owner;
        if (!LateCallback.TornDown(owner) || owner.WeaponManager.Melee != null)
        {
            return true;
        }
        TacticDiagnostics.Count("deadBug.lateWeaponDraw");
        return false;
    }
}

/// <summary>The Partisan's timer can outlive the raid. Its caller takes "nobody" for an answer, but the search needs a player list.</summary>
internal sealed class PartisanKarmaPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(AIPlaceLogicPartisan), nameof(AIPlaceLogicPartisan.PlayerWithWorstKarma));
    }

    [PatchPrefix]
    public static bool Prefix(ref IPlayer __result)
    {
        RaidWorld world = Singleton<RaidWorld>.Instance;
        if (world != null && world.AllAlivePlayersList != null)
        {
            return true;
        }
        __result = null;
        return false;
    }
}

/// <summary>A boss's grenade order goes to a player looked up by id, who may be gone. The game only minds a missing place.</summary>
internal sealed class CachedGrenadeRequestPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(BotRequestController),
            nameof(BotRequestController.TryActivateThrowGrenadeRequest),
            [typeof(Player), typeof(bool), typeof(Il2CppSystem.Action)]
        );
    }

    [PatchPrefix]
    public static bool Prefix(Player targetToThrow, bool onlyCached, ref bool __result)
    {
        if (!onlyCached)
        {
            return true;
        }
        if (targetToThrow != null && targetToThrow.AIData is { } data)
        {
            var place = data.PlaceInfo;
            if (place == null || place.GrenadePlaces != null)
            {
                return true;
            }
        }
        __result = false;
        return false;
    }
}

/// <summary>
/// A bot taken off the map during the raid (it extracted) stays on the game's lists, and clearing up at raid end throws an error for
/// each of them. Take it off the lists when its body is removed.
/// </summary>
internal sealed class RemovedBotCleanupPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.OnDestroy));
    }

    [PatchPrefix]
    public static void Prefix(Player __instance)
    {
        try
        {
            LocalGame game = Singleton<AbstractGame>.Instance?.TryCast<LocalGame>();
            if (game == null || game.Status is GameStatus.Stopping or GameStatus.Stopped)
            {
                return;
            }
            if (Remove(game._bots, __instance) | Remove(game._players, __instance))
            {
                TacticDiagnostics.Count("deadBug.removedBotOffLists");
            }
        }
        catch (Exception exception)
        {
            Logger.LogWarning($"[DeadBug] removed bot could not be taken off the lists: {exception.Message}");
        }
    }

    private static bool Remove(Il2CppSystem.Collections.Generic.Dictionary<string, Player> players, Player player)
    {
        if (players == null)
        {
            return false;
        }
        string key = null;
        foreach (var pair in players)
        {
            // The body is being destroyed: Unity's own == would already call it null, so compare the pointers.
            if (pair.Value is { } other && other.Pointer == player.Pointer)
            {
                key = pair.Key;
                break;
            }
        }
        return key != null && players.Remove(key);
    }
}
#endif
