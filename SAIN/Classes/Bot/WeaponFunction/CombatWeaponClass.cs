using SAIN.Helpers;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// zzap fork (2026-09-28 field report): bots reloaded mid-fight and never used the DMR/sniper in slot 2.
///  - Pistol swap: magazine dry, enemy in sight and close -> pistol instead of reload (called from the reload decision).
///  - Long-range swap: slot 2 is a DMR/sniper and the enemy is far -> use it; back to the main gun when they close in.
/// BSG's own selector treats slot 2 as the "support" weapon for its out-of-ammo swap, which is why a sniper came out
/// at 5m and a pistol never did. Its 25s weapon-change throttle is cleared for these swaps.
/// Quick reload (drop the mag) is a Harmony patch on BotReload.ReloadMagazine (Patches/QuickReloadPatch.cs).
/// F6: General > Close Combat (zzap).
/// </summary>
public class CombatWeaponClass : BotComponentClassBase
{
    public CombatWeaponClass(BotComponent bot)
        : base(bot)
    {
        TickRequirement = ESAINTickState.OnlyBotActive;
        TickInterval = 0.25f;
    }

    private static CloseCombatSettings Settings
    {
        get { return GlobalSettingsClass.Instance?.General?.CloseCombat; }
    }

    private bool Applies
    {
        get
        {
            var s = Settings;
            return s != null && !Bot.Info.SkipsZzapCloseCombat(s.PmcOnly);
        }
    }

    private bool _pistolByUs;
    private bool _longRangeByUs;
    private float _nextLongRangeCheck;

    /// <summary>
    /// Called from the reload decision right before a reload starts. True = the pistol is coming out instead.
    /// </summary>
    /// <summary>
    /// EFT put our pistol away itself (BotWeaponSelector.ManualUpdate / CanReload -> TryChangeToMain, or BotFirstAid
    /// cancelling a heal -> TakePrevWeapon): same 5 s hold-off as our own return, so the main gun gets reloaded first
    /// (Labs sim Bot143). Checked here and in PistolReady - ManualUpdate returns early while the weapon isn't ready, so the
    /// reload check could offer the pistol again first (15:34 sim Bot81: pistol again 1.7 s after a cancelled heal).
    /// </summary>
    private void NoteEftPutPistolAway(EquipmentSlot slot)
    {
        if (_pistolByUs && slot != EquipmentSlot.Holster)
        {
            _pistolByUs = false;
            _pistolBackHeldNoted = false;
            _pistolRefusedUntil = Time.time + 5f;
            TacticDiagnostics.Count("weapon.pistolBackByEft");
        }
        // 10/13 21:47 sim (Bot161 MCX 0/30 +3 mags): the pistol drawn by the out-of-ammo fallback (not by us, so the check
        // above missed it) was put away by EFT's reload (TryChangeToMain) and the reload utility drew it again 1.8s later,
        // before the main gun was reloaded. Any pistol -> other gun change we didn't make gets the same 5s hold-off.
        else if (_lastSlot == EquipmentSlot.Holster && slot != EquipmentSlot.Holster && Time.time - _ourChangeTime > 1f)
        {
            _pistolRefusedUntil = Mathf.Max(_pistolRefusedUntil, Time.time + 5f);
            TacticDiagnostics.Count("weapon.pistolAwayByEft.holdOff");
        }
        _lastSlot = slot;
    }

    private EquipmentSlot _lastSlot = EquipmentSlot.FirstPrimaryWeapon;
    private float _ourChangeTime = -10f;

