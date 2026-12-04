using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap fork: every weapon change a SAIN bot makes, whoever asked for it (BSG, original SAIN or zzap code), as one
/// [Weapon] journal line - from -> to, who called it, each gun's rounds and spare magazines, the fight around it - plus a
/// PING-PONG flag when a bot changes 3+ times in 20s (user report 2026-09-29: main <-> pistol / main <-> second gun loops).
/// </summary>
public static class WeaponLog
{
    private const int PING_PONG_COUNT = 3;
    private const float PING_PONG_WINDOW = 20f;

    private static readonly Dictionary<string, List<float>> _recent = new();

    public static void OnChange(BotOwner owner, EquipmentSlot from, EquipmentSlot to)
    {
        // Only a log: the caller stack walk and per-gun ammo text are built when something will print them.
        if (!TacticDiagnostics.LogOn && !TacticDiagnostics.CountOn)
        {
            return;
        }
        if (owner == null || !SAINEnableClass.GetSAIN(owner.ProfileId, out BotComponent bot) || bot == null)
        {
            return;
        }
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"weapon.change.{from}->{to}");

        float now = Time.time;
        if (!_recent.TryGetValue(owner.ProfileId, out var times))
        {
            times = new List<float>();
            _recent[owner.ProfileId] = times;
        }
        times.Add(now);
        times.RemoveAll(t => now - t > PING_PONG_WINDOW);
        bool pingPong = times.Count >= PING_PONG_COUNT;
        if (pingPong)
        {
            TacticDiagnostics.Count("weapon.pingPong");
        }

