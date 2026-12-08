using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Shoot;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - W04 magazine recovery, Client/QuickReloadAdapter.ObserveDroppedReloadMagazine):
/// EFT throws the old magazine of a quick reload through GameWorld.ThrowItem; the LootItem it returns is remembered for the bot
/// that just dropped it (MagazineRecovery.ExpectDrop / OnThrown). The pickup is MagazineLootPicker.
/// </summary>
public class MagazineThrownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(
            typeof(EFT.GameWorld),
            nameof(EFT.GameWorld.ThrowItem),
            new[] { typeof(Item), typeof(IPlayer), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(bool), typeof(float) });

    [PatchPostfix]
    public static void PatchPostfix(Item item, IPlayer player, LootItem __result)
    {
        try
        {
            if (__result == null || item is not Magazine || player == null || !ReferenceEquals(__result.Item, item))
            {
                return;
            }
            MagazineRecovery.OnThrown(player.ProfileId, new MagazineLoot(__result));
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[MagRecovery] throw observe failed: {ex.GetBaseException().Message}");
        }
    }
}

/// <summary>The dropped magazine as EFT's LootItem.</summary>
public sealed class MagazineLoot : IDroppedMagazine
{
    public readonly LootItem Loot;
    private readonly string _id;

    public MagazineLoot(LootItem loot)
    {
        Loot = loot;
        _id = loot.Item.Id.ToString();
    }

    public string Id => _id;
    public Vector3 Position => Loot != null ? Loot.transform.position : Vector3.zero;
    public bool InWorld => Loot != null && Loot.Item != null && Loot.gameObject.activeInHierarchy;

    private static int _mask = -1;

    public bool Obstructed(Vector3 head)
    {
        if (_mask < 0)
        {
            _mask = LayerMask.GetMask("HighPolyCollider", "Terrain", "Door");
        }
        return Physics.Linecast(head, Position + Vector3.up * 0.05f, out var hit, _mask, QueryTriggerInteraction.Ignore)
            && hit.collider != null && hit.collider.GetComponentInParent<LootItem>() != Loot;
    }
}

/// <summary>
/// COMET's pickup, run the way EFT's own BotItemTaker.PickupAction does it (zzap 2026-11-30, after 2 of 2 in-game pickups were
/// not confirmed): the move is planned first (ItemManipulator.QuickFindAppropriatePlace into the equipment, simulated), then
/// MovementState.Pickup(true) plays the pickup and its callback runs the inventory transaction right there, and the transaction's
/// answer ends the pickup state (Pickup(false)). The same LootItem moves into the gear (nothing spawned or copied); confirmed only
/// when the magazine id is in the equipment afterwards. A magazine still rolling (physics on) is not taken, as in EFT.
/// </summary>
public sealed class MagazineLootPicker : IMagazinePicker
{
    private const float TIMEOUT = 8f;

    private sealed class State
    {
        public bool Picking, Moving, Answered;
        public object RequestedFrom;
        public Action Callback;
        public int Token;
        public IResult Answer;
        public string Fault;
        public float StartedAt;
    }

    private readonly Dictionary<string, State> _states = new();