    /// <summary>
    /// SAIN drew the DMR / sniper for a far enemy and still holds it. EFT's reload check (BotReloadMagazine.CanReload ->
    /// TryChangeToMain) would draw the main gun back whenever the enemy is far - i.e. every time this gun needs a reload
    /// (NoTryChangeToEmptyMainPatch skips that while this is true).
    /// </summary>
    public bool HoldsLongRangeByChoice
    {
        get
        {
            var wm = BotOwner?.WeaponManager;
            if (_indoorByUs && wm?.Selector != null && wm.Selector.EquipmentSlot == _indoorRifleSlot
                && SlotWeapon(wm.Selector, _indoorRifleSlot) is Weapon rifle && WeaponLog.HasAmmoFor(Bot.Player, rifle))
            {
                return true;
            }
            return _longRangeByUs && wm?.Selector != null && wm.Selector.EquipmentSlot == EquipmentSlot.SecondPrimaryWeapon
                && wm.SecondWeaponInfo != null && WeaponLog.HasAmmoFor(Bot.Player, wm.SecondWeaponInfo.weapon);
        }
    }

    /// <summary>A loaded pistol we could switch to right now (not already in hands).</summary>
    public bool PistolReady()
    {
        var wm = BotOwner.WeaponManager;
        if (wm?.Selector != null)
        {
            NoteEftPutPistolAway(wm.Selector.EquipmentSlot);
        }
        if (!Applies || !Settings.PistolSwap || wm?.Selector == null || wm.Selector.EquipmentSlot == EquipmentSlot.Holster)
        {
            return false;
        }
        if (Time.time < _pistolRefusedUntil)
        {
            return false;
        }
        var pistol = wm.PistolWeaponInfo;
        // BotWeaponInfo.BulletCount reads the gun IN HAND (here the main gun), not the pistol (kb 2.34).
        return pistol != null && WeaponLog.LoadedRounds(pistol.weapon) > 0;
    }

    // zzap: the game refused the holster swap (13th/14th sims: 245-306 refusals, the same bots re-asking every tick and
    // never reloading in between) - don't offer the pistol again for 3s.
    private float _pistolRefusedUntil;
    private bool _pistolBackHeldNoted;

