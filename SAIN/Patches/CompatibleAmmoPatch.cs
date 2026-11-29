using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Shoot;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - Raid457 "physically compatible magazines with the wrong ammunition",
/// Client/ReloadInventoryAdapter.cs): a STANAG loaded with .300 BLK fits a 5.56 M4's well, and EFT's reload pick
/// (BotReload.GetMagazineForReload) takes the fullest magazine the well accepts whatever its rounds - the bot loaded it and
/// stopped firing after the chambered round, with a loaded secondary (1st stage Factory smoke 20: 7-8 wrong loads, ~1,600 s with
/// rounds in the gun and no shot). A magazine whose next round doesn't fit the chamber (Magazine.IsAmmoCompatible) is no longer
/// picked: the fullest one that feeds is, or none (then EFT refills magazines from loose rounds as it does when it finds none).
/// </summary>
public class CompatibleReloadMagazinePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotReload), nameof(BotReload.GetMagazineForReload));
    }

    [PatchPostfix]
    public static void PatchPostfix(BotReload __instance, Weapon weapon, ref Magazine __result)
    {
        if (__result == null || weapon == null || WeaponLog.Feeds(weapon, __result))
        {
            return;
        }
        __result = WeaponLog.BestFeedingMagazine(__instance, weapon);
        TacticDiagnostics.Count(__result != null ? "reload.wrongAmmo.otherMag" : "reload.wrongAmmo.none");
        if (__result == null)
        {
            __instance.AddAmmoToMagazines();
        }
    }
}

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - Raid457): EFT's HaveBullets counts the rounds in the gun whatever they are, so
/// an inserted magazine of the wrong ammunition kept "has bullets" true after the chamber ran dry - no reload, no weapon change,
/// no shot. With the chamber at or under EFT's critical count and the magazine's next round not fitting it, the answer is no:
/// the native reload / weapon change then runs as for an empty gun. EFT's threshold and the last chambered shot are kept.
/// </summary>
public class CompatibleHaveBulletsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertyGetter(typeof(BotWeaponManager), nameof(BotWeaponManager.HaveBullets));
    }

    private sealed class Seen
    {
        public object Round;
        public Weapon Weapon;
        public bool Feeds;
    }

    // HaveBullets is read many times a frame: remember the answer per magazine until its next round or the gun changes.
    private static readonly ConditionalWeakTable<Magazine, Seen> _seen = new();

    [PatchPostfix]
    public static void PatchPostfix(BotWeaponManager __instance, ref bool __result)
    {
        if (!__result)
        {
            return;
        }
        var weapon = __instance.CurrentWeapon;
        if (weapon == null || weapon.ChamberAmmoCount > __instance.CriticalBulletCount)
        {
            return;
        }
        var mag = weapon.GetCurrentMagazine();
        if (mag == null || mag.Count == 0)
        {
            return;
        }
        var seen = _seen.GetOrCreateValue(mag);
        object round = WeaponLog.NextRound(mag);
        if (!ReferenceEquals(seen.Round, round) || !ReferenceEquals(seen.Weapon, weapon))
        {
            seen.Round = round;
            seen.Weapon = weapon;
            seen.Feeds = WeaponLog.Feeds(weapon, mag);
            if (!seen.Feeds)
            {
                TacticDiagnostics.Count("reload.wrongAmmo.noBullets");
            }
        }
        if (!seen.Feeds)
        {
            __result = false;
        }
    }
}
