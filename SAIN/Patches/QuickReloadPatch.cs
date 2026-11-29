using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Shoot;

/// <summary>
/// zzap fork: in a fight, bots reload like a player double-tapping R - the empty magazine is dropped instead of stowed
/// (FirearmController.QuickReloadMag, same result callback as BSG's BotReload.ReloadMagazine). F6 Close Combat > Quick Reload.
/// Since 2026-11-29 only when it is an emergency (KeepReason, from COMET W04 by Chazut, MIT).
/// </summary>
public class QuickReloadPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotReload), nameof(BotReload.ReloadMagazine));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotReload __instance, Magazine foundMag)
    {
        var settings = GlobalSettingsClass.Instance?.General?.CloseCombat;
        BotOwner owner = __instance._owner;
        if (settings == null || !settings.QuickReload || owner == null || foundMag == null)
        {
            return true;
        }
        if (!SAINEnableClass.GetSAIN(owner.ProfileId, out BotComponent bot))
        {
            return true;
        }
        if (bot.Info.SkipsZzapCloseCombat(settings.PmcOnly))
        {
            return true;
        }
        var enemy = bot.GoalEnemy;
        var controller = __instance.ShootController;
        var weapon = controller?.Item as Weapon;
        if (controller == null || weapon == null)
        {
            return true;
        }
        // zzap (2026-11-29, from COMET by Chazut, MIT - W04 "emergency reload"): drop the magazine only when the gun is nearly
        // empty AND the enemy presses right now, with 2+ loaded spares that fit and feed. Before, any visible enemy at any range
        // made it urgent and the ammo left was checked only otherwise (COMET Reserve raid: mags with 10/20 dropped, one at 81.6 m
        // with no incoming fire; 1st stage Factory: all 23 quick reloads unneeded, 21 of them half full).
        int spares = WeaponLog.FeedingSpareMagazines(owner.GetPlayer, weapon);
        string keep = KeepReason(
            owner.Memory.IsUnderFire,
            enemy != null && enemy.IsVisible,
            enemy != null && enemy.Seen ? enemy.TimeSinceSeen : 999f,
            enemy?.RealDistance ?? 999f,
            WeaponLog.LoadedRounds(weapon),
            WeaponLog.RoundCapacity(weapon),
            weapon.GetCurrentMagazine() != null,
            spares,
            settings
        );
        if (keep != null)
        {
            TacticDiagnostics.Count("weapon.quickReload.normal." + keep);
            if (keep == "spares")
            {
                TacticDiagnostics.Count("weapon.quickReload.keptLastSpare");
            }
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Reload] [{bot.name}] normal reload, keeping the magazine ({keep}) - {spares} usable spare(s) | {WeaponLog.Guns(owner)}");
            return true;
        }
        // zzap (2026-11-29, from COMET by Chazut, MIT): remember the magazine about to hit the floor - picked up after the fight.
        MagazineRecovery.ExpectDrop(owner.ProfileId, weapon.GetCurrentMagazine()?.Id.ToString());
        __instance._reloadType = BotReload.EReloadType.MagReload;
        controller.QuickReloadMag(
            foundMag,
            delegate
            {
                __instance._nextReloadTime = Time.time + 0.5f;
                __instance.Reloading = false;
                __instance.AddAmmoToMagazines();
            }
        );
        TacticDiagnostics.Count("weapon.quickReload");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Reload] [{bot.name}] quick reload - magazine dropped, {spares - 1} spare left after | {WeaponLog.Guns(owner)}");
        return false;
    }

    /// <summary>
    /// Null = emergency, drop the magazine; else why a normal reload keeps it (COMET W04 order): "pressure" - not shot at and no
    /// enemy within QuickReloadThreatDistance that is in sight or was seen under 3 s ago; "ammo" - more than
    /// QuickReloadMaxAmmoPercent of the gun's capacity still loaded; "nomag" - nothing inserted to drop; "spares" - fewer than 2
    /// loaded, fitting, feeding spares (the one going in included, so one stays). Pure, so the 1st stage links it as is.
    /// </summary>
    public static string KeepReason(bool underFire, bool enemyVisible, float timeSinceSeen, float enemyDistance, int loaded, int capacity, bool hasMagazine, int feedingSpares, CloseCombatSettings s)
    {
        bool close = enemyDistance >= 0f && enemyDistance < s.QuickReloadThreatDistance && (enemyVisible || timeSinceSeen < 3f);
        if (!underFire && !close)
        {
            return "pressure";
        }
        if (capacity <= 0 || loaded * 100f > s.QuickReloadMaxAmmoPercent * capacity)
        {
            return "ammo";
        }
        if (!hasMagazine)
        {
            return "nomag";
        }
        if (feedingSpares < 2)
        {
            return "spares";
        }
        return null;
    }
}