    /// <summary>ReloadUtility picked the pistol (mag nearly empty, enemy in sight within 30m).</summary>
    public bool SwapToPistol(Enemy enemy, float ammoRatio)
    {
        if (!PistolReady() || !ForceChange(EquipmentSlot.Holster))
        {
            _pistolRefusedUntil = Time.time + 3f;
            TacticDiagnostics.Count("weapon.pistolSwap.refused");
            return false;
        }
        _pistolByUs = true;
        TacticDiagnostics.Count("weapon.pistolSwap");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] mag {ammoRatio:P0}, enemy {enemy.RealDistance:0}m in sight -> PISTOL instead of reload");
        return true;
    }

    public bool TrySwapInsteadOfReload(Enemy enemy)
    {
        var s = Settings;
        if (!Applies || !s.PistolSwap || enemy == null)
        {
            return false;
        }
        var wm = BotOwner.WeaponManager;
        var selector = wm?.Selector;
        if (selector == null || wm.Reload == null || wm.Reload.BulletCount > 0)
        {
            return false;
        }
        if (selector.EquipmentSlot == EquipmentSlot.Holster || Time.time < _pistolRefusedUntil)
        {
            return false;
        }
        bool inSight = enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 1.5f);
        if (!inSight || enemy.RealDistance > s.PistolSwapMaxDistance)
        {
            return false;
        }
        var pistol = wm.PistolWeaponInfo;
        if (pistol == null || WeaponLog.LoadedRounds(pistol.weapon) <= 0)
        {
            TacticDiagnostics.Count("weapon.pistolSwap.noPistolOrAmmo");
            return false;
        }
        if (!ForceChange(EquipmentSlot.Holster))
        {
            _pistolRefusedUntil = Time.time + 3f;
            TacticDiagnostics.Count("weapon.pistolSwap.refused");
            return false;
        }
        _pistolByUs = true;
        TacticDiagnostics.Count("weapon.pistolSwap");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] magazine empty, enemy {enemy.RealDistance:0}m in sight -> PISTOL instead of reload");
        return true;
    }

    public override void ManualUpdate()
    {
        // zzap (Remix 4.2 feedback): keep BSG's per-slot weapon table in step with looted guns (WeaponInfoSync)
        WeaponInfoSync.Tick(BotOwner);
        if (!Applies)
        {
            return;
        }
        var wm = BotOwner.WeaponManager;
        var selector = wm?.Selector;
        if (selector == null || !selector.IsWeaponReady || wm.Reload == null || wm.Reload.Reloading)
        {
            return;
        }
        if (!Il2.Is<Player.FirearmController>(Player.HandsController))
        {
            return;
        }
        var s = Settings;
        Enemy enemy = Bot.GoalEnemy;
        EquipmentSlot slot = selector.EquipmentSlot;

        NoteEftPutPistolAway(slot);

        if (slot == EquipmentSlot.Holster && _pistolByUs)
        {
            bool empty = wm.PistolWeaponInfo == null || wm.PistolWeaponInfo.BulletCount <= 0;
            // 10/12 sim ping-pong (Bot27, 1 round in the main gun): the goal enemy switched to one shooting at us but not seen
            // yet, which counted as "gone" -> main gun back unreloaded -> he showed up 2s later -> pistol again. Someone
            // shooting at us in the last 6s is not gone.
            bool shotAtMe = enemy != null && enemy.Status.ShotAtMe && enemy.Status.TimeLastShotAtMe > 0f
                && Time.time - enemy.Status.TimeLastShotAtMe < 6f;
            bool gone = enemy == null || (!enemy.IsVisible && !shotAtMe && (!enemy.Seen || enemy.TimeSinceSeen > 6f));
            bool far = enemy != null && enemy.RealDistance > s.PistolSwapMaxDistance + 15f;
            if (!gone && !_pistolBackHeldNoted && enemy != null && !enemy.IsVisible && (!enemy.Seen || enemy.TimeSinceSeen > 6f))
            {
                _pistolBackHeldNoted = true;
                TacticDiagnostics.Count("weapon.pistolBackHeld");
            }
            if (empty || gone || far)
            {
                string why = empty ? "pistol empty" : gone ? "enemy gone" : "enemy far";
                if (ForceChange(selector._mainWeapon))
                {
                    _pistolByUs = false;
                    // Give the main gun time to be reloaded before the pistol is offered again.
                    _pistolRefusedUntil = Time.time + 5f;
                    _pistolBackHeldNoted = false;
                    TacticDiagnostics.Count("weapon.pistolBack");
                    if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] back to the main gun ({why})");
                }
            }
            return;
        }

        // zzap 8.2 (from COMET 1.3.0 W05 by Chazut, MIT): indoors the assault rifle, not the bolt-action.
        if (IndoorRifleTick(s, selector, enemy, slot))
        {
            return;
        }

        if (slot == EquipmentSlot.SecondPrimaryWeapon && _longRangeByUs)
        {
            bool close = enemy != null && enemy.RealDistance < s.SniperSwapBackDistance;
            bool gone = enemy == null || !enemy.Seen || enemy.TimeSinceSeen > 20f;
            // 23:30 sim Reserve Bot132 (G28 <-> Vector 4 times in 20 s): the goal enemy flipped between the one in sight at 81m
            // and an old one unseen for 33 s, and each flip read as "gone". Another far enemy seen in the last 20 s keeps it.
            if (gone && !close && OtherFarEnemySeen(s.SniperSwapBackDistance))
            {
                gone = false;
                if (!_keptLongRangeNoted)
                {
                    _keptLongRangeNoted = true;
                    TacticDiagnostics.Count("weapon.keptLongRange.otherEnemy");
                }
            }
            // WeaponLog.HasAmmoFor: EFT's CheckHaveAmmoForReload answers for the gun in hand and may change weapon itself
            bool empty = wm.SecondWeaponInfo == null || !WeaponLog.HasAmmoFor(Bot.Player, wm.SecondWeaponInfo.weapon);
            if (close || gone || empty)
            {
                string why = close ? $"enemy {enemy.RealDistance:0}m" : gone ? "enemy gone" : "no ammo";
                if (ForceChange(selector._mainWeapon))
                {
                    _longRangeByUs = false;
                    _keptLongRangeNoted = false;
                    TacticDiagnostics.Count("weapon.longRangeBack");
                    if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] long-range weapon away, main gun ({why})");
                }
            }
            return;
        }

        if (!s.SniperSwap || slot != selector._mainWeapon || Time.time < _nextLongRangeCheck || enemy == null)
        {
            return;
        }
        _nextLongRangeCheck = Time.time + 1f;
        bool seen = enemy.IsVisible || (enemy.Seen && enemy.TimeSinceSeen < 2f);
        if (!seen || enemy.RealDistance < s.SniperSwapMinDistance)
        {
            return;
        }
        if (!IsLongRange(Il2.As<Weapon>(selector.SecondPrimaryWeaponItem)) || IsLongRange(Il2.As<Weapon>(selector.FirstPrimaryWeaponItem)))
        {
            return;
        }
        // Indoors a bolt-action long-range gun would only be put away again by the indoor rule.
        if (s.IndoorRifleOverBolt && Indoors && Il2.As<Weapon>(selector.SecondPrimaryWeaponItem)?.BoltAction == true
            && Il2.As<Weapon>(selector.FirstPrimaryWeaponItem)?.WeapClass == "assaultRifle")
        {
            return;
        }
        var second = wm.SecondWeaponInfo;
        // the 2nd gun isn't in hand here - BulletCount / CheckHaveAmmoForReload would answer for the main gun
        if (second == null || !WeaponLog.HasAmmoFor(Bot.Player, second.weapon))
        {
            return;
        }
        if (ForceChange(EquipmentSlot.SecondPrimaryWeapon))
        {
            _longRangeByUs = true;
            _pistolByUs = false;
            TacticDiagnostics.Count("weapon.longRange");
            if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
                $"[Weapon] [{Bot.name}] enemy {enemy.RealDistance:0}m -> {selector.SecondPrimaryWeaponItem.ShortName.Localized()} (long range)"
            );
        }
    }

    private bool _keptLongRangeNoted;

    // zzap 8.2 (from COMET 1.3.0 W05 by Chazut, MIT - HBHellfire on Customs held a 5-round Mosin indoors with a loaded AKS-74UB in
    // the other slot): indoors, a bolt-action in hand and an assault rifle in the other primary slot with at least 10 rounds it can
    // fire -> the rifle. Back outside (see OUTDOOR_BACK) with no enemy close (seen within 6 s), the bolt-action comes back.
    private const int INDOOR_RIFLE_ROUNDS = 10;
    // 12-04 in-game Ground Zero (Bot1 rifle 64 s, bolt 70 s, rifle 134 s, bolt 143 s, rifle 149 s): doorways, arcades and roofed
    // walkways flipped the rule every few seconds. Swap in only after 1.5 s indoors, keep the rifle at least 15 s, and go back only
    // after 6 s outside.
    private const float INDOOR_CONFIRM = 1.5f, INDOOR_MIN_HOLD = 15f, OUTDOOR_BACK = 6f;
    private bool _indoorByUs;
    private EquipmentSlot _indoorFrom, _indoorRifleSlot;
    private float _outdoorSince = -1f, _nextIndoorCheck, _indoorSince = -1f, _indoorSwapTime;

    private bool Indoors => Bot.Memory.Location.IsIndoors || Bot.Memory.Location.UnderRoof;

    private static Weapon SlotWeapon(BotWeaponSelector selector, EquipmentSlot slot) =>
        slot == EquipmentSlot.FirstPrimaryWeapon ? Il2.As<Weapon>(selector.FirstPrimaryWeaponItem)
        : slot == EquipmentSlot.SecondPrimaryWeapon ? Il2.As<Weapon>(selector.SecondPrimaryWeaponItem)
        : null;

    private bool IndoorRifleTick(CloseCombatSettings s, BotWeaponSelector selector, Enemy enemy, EquipmentSlot slot)
    {
        if (!s.IndoorRifleOverBolt)
        {
            _indoorByUs = false;
            return false;
        }
        bool indoors = Indoors;
        if (_indoorByUs)
        {
            if (slot != _indoorRifleSlot)
            {
                // someone else changed the weapon (out of ammo, pistol, EFT) - the rule starts over from what is in hand
                _indoorByUs = false;
                return false;
            }
            if (indoors)
            {
                _outdoorSince = -1f;
                return true;
            }
            if (_outdoorSince < 0f)
            {
                _outdoorSince = Time.time;
            }
            bool close = enemy != null && enemy.RealDistance < s.SniperSwapBackDistance
                && (enemy.IsVisible || enemy.Seen && enemy.TimeSinceSeen < 6f);
            if (Time.time - _outdoorSince < OUTDOOR_BACK || Time.time - _indoorSwapTime < INDOOR_MIN_HOLD || close)
            {
                return true;
            }
            var bolt = SlotWeapon(selector, _indoorFrom);
            if (bolt == null || !WeaponLog.HasAmmoFor(Bot.Player, bolt))
            {
                _indoorByUs = false;
                return false;
            }
            if (ForceChange(_indoorFrom))
            {
                _indoorByUs = false;
                // a long-range gun in the second slot goes back under the long-range rule
                _longRangeByUs = _indoorFrom == EquipmentSlot.SecondPrimaryWeapon && _indoorFrom != selector._mainWeapon;
                TacticDiagnostics.Count("weapon.indoorRifle.back");
                if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] outdoors again -> {bolt.ShortName.Localized()} (bolt-action)");
            }
            return true;
        }
        if (!indoors)
        {
            _indoorSince = -1f;
            return false;
        }
        if (_indoorSince < 0f)
        {
            _indoorSince = Time.time;
        }
        if (Time.time - _indoorSince < INDOOR_CONFIRM || Time.time < _nextIndoorCheck
            || slot != EquipmentSlot.FirstPrimaryWeapon && slot != EquipmentSlot.SecondPrimaryWeapon)
        {
            return false;
        }
        _nextIndoorCheck = Time.time + 1f;
        var held = SlotWeapon(selector, slot);
        var otherSlot = slot == EquipmentSlot.FirstPrimaryWeapon ? EquipmentSlot.SecondPrimaryWeapon : EquipmentSlot.FirstPrimaryWeapon;
        var other = SlotWeapon(selector, otherSlot);
        if (held == null || other == null || !held.BoltAction || other.BoltAction || other.WeapClass != "assaultRifle")
        {
            return false;
        }
        if (!WeaponLog.HasUsableRounds(Bot.Player, other, INDOOR_RIFLE_ROUNDS))
        {
            TacticDiagnostics.Count("weapon.indoorRifle.lowAmmo");
            return false;
        }
        if (!ForceChange(otherSlot))
        {
            TacticDiagnostics.Count("weapon.indoorRifle.refused");
            return false;
        }
        _indoorByUs = true;
        _indoorFrom = slot;
        _indoorRifleSlot = otherSlot;
        _outdoorSince = -1f;
        _indoorSwapTime = Time.time;
        _longRangeByUs = false;
        TacticDiagnostics.Count("weapon.indoorRifle");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[Weapon] [{Bot.name}] indoors: {held.ShortName.Localized()} (bolt-action) -> {other.ShortName.Localized()}");
        return true;
    }

    // Any known enemy (not only the goal enemy) seen in the last 20 s and still farther than the swap-back distance.
    private bool OtherFarEnemySeen(float minDistance)
    {
        var known = Bot.EnemyController.KnownEnemies;
        for (int i = 0; i < known.Count; i++)
        {
            Enemy other = known[i];
            if (other != null && other.Seen && other.TimeSinceSeen <= 20f && other.RealDistance >= minDistance)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsLongRange(Weapon weapon)
    {
        if (weapon == null)
        {
            return false;
        }
        string weapClass = weapon.WeapClass;
        return weapClass == "sniperRifle" || weapClass == "marksmanRifle";
    }

    private bool ForceChange(EquipmentSlot slot)
    {
        var selector = BotOwner.WeaponManager.Selector;
        // BSG throttles weapon changes to one per CHANGE_WEAPON_PERIOD (25s); these swaps are deliberate.
        selector._nextChangeTime = 0f;
        _ourChangeTime = Time.time;
        return selector.TryChangeToSlot(slot, true);
    }
}
