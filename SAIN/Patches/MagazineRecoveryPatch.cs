using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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
/// COMET's pickup: EFT's own pickup animation (MovementState.Pickup with a callback - retried once the movement state is idle),
/// then ItemManipulator.QuickFindAppropriatePlace into the equipment and the inventory transaction, which moves that same LootItem
/// into the gear (nothing spawned or copied). Confirmed only when the magazine id is in the equipment afterwards.
/// </summary>
public sealed class MagazineLootPicker : IMagazinePicker
{
    private sealed class State
    {
        public bool Picking, Ready;
        public object RequestedFrom;
        public Action Callback;
        public int Token;
        public Task<IResult> Transaction;
        public float TransactionAt;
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
        if (s.Transaction != null)
        {
            if (!s.Transaction.IsCompleted)
            {
                if (Time.time - s.TransactionAt > 8f)
                {
                    why = "inventoryTimeout";
                    Reset(bot, s);
                    return EMagazinePick.Failed;
                }
                return EMagazinePick.Working;
            }
            var task = s.Transaction;
            s.Transaction = null;
            bool ok = task.Status == TaskStatus.RanToCompletion && task.Result.Succeed
                && player.Inventory.Equipment.GetAllItems().Any(i => i.Id.ToString() == loot.Id);
            if (task.IsFaulted)
            {
                _ = task.Exception;
            }
            Reset(bot, s);
            why = ok ? string.Empty : "notConfirmed";
            if (!ok && TacticDiagnostics.LogOn)
            {
                // In-game 2026-11-29: 2 of 2 pickups ended here - say what the game answered.
                string answer = task.IsFaulted ? $"faulted {task.Exception?.GetBaseException().Message}"
                    : task.Status != TaskStatus.RanToCompletion ? task.Status.ToString()
                    : task.Result == null ? "no result"
                    : task.Result.Succeed ? "succeeded but the magazine is not in the gear" : $"refused: {task.Result.Error}";
                TacticDiagnostics.LogCloseCombat($"[MagRecovery] [{bot.name}] pickup not confirmed - {answer}; magazine still on the floor: {loot.InWorld}");
            }
            return ok ? EMagazinePick.Done : EMagazinePick.Failed;
        }
        var movement = player.MovementContext;
        if (s.Picking && !s.Ready && !ReferenceEquals(movement.OverridenState, movement.PickUpState))
        {
            // The native pickup state was interrupted: ask again.
            s.Picking = false;
            s.RequestedFrom = null;
            s.Token++;
        }
        if (!s.Picking)
        {
            if (!loot.InWorld)
            {
                why = "noItem";
                Reset(bot, s);
                return EMagazinePick.Failed;
            }
            var current = player.CurrentManagedState;
            if (movement.OverridenState == null && !ReferenceEquals(s.RequestedFrom, current))
            {
                s.RequestedFrom = current;
                int token = ++s.Token;
                s.Callback = () =>
                {
                    if (s.Token == token)
                    {
                        s.Ready = true;
                    }
                };
                current.Pickup(true, s.Callback);
                s.Picking = ReferenceEquals(movement.OverridenState, movement.PickUpState);
            }
            return EMagazinePick.Working;
        }
        if (!s.Ready)
        {
            return EMagazinePick.Working;
        }
        var inventory = player.InventoryController;
        var place = ItemManipulator.QuickFindAppropriatePlace(loot.Loot.Item, inventory, new[] { inventory.Inventory.Equipment }, ItemManipulator.EMoveItemOrder.PickUp, true);
        if (!place.Succeeded)
        {
            why = "noSpace";
            Reset(bot, s);
            return EMagazinePick.Failed;
        }
        s.TransactionAt = Time.time;
        s.Transaction = inventory.TryRunNetworkTransaction(place, null);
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
                if (s.Picking && ReferenceEquals(movement.OverridenState, movement.PickUpState)
                    && (ReferenceEquals(movement.PickupAction, s.Callback) || (s.Ready && movement.PickupAction == null)))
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
        if (s.Transaction != null)
        {
            // A pending inventory move keeps running; observe a late fault without holding the bot.
            s.Transaction.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            s.Transaction = null;
        }
        s.Picking = false;
        s.Ready = false;
        s.RequestedFrom = null;
        s.Callback = null;
        s.Token++;
    }
}