        Enemy enemy = bot.GoalEnemy;
        string fight = enemy == null
            ? "no enemy"
            : $"enemy {(enemy.IsVisible ? "visible" : $"hidden {enemy.TimeSinceSeen:0}s")} {enemy.RealDistance:0}m";
        var d = bot.Decision;
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
            $"[Weapon] [{bot.name}] [{bot.Info.Personality}] {from} -> {to} | via {Caller()} | {fight}, combat={d.CurrentCombatDecision} self={d.CurrentSelfDecision} "
                + $"underFire={owner.Memory.IsUnderFire} | {Guns(owner)}"
                + (pingPong ? $" | PING-PONG ({times.Count} changes in {PING_PONG_WINDOW:0}s)" : "")
        );
    }

    /// <summary>"main M4A1 0/30 +0 mags (loose ammo: yes) | 2nd - | pistol PM 8/8 +1" for the bot's guns.</summary>
    public static string Guns(BotOwner owner)
    {
        var wm = owner?.WeaponManager;
        if (wm?.info == null)
        {
            return "guns ?";
        }
        var sb = new StringBuilder();
        EquipmentSlot inHands = wm.Selector != null ? wm.Selector.EquipmentSlot : EquipmentSlot.FirstPrimaryWeapon;
        Append(sb, owner, wm, EquipmentSlot.FirstPrimaryWeapon, "main", inHands);
        Append(sb, owner, wm, EquipmentSlot.SecondPrimaryWeapon, "2nd", inHands);
        Append(sb, owner, wm, EquipmentSlot.Holster, "pistol", inHands);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, BotOwner owner, BotWeaponManager wm, EquipmentSlot slot, string label, EquipmentSlot inHands)
    {
        if (sb.Length > 0)
        {
            sb.Append(" | ");
        }
        sb.Append(slot == inHands ? "*" : "").Append(label).Append(' ');
        if (!wm.info.TryGetValue(slot, out BotWeaponInfo info) || info?.weapon == null)
        {
            sb.Append('-');
            return;
        }
        Weapon weapon = info.weapon;
        int max = weapon.GetCurrentMagazine()?.MaxCount ?? 0;
        // This slot's own rounds (info.BulletCount reads the gun in hand - 10/10 sim journal showed the main gun's count on
        // every slot). EFT's reload check says "nothing to reload" for a full gun too, so it's only reported when not full.
        int loaded = LoadedRounds(weapon);
        sb.Append(weapon.ShortName.Localized()).Append(' ').Append(loaded).Append('/').Append(max)
            .Append(" +").Append(SpareMagazines(owner.GetPlayer, weapon)).Append(" mags")
            .Append(loaded >= max || HasAmmoFor(owner.GetPlayer, weapon) ? "" : " (no reload ammo)");
    }

    /// <summary>A gun other than the one in hand that has rounds loaded or ammo to reload - main first, then 2nd, pistol.</summary>
    public static bool PickGunWithAmmo(BotWeaponManager wm, EquipmentSlot current, out EquipmentSlot target)
    {
        target = current;
        if (wm?.info == null || wm.Selector == null)
        {
            return false;
        }
        // Two passes: a gun that is loaded right now first (15:34 sim: an empty gun with spare mags
        // was drawn and then swapped out again before it was reloaded), then one that at least has ammo to reload with.
        var slots = new[] { wm.Selector._mainWeapon, EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster };
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (EquipmentSlot slot in slots)
            {
                if (slot == current || !wm.info.TryGetValue(slot, out BotWeaponInfo info) || info == null)
                {
                    continue;
                }
                // BotWeaponInfo.BulletCount reads the gun IN HAND (BotReload.BulletCount uses the shoot controller), not this
                // slot's gun - count this slot's own magazine + chamber (Remix 4.2 feedback: the M4 in slot 2 was never chosen).
                bool ok = pass == 0 ? LoadedRounds(info.weapon) > 0 : HasAmmoFor(wm.Selector._owner?.GetPlayer, info.weapon);
                if (ok)
                {
                    target = slot;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Rounds in this gun's magazine + chamber (whether or not it is in hand). Since 2026-11-29 (from COMET Raid457 by
    /// Chazut, MIT) a magazine whose next round doesn't fit the chamber counts 0: those rounds don't fire.</summary>
    public static int LoadedRounds(Weapon weapon)
    {
        if (weapon == null)
        {
            return 0;
        }
        int chamber = weapon.ChamberAmmoCount;
        if (weapon.ReloadMode == Weapon.EReloadMode.OnlyBarrel)
        {
            return chamber;
        }
        var mag = weapon.GetCurrentMagazine();
        return (mag != null && Feeds(weapon, mag) ? mag.Count : 0) + chamber;
    }

    /// <summary>zzap (2026-11-29, from COMET Raid457 by Chazut, MIT): the magazine's next round fits this gun's chamber
    /// (EFT's Magazine.IsAmmoCompatible; an empty magazine "feeds"). A .300 BLK STANAG fits a 5.56 well but doesn't.</summary>
    public static bool Feeds(Weapon weapon, Magazine magazine)
    {
        var chambers = weapon?.Chambers;
        return magazine != null && (chambers == null || magazine.IsAmmoCompatible(chambers));
    }

    /// <summary>The magazine's next round (the top stack EFT feeds from), for caching a Feeds answer.</summary>
    public static object NextRound(Magazine magazine) => magazine?.Cartridges?.Last;

    /// <summary>zzap (2026-11-29, from COMET Raid457): BotReload.GetMagazineForReload with the feed test - the fullest reachable
    /// magazine with rounds that feeds this gun and can go in its well; not the inserted one. Null when none.</summary>
    public static Magazine BestFeedingMagazine(BotReload reload, Weapon weapon)
    {
        var slot = weapon?.GetMagazineSlot();
        var inventory = reload?._player?.InventoryController;
        if (slot == null || inventory == null)
        {
            return null;
        }
        var current = weapon.GetCurrentMagazine();
        Magazine best = null;
        try
        {
            _mags.Clear();
            inventory.GetReachableItemsOfTypeNonAlloc(_mags);
            foreach (Magazine mag in _mags)
            {
                if (mag.Count > 0 && !ReferenceEquals(mag, current) && (best == null || mag.Count > best.Count) && Feeds(weapon, mag)
                    && ItemManipulator.CheckMoveIgnoringTargetItem(mag, slot, inventory).Succeeded)
                {
                    best = mag;
                }
            }
        }
        finally
        {
            _mags.Clear();
        }
        return best;
    }

    /// <summary>
    /// Can this gun fire now or be reloaded - for ANY slot, with no side effects. BotWeaponInfo.CheckHaveAmmoForReload() can't
    /// be used for that: BotReload.CanReload looks at the gun IN HAND (ShootController.Item) whichever slot's info it is
    /// called on, and when it finds nothing it CHANGES WEAPON itself (TrySwitchToLauncherOrChangeWeapon /
    /// TryChangeWeaponCauseNoAmmo / TryChangeToMain). Asking it about the main gun while holding the pistol answered for
    /// the pistol and could swap guns (10/12 sim: Bot38 Mk 16 0/30 +0 mags &lt;-&gt; pistol every ~2 s, weapon.pingPong 70).
    /// Yes when: rounds in the gun / a carried magazine that fits it with rounds that feed it / loose rounds of its caliber
    /// (internal-magazine and barrel guns load those directly, and EFT refills an empty fitting magazine from them).
    /// </summary>
    public static bool HasAmmoFor(Player player, Weapon weapon)
    {
        if (weapon == null)
        {
            return false;
        }
        if (LoadedRounds(weapon) > 0)
        {
            return true;
        }
        var inventory = player?.InventoryController;
        if (inventory == null)
        {
            return false;
        }
        // Same places EFT's BotReload looks: magazines in the fast-access containers (rig / pockets), loose rounds in
        // pockets / rig / backpack / secure container - so "yes" here means EFT can really reload it.
        var magSlot = weapon.GetMagazineSlot();
        var chambers = weapon.Chambers;
        var chamber = chambers != null && chambers.Length > 0 ? chambers[0] : null;
        bool emptySpareMag = false;
        try
        {
            if (magSlot != null)
            {
                _mags.Clear();
                inventory.GetReachableItemsOfTypeNonAlloc(_mags);
                foreach (Magazine mag in _mags)
                {
                    if (magSlot.CanAccept(mag))
                    {
                        if (mag.Count > 0)
                        {
                            // zzap (2026-11-29, from COMET Raid457): only rounds that feed this gun
                            if (Feeds(weapon, mag))
                            {
                                return true;
                            }
                            continue;
                        }
                        emptySpareMag = true;
                    }
                }
            }
            if (chamber == null || (weapon.ReloadMode == Weapon.EReloadMode.ExternalMagazine && !emptySpareMag))
            {
                return false;
            }
            _ammo.Clear();
            inventory.GetAcceptableItemsNonAlloc(_ammoSlots, _ammo);
            foreach (Ammo ammo in _ammo)
            {
                if (ammo.StackObjectsCount > 0 && chamber.CanAccept(ammo))
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            _mags.Clear();
            _ammo.Clear();
        }
    }

    private static readonly List<Magazine> _mags = new();
    private static readonly List<Ammo> _ammo = new();
    private static readonly EquipmentSlot[] _ammoSlots = { EquipmentSlot.Pockets, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack, EquipmentSlot.SecuredContainer };

    /// <summary>Magazines the bot carries that fit this weapon, not counting the one in it.</summary>
    public static int SpareMagazines(Player player, Weapon weapon)
    {
        var slot = weapon?.GetMagazineSlot();
        var equipment = player?.InventoryController?.Inventory?.Equipment;
        if (slot == null || equipment == null)
        {
            return 0;
        }
        var current = weapon.GetCurrentMagazine();
        int count = 0;
        foreach (Item item in equipment.GetAllItems())
        {
            if (item is Magazine mag && !ReferenceEquals(mag, current) && slot.CanAccept(mag))
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// zzap (2026-11-29, from COMET by Chazut, MIT - W04 "emergency reload"): spare magazines EFT could feed this gun from now -
    /// reachable (rig / pockets, where BotReload looks), with rounds, the next round fitting the chamber (Magazine.IsAmmoCompatible:
    /// a .300 BLK STANAG fits a 5.56 well but doesn't feed), accepted by the well; not the inserted one. SpareMagazines (any carried
    /// magazine the well takes, empty or not) stays for the log line.
    /// </summary>
    public static int FeedingSpareMagazines(Player player, Weapon weapon)
    {
        var slot = weapon?.GetMagazineSlot();
        var inventory = player?.InventoryController;
        if (slot == null || inventory == null)
        {
            return 0;
        }
        var current = weapon.GetCurrentMagazine();
        var chambers = weapon.Chambers;
        int count = 0;
        try
        {
            _mags.Clear();
            inventory.GetReachableItemsOfTypeNonAlloc(_mags);
            foreach (Magazine mag in _mags)
            {
                if (!ReferenceEquals(mag, current) && mag.Count > 0 && (chambers == null || mag.IsAmmoCompatible(chambers)) && slot.CanAccept(mag))
                {
                    count++;
                }
            }
        }
        finally
        {
            _mags.Clear();
        }
        return count;
    }

    /// <summary>
    /// zzap (2026-11-29, from COMET by Chazut, MIT - "magazine exchanges without an ammo gain", Client/ReloadMagazineGain.cs):
    /// EFT's CanReload picks the fullest reachable spare and compares spares only with one another, never with the inserted
    /// magazine (COMET Nov 24 raid: a 22-round magazine dropped for a 10-round one; 1st stage Factory: 20 of 124 reloads lost
    /// rounds). True = keep the inserted magazine, it feeds at least as many rounds as the candidate. Only for detachable-magazine
    /// guns with no malfunction whose inserted magazine still feeds - an empty gun always reloads.
    /// </summary>
    public static bool KeepsCurrentMagazine(Weapon weapon, Magazine candidate, out int loaded, out int replacement)
    {
        loaded = replacement = 0;
        if (weapon == null || candidate == null || weapon.MalfState.State != Weapon.EMalfunctionState.None
            || weapon.ReloadMode is not (Weapon.EReloadMode.ExternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport))
        {
            return false;
        }
        var current = weapon.GetCurrentMagazine();
        if (current == null || ReferenceEquals(current, candidate))
        {
            return false;
        }
        loaded = FeedableRounds(weapon, current);
        if (loaded == 0)
        {
            return false;
        }
        replacement = FeedableRounds(weapon, candidate);
        return replacement <= loaded;
    }

    /// <summary>Rounds of this magazine that feed this gun (COMET): 0 when the next round doesn't fit the chamber; in a mixed
    /// magazine only the fitting stacks from the top down to the first one that doesn't (EFT feeds from the last stack).</summary>
    public static int FeedableRounds(Weapon weapon, Magazine magazine)
    {
        var chambers = weapon?.Chambers;
        if (magazine == null || magazine.Count == 0 || chambers == null || !magazine.IsAmmoCompatible(chambers))
        {
            return 0;
        }
        var stacks = magazine.Cartridges?._items;
        if (stacks == null || stacks.Count <= 1 || chambers.Length == 0)
        {
            return magazine.Count;
        }
        int count = stacks[stacks.Count - 1].StackObjectsCount;
        for (int i = stacks.Count - 2; i >= 0; i--)
        {
            bool fits = false;
            foreach (var chamber in chambers)
            {
                if (chamber.CanAccept(stacks[i]))
                {
                    fits = true;
                    break;
                }
            }
            if (!fits)
            {
                break;
            }
            count += stacks[i].StackObjectsCount;
        }
        return count;
    }

    private static readonly List<Ammo> _looseRounds = new();

    /// <summary>
    /// zzap 8.2 (from COMET 1.3.0 W05 by Chazut, MIT - Client/IndoorRifleSupply.cs): true when this gun has at least 'minimum'
    /// rounds it can actually fire - chambered and feeding rounds in it, rounds that feed from reachable spare magazines its well
    /// takes, and for an internal-magazine or barrel-only gun loose rounds that fit its chamber. Stops counting at 'minimum'.
    /// </summary>
    public static bool HasUsableRounds(Player player, Weapon weapon, int minimum)
    {
        if (weapon == null)
        {
            return false;
        }
        int rounds = LoadedRounds(weapon);
        if (rounds >= minimum)
        {
            return true;
        }
        var inventory = player?.InventoryController;
        if (inventory == null || weapon.Chambers == null || weapon.Chambers.Length == 0)
        {
            return false;
        }
        if (weapon.ReloadMode is Weapon.EReloadMode.InternalMagazine or Weapon.EReloadMode.OnlyBarrel)
        {
            try
            {
                _looseRounds.Clear();
                inventory.GetReachableItemsOfTypeNonAlloc(_looseRounds);
                foreach (Ammo round in _looseRounds)
                {
                    if (round.StackObjectsCount > 0 && weapon.Chambers[0].CanAccept(round))
                    {
                        rounds += round.StackObjectsCount;
                        if (rounds >= minimum)
                        {
                            return true;
                        }
                    }
                }
            }
            finally
            {
                _looseRounds.Clear();
            }
            return false;
        }
        var slot = weapon.GetMagazineSlot();
        if (slot == null)
        {
            return false;
        }
        var current = weapon.GetCurrentMagazine();
        try
        {
            _mags.Clear();
            inventory.GetReachableItemsOfTypeNonAlloc(_mags);
            foreach (Magazine mag in _mags)
            {
                if (ReferenceEquals(mag, current) || !slot.CanAccept(mag))
                {
                    continue;
                }
                rounds += FeedableRounds(weapon, mag);
                if (rounds >= minimum)
                {
                    return true;
                }
            }
        }
        finally
        {
            _mags.Clear();
        }
        return false;
    }

    /// <summary>What the gun holds when full: the inserted magazine's capacity + its chambers (COMET W04's low-ammo test).</summary>
    public static int RoundCapacity(Weapon weapon)
    {
        if (weapon == null)
        {
            return 0;
        }
        int chambers = weapon.Chambers?.Length ?? 0;
        if (weapon.ReloadMode == Weapon.EReloadMode.OnlyBarrel)
        {
            return chambers;
        }
        return (weapon.GetCurrentMagazine()?.MaxCount ?? 0) + chambers;
    }

    /// <summary>The methods that asked for the change (skips the selector's own plumbing and Harmony frames).</summary>
    private static string Caller()
    {
        var sb = new StringBuilder();
        int taken = 0;
        var frames = new StackTrace(2, false).GetFrames();
        if (frames == null)
        {
            return "?";
        }
        foreach (var frame in frames)
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            if (method == null || type == null)
            {
                continue;
            }
            string name = method.Name;
            if (type == typeof(WeaponLog) || name.Contains("TryChangeToSlot") || name.StartsWith("DMD<") || type.Namespace?.StartsWith("HarmonyLib") == true
                || type.Name.Contains("Patch"))
            {
                continue;
            }
            if (sb.Length > 0)
            {
                sb.Append(" <- ");
            }
            sb.Append(type.Name).Append('.').Append(name);
            if (++taken >= 3)
            {
                break;
            }
        }
        return sb.Length > 0 ? sb.ToString() : "?";
    }

    public static void Clear()
    {
        _recent.Clear();
    }
}
