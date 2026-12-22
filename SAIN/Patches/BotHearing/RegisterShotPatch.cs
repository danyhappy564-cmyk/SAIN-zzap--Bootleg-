using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.Helpers;
using SPT.Reflection.Patching;

namespace SAIN.Patches.BotHearing;

/// <summary>
/// This patch enables registering shots in the game world, allowing bots to track if bullets flew by them
/// </summary>
public class RegisterShotPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // RegisterShot is an empty function whose code is shared with thousands of others, a patch there runs for all of them.
        // Every bullet and pellet a weapon fires goes through here, and so do grenade fragments, which are skipped below.
        return AccessTools.Method(typeof(BallisticsCalculator), nameof(BallisticsCalculator.Shoot), [typeof(Shot)]);
    }

    [PatchPostfix]
    public static void Patch(Shot shot)
    {
        Item weapon = shot?.Weapon;
        if (!Il2.Is<Weapon>(weapon))
        {
            return;
        }
        Player player = Il2.As<Player>(shot.Player?.iPlayer);
        if (player != null)
        {
            GameWorldComponent.Instance?.RegisterShot(player, shot, weapon);
        }
    }
#else
        return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.RegisterShot));
    }

    [PatchPrefix]
    public static void PatchPrefix(Player ____player, Item weapon, Shot shot)
    {
        GameWorldComponent.Instance?.RegisterShot(____player, shot, weapon);
    }
#endif
}
