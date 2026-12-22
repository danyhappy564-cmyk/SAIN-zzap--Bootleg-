using SAIN.Helpers;
using EFT;
using EFT.InventoryLogic;

namespace SAIN.SAINComponent.Classes.Decision;

/// <summary>
/// zzap (2026-12-23, SAIN 5.0.0-rc3 by Chazut and Archangel, MIT - CombatReload.cs): guns loaded round by round (SKS, tube shotguns,
/// bolt-action rifles with a fixed magazine) take ten seconds and more to fill. The bot used to stand there loading with an enemy in
/// front of it. The game itself can end such a reload after the round in hand - asked for with a trigger press.
/// </summary>
internal static class CombatReload
{
    internal struct Interruption
    {
        private Weapon _weapon;
        private float _until;

        internal bool Active => _weapon != null;

        internal bool RequestFinish(Player.FirearmController firearm)
        {
            if (!TryFinish(firearm))
            {
                return false;
            }
            _weapon = firearm.Weapon;
            _until = float.PositiveInfinity;
            return true;
        }

        // The short pause starts when the gun is back up, not while the last round is still going in.
        internal void Observe(Weapon held, bool reloading, float now)
        {
            if (!Il2.Same(held, _weapon) || now >= _until)
            {
                this = default;
            }
            else if (!reloading && float.IsPositiveInfinity(_until))
            {
                _until = now + 3f;
            }
        }

        internal bool Hold(Weapon held, bool recentContact) => recentContact && Il2.Same(_weapon, held) && Usable(held) && HasLiveRound(held);
    }

    internal static bool NeedToDefend(bool visible, bool canShoot, float sinceHit) => (visible && canShoot) || sinceHit < 1.5f;

    /// <summary>Opening the bolt with a live round in the gun and the enemy in the sights disarms the bot.</summary>
    internal static bool KeepReady(Weapon weapon, bool visible, bool canShoot, bool rushing) =>
        ((visible && canShoot) || rushing) && LoadsLoose(weapon) && Usable(weapon) && HasLiveRound(weapon);

    internal static bool LoadsLoose(Weapon weapon) =>
        weapon != null && weapon.ReloadMode is Weapon.EReloadMode.InternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport;

    internal static bool LoadsOneAtATime(Player.FirearmController firearm) =>
        Il2.Is<Player.FirearmController.ReloadInternalMagBase>(firearm?.CurrentOperation);

    private static bool TryFinish(Player.FirearmController firearm)
    {
        if (!Il2.Is<Player.FirearmController.ReloadInternalMagBase>(firearm?.CurrentOperation, out var operation)
            || !operation.CanAbort
            || operation.ReloadAborted)
        {
            return false;
        }
        var weapon = firearm.Weapon;
        var magazine = operation._magazine;
        if (!Usable(weapon) || magazine == null || !Il2.Same(magazine, weapon.GetCurrentMagazine()))
        {
            return false;
        }
        // With the bolt open the game commits the inserted rounds and chambers the top one only when the animation ends: check that the
        // round in hand really gives a loaded gun.
        if (!HasLiveRound(weapon))
        {
            int inserted = operation.AmmoToLoadIntoMag;
            if (!Il2.Is<Player.FirearmController.ReloadInternalMagWithOpenBoltOperation>(operation)
                || inserted <= 0
                || inserted + magazine.Count > magazine.MaxCount
                || weapon.Chambers.Length == 0)
            {
                return false;
            }
            var round = operation._ammoPack?.GetAmmoToReload(inserted - 1);
            if (round == null || round.IsUsed || !weapon.Chambers[0].CanAccept(round) || !magazine.CheckCompatibility(round))
            {
                return false;
            }
        }
        operation.SetTriggerPressed(true);
        return operation.ReloadAborted;
    }

    private static bool Usable(Weapon weapon) =>
        weapon != null && weapon.Repairable.Durability > 0f && weapon.MalfState.State == Weapon.EMalfunctionState.None;

    private static bool HasLiveRound(Weapon weapon)
    {
        var chambers = weapon.Chambers;
        for (int i = 0; i < chambers.Length; i++)
        {
            if (Il2.Is<Ammo>(chambers[i].ContainedItem, out var round) && !round.IsUsed && chambers[i].CanAccept(round))
            {
                return true;
            }
        }
        return chambers.Length == 0 && weapon.GetCurrentMagazine()?.Count > 0;
    }
}
