using System.Collections.Generic;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;

namespace SAIN.SAINComponent.Classes;

public class BotWeightManagement : BotComponentClassBase
{
    public BotWeightManagement(BotComponent sain)
        : base(sain)
    {
        CanEverTick = false;
    }

    public override void Init()
    {
        if (GlobalSettingsClass.Instance.General.BOT_INERTIA_TOGGLE)
        {
            GetSlots();
#if SPT5
            // Interop exposes the field as a property (Traverse.Field finds nothing there); the native Func wraps a managed one.
            Player.InventoryController.Inventory.TotalWeight = new Deferred<float>((System.Func<float>)GetBotTotalWeight);
#else
            Traverse.Create(Player.InventoryController.Inventory).Field<Deferred<float>>("TotalWeight").Value = new Deferred<float>(
                GetBotTotalWeight
            );
#endif
            Player.Physical.EncumberDisabled = false;
        }
        base.Init();
    }

    private void GetSlots()
    {
        _slots.Clear();
        foreach (var slot in _botEquipmentSlots)
        {
            _slots.Add(Player.Equipment.GetSlot(slot));
        }
    }

    private float GetBotTotalWeight()
    {
        // zzap Rebuild (SAIN rc2 8d3b5f84): the slots were cleared here, so every later weight check read 0 kg.
        float result = InventoryEquipment.GetTotalWeight(_slots);
        // Logger.LogWarning(result);
        return result;
    }

#if SPT5
    private readonly Il2CppSystem.Collections.Generic.List<Slot> _slots = new(); // EFT 1.3.5 GetTotalWeight takes an Il2CppSystem IEnumerable
#else
    private readonly List<Slot> _slots = [];
#endif

    public static readonly EquipmentSlot[] _botEquipmentSlots =
    [
        EquipmentSlot.Backpack,
        EquipmentSlot.TacticalVest,
        EquipmentSlot.ArmorVest,
        EquipmentSlot.Eyewear,
        EquipmentSlot.FaceCover,
        EquipmentSlot.Headwear,
        EquipmentSlot.Earpiece,
        EquipmentSlot.FirstPrimaryWeapon,
        EquipmentSlot.SecondPrimaryWeapon,
        EquipmentSlot.Holster,
        EquipmentSlot.Pockets,
    ];
}