    public EMagazinePick Tick(BotComponent bot, IDroppedMagazine magazine, out string why)
    {
        why = string.Empty;
        var player = bot.Player;
        if (player == null || magazine is not MagazineLoot loot)
        {
            why = "noItem";
            return EMagazinePick.Failed;
        }
        if (!_states.TryGetValue(bot.ProfileId, out var s))
        {
            _states[bot.ProfileId] = s = new State();
        }
        if (s.Answered)
        {
            bool ok = s.Fault == null && s.Answer?.Succeed == true
                && player.Inventory.Equipment.GetAllItems().Any(i => i.Id.ToString() == loot.Id);
            if (!ok && TacticDiagnostics.LogOn)
            {
                string answer = s.Fault != null ? $"faulted {s.Fault}"
                    : s.Answer == null ? "no result"
                    : s.Answer.Succeed ? "succeeded but the magazine is not in the gear" : $"refused: {s.Answer.Error}";
                TacticDiagnostics.LogCloseCombat($"[MagRecovery] [{bot.name}] pickup not confirmed - {answer}; magazine still on the floor: {loot.InWorld}");
            }
            Reset(bot, s);
            why = ok ? string.Empty : "notConfirmed";
            return ok ? EMagazinePick.Done : EMagazinePick.Failed;
        }
        if (s.Picking && Time.time - s.StartedAt > TIMEOUT)
        {
            why = s.Moving ? "inventoryTimeout" : "pickupTimeout";
            Reset(bot, s);
            return EMagazinePick.Failed;
        }
        var movement = player.MovementContext;
        if (s.Picking && !s.Moving && !ReferenceEquals(movement.OverridenState, movement.PickUpState))
        {
            // The native pickup state was interrupted before its callback: ask again.
            s.Picking = false;
            s.RequestedFrom = null;
            s.Token++;
        }
        if (s.Picking)
        {
            return EMagazinePick.Working;
        }
        if (!loot.InWorld)
        {
            why = "noItem";
            Reset(bot, s);
            return EMagazinePick.Failed;
        }
        if (loot.Loot.IsPhysicsOn)
        {
            return EMagazinePick.Working;
        }
        var inventory = player.InventoryController;
#if SPT5
        var equipmentOnly = new Il2CppSystem.Collections.Generic.List<CompoundItem>(); // EFT 1.3.5 takes an Il2CppSystem IEnumerable
        equipmentOnly.Add(inventory.Inventory.Equipment);
        var place = ItemManipulator.QuickFindAppropriatePlace(loot.Loot.Item, inventory, equipmentOnly, ItemManipulator.EMoveItemOrder.PickUp, true);
#else
        var place = ItemManipulator.QuickFindAppropriatePlace(loot.Loot.Item, inventory, new[] { inventory.Inventory.Equipment }, ItemManipulator.EMoveItemOrder.PickUp, true);
#endif
        if (!place.Succeeded)
        {
            why = "noSpace";
            Reset(bot, s);
            return EMagazinePick.Failed;
        }
        var current = player.CurrentManagedState;
        if (movement.OverridenState != null || ReferenceEquals(s.RequestedFrom, current))
        {
            return EMagazinePick.Working;
        }
        s.RequestedFrom = current;
        int token = ++s.Token;
        var plan = place.Value;
        s.Callback = () =>
        {
            if (s.Token != token)
            {
                return;
            }
            s.Moving = true;
            try
            {
                inventory.RunNetworkTransaction(plan, result =>
                {
                    if (s.Token != token)
                    {
                        return;
                    }
                    s.Answer = result;
                    s.Answered = true;
                    try
                    {
                        if (result.Succeed)
                        {
                            player.UpdateInteractionCast();
                        }
                        player.CurrentManagedState.Pickup(false, null);
                    }
                    catch (Exception)
                    {
                    }
                });
            }
            catch (Exception ex)
            {
                s.Fault = ex.GetBaseException().Message;
                s.Answered = true;
            }
        };
        s.StartedAt = Time.time;
        current.Pickup(true, s.Callback);
        s.Picking = ReferenceEquals(movement.OverridenState, movement.PickUpState);
        return EMagazinePick.Working;
    }

    public void Cancel(BotComponent bot)
    {
        if (bot != null && _states.TryGetValue(bot.ProfileId, out var s))
        {
            Reset(bot, s);
        }
    }

    private void Reset(BotComponent bot, State s)
    {
        var player = bot.Player;
        try
        {
            var movement = player?.MovementContext;
            if (movement != null)
            {
                // Still in the pickup state this picker started (its callback not run yet, or the move not answered yet): end it.
                if (s.Picking && !s.Answered && ReferenceEquals(movement.OverridenState, movement.PickUpState)
                    && (ReferenceEquals(movement.PickupAction, s.Callback) || (s.Moving && movement.PickupAction == null)))
                {
                    player.CurrentManagedState.Pickup(false, null);
                    player.UpdateInteractionCast();
                }
                if (ReferenceEquals(movement.PickupAction, s.Callback))
                {
                    movement.PickupAction = null;
                }
            }
        }
        catch (Exception)
        {
        }
        s.Picking = false;
        s.Moving = false;
        s.Answered = false;
        s.Answer = null;
        s.Fault = null;
        s.RequestedFrom = null;
        s.Callback = null;
        s.Token++;
    }
}
