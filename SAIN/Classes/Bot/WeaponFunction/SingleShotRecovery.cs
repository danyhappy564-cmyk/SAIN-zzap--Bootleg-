using SAIN.Helpers;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.SAINComponent.Classes.Tactics;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// zzap (2026-12-23, SAIN 5.0.0-rc3 by Chazut and Archangel, MIT - SingleShotRecovery.cs): a single shot ends when its fire and idle
/// animation events have both arrived. When one is lost the gun stays in that shot for good and every trigger press is swallowed. The
/// game's own cooldown keeps counting below zero, so a shot more than a second overdue is a stuck one.
/// </summary>
internal static class SingleShotRecovery
{
    /// <summary>True when the trigger press was used up here.</summary>
    internal static bool Check(BotComponent bot, Player.FirearmController gun, bool triggerRequested)
    {
        if (gun == null || !Il2.Is<Player.FirearmController.FireOperation>(gun.CurrentOperation, out var shot))
        {
            return false;
        }
        float cooldown = shot._singleFireCooldownTime;
        if (!(cooldown <= -1f)
            || !float.IsFinite(cooldown)
            || shot._readyToExit
            || Il2.TypeName(shot) != nameof(Player.FirearmController.FireOperation)
            || gun.Destroyed
            || bot.IsDead
            || !Il2.Same(gun, bot.Player.HandsController)
            || gun.Weapon == null
            || gun.Weapon.MalfState.State != Weapon.EMalfunctionState.None
            || gun.IsInLauncherMode())
        {
            return false;
        }

        var planned = shot._plannedAction;
        bool pending = planned != null || shot._openInventory || gun.IsInventoryOpen();
        if (shot._isShotFired && !pending)
        {
            shot.FastForward();
            TacticDiagnostics.Count("shoot.stuck.finished");
            return false;
        }
        // Never fire on a timeout alone: only a new trigger press may use the round already taken out of the gun.
        if (!shot._isShotFired && !pending && triggerRequested && shot._singleShotData.AmmoToFire != null && gun.CanPressTrigger())
        {
            shot.FastForward();
            TacticDiagnostics.Count("shoot.stuck.fired");
            return true;
        }
        if (!shot._isShotFired && cooldown > -2.5f)
        {
            return false;
        }

        shot.SetTriggerPressed(false);
        shot._secondShotPlanned = false;
        shot.ExitOperation();
        // A queued reload that fails calls back without replacing the finished shot: leave it once, don't run the callback again.
        if (planned != null && !gun.Destroyed && Il2.Same(gun.CurrentOperation, shot) && shot.State == Player.EOperationState.Finished)
        {
            shot.SwitchToIdling();
        }
        TacticDiagnostics.Count("shoot.stuck.released");
        return true;
    }
}
