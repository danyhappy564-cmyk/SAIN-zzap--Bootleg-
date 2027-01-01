using SAIN.Helpers;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Medical;

/// <summary>
/// zzap 8.2 (from COMET 1.3.0 H01 by Chazut, MIT - "repeated first aid on a nearly healthy PMC", Client/MedicalChoiceAdapter.cs):
/// a player reported bots wrapping the same wound over and over near full health. After one complete application EFT's
/// MedsInHandsOperation.HaveToContinue only asks whether the kit has any HP left, so the hands controller queues the same limb again
/// even for one missing HP, or for a bleed the kit can no longer pay for. For a SAIN bot doing first aid on one limb, the repeat is
/// now taken only while the kit still has something to do there: HP to restore below the bot's heal threshold (head and chest also
/// at 25 % or less), or an active bleed or fracture it treats. EFT finishes the animation and runs its normal callbacks; a newly
/// active bleed or another limb is picked up by the next first-aid check. Surgery, stims and players keep EFT's behaviour.
/// </summary>
public class FirstAidRepeatPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player.MedsController.MedsInHandsOperation), "HaveToContinue");
    }

    [PatchPostfix]
    public static void PatchPostfix(Player.MedsController.MedsInHandsOperation __instance, ref bool __result)
    {
        if (!__result)
        {
            return;
        }
        var controller = __instance._controller;
        var player = controller?._player;
        if (player == null || !player.IsAI || player.HandsController != controller
            || !Il2.Is<Meds>(controller.Item, out var item) || Il2.Is<Stimulator>(item)
            || !SAINEnableClass.GetSAIN(player.ProfileId, out BotComponent bot) || bot == null)
        {
            return;
        }
        // zzap (SAIN 5.0.0 RC5.2 #90): a hit cancels the treatment but leaves it marked as in use. Another round then loses the game's
        // own finish callback, and the bot could neither heal, reload nor throw a grenade for the rest of the raid.
        var meds = bot.BotOwner?.Medecine;
        if (meds?.FirstAid == null || meds.SurgicalKit == null || meds.Stimulators == null)
        {
            return;
        }
        if (FirstAidCost.Cancelled(meds))
        {
            __result = false;
            TacticDiagnostics.Count("medical.firstAid.cancelledFinished");
            return;
        }
        if (!meds.FirstAid.Using || __instance._bodyPartQueue == null || __instance._bodyPartQueue.Count != 1)
        {
            return;
        }
        EBodyPart part = __instance._bodyPartQueue.Peek();
        if (part == EBodyPart.Common || FirstAidCost.StillUseful(bot, item, part))
        {
            return;
        }
        __result = false;
        TacticDiagnostics.Count("medical.firstAid.repeatStopped");
    }
}

/// <summary>zzap 8.2 (from COMET 1.3.0 H01 by Chazut, MIT): what a first-aid item can still do on a limb, and whether it can stop a
/// bleed after EFT has spent it on HP (EFT spends the kit on HP during the animation and charges the bleed cost at the end).</summary>
public static class FirstAidCost
{
    /// <summary>A first aid or surgery a hit has cancelled, still marked as in use while nothing is being used.</summary>
    public static bool Cancelled(BotMedecine meds) =>
        (meds.FirstAid._using && meds.FirstAid._lastIsCanceled || meds.SurgicalKit._using && meds.SurgicalKit._lastIsCanceled)
        && !meds.FirstAid.Using && !meds.SurgicalKit.Using && !meds.Stimulators.Using;

    public static bool CanRestoreHp(Meds item) => item.MedKitComponent?.HpResourceRate > 0;

    public static bool Treats(Meds item, EDamageEffectType effect) =>
        item.HealthEffectsComponent != null
        && item.HealthEffectsComponent.DamageEffects.TryGetValue(effect, out var spec)
        && (item.MedKitComponent == null || item.MedKitComponent.HpResource >= spec.Cost);

    public static bool NeedsHp(float fraction, EBodyPart part, float threshold) =>
        fraction < 1f && (fraction < threshold || (part == EBodyPart.Head || part == EBodyPart.Chest) && fraction <= 0.25f);

    public static bool CoversBleedAfterHp(Meds item, EDamageEffectType effect, float missingHp)
    {
        var kit = item.MedKitComponent;
        if (kit == null)
        {
            return true;
        }
        return kit.HpResource - Mathf.Min(missingHp, Mathf.Max(0f, kit.HpResourceRate))
            >= item.HealthEffectsComponent.DamageEffects[effect].Cost;
    }

    public static bool StillUseful(BotComponent bot, Meds item, EBodyPart part)
    {
        var health = bot.Player.HealthController;
        if (CanRestoreHp(item) && !health.IsBodyPartDestroyed(part)
            && NeedsHp(health.GetBodyPartHealth(part, false).Normalized, part,
                bot.BotOwner.Settings.FileSettings.Mind.PART_PERCENT_TO_HEAL))
        {
            return true;
        }
        return Treats(item, EDamageEffectType.HeavyBleeding) && health.FindActiveEffect<IHeavyBleeding>(part) != null
            || Treats(item, EDamageEffectType.LightBleeding) && health.FindActiveEffect<ILightBleeding>(part) != null
            || Treats(item, EDamageEffectType.Fracture) && health.FindActiveEffect<IFracture>(part) != null;
    }

    private static readonly System.Collections.Generic.List<Meds> _meds = new(16);

    private static readonly EBodyPart[] BodyParts =
        [EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg];

    /// <summary>A wound that needs care and nothing carried can treat it (from COMET 1.3.0 / SAIN 5.0.0-rc4 by Chazut).</summary>
    public static bool LacksTreatment(BotComponent bot)
    {
        var health = bot.Player.HealthController;
        var inventory = bot.Player.InventoryController;
        var mind = bot.BotOwner.Settings.FileSettings.Mind;
        if (health == null || inventory == null)
        {
            return false;
        }
        bool read = false;
        try
        {
            foreach (EBodyPart part in BodyParts)
            {
                bool destroyed = health.IsBodyPartDestroyed(part);
                EDamageEffectType? need = health.FindActiveEffect<IHeavyBleeding>(part) != null ? EDamageEffectType.HeavyBleeding
                    : health.FindActiveEffect<ILightBleeding>(part) != null ? EDamageEffectType.LightBleeding
                    : destroyed ? EDamageEffectType.DestroyedPart
                    : health.FindActiveEffect<IFracture>(part) != null ? EDamageEffectType.Fracture
                    : null;
                var hp = health.GetBodyPartHealth(part, false);
                if (!need.HasValue && !NeedsHp(hp.Normalized, part, mind.PART_PERCENT_TO_HEAL))
                {
                    continue;
                }
                if (!read)
                {
                    read = true;
                    inventory.GetAcceptableItemsNonAlloc(BotMedecine.anySlots, _meds);
                }
                bool treatable = false;
                foreach (Meds med in _meds)
                {
                    if (med == null || Il2.Is<Stimulator>(med) || med.MedKitComponent != null && med.MedKitComponent.HpResource <= 0f)
                    {
                        continue;
                    }
                    if (need.HasValue ? Treats(med, need.Value) : CanRestoreHp(med))
                    {
                        treatable = true;
                        break;
                    }
                }
                if (!treatable)
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            _meds.Clear();
        }
    }

    /// <summary>
    /// EFT's first aid takes the first medkit that lists a bleed and checks the template only, so a kit that will spend its last
    /// points on HP and then can't pay for the bleed gets used - and used again (COMET's Nov 26 capture: three applications on a
    /// bleeding chest, bleed never stopped). If the chosen item can't cover the bleed after the HP it will spend, another carried
    /// item that treats this bleed and can pay is used instead; with none, EFT's choice stays.
    /// </summary>
    public static void FundBleedKit(BotComponent bot, BotFirstAid first)
    {
#if SPT5
        // 1.3.5: _bodyPartToHeal is an Il2CppSystem.Nullable - no pattern matching on it.
        var partToHeal = first._bodyPartToHeal;
        if (!first.IsBleeding || partToHeal == null || !partToHeal.HasValue || first.CurUsingMeds is not Meds current)
        {
            return;
        }
        EBodyPart part = partToHeal.Value;
#else
        if (!first.IsBleeding || first._bodyPartToHeal is not EBodyPart part || first.CurUsingMeds is not Meds current)
        {
            return;
        }
#endif
        var health = bot.Player.HealthController;
        bool heavy = health.FindActiveEffect<IHeavyBleeding>(part) != null;
        bool light = !heavy && health.FindActiveEffect<ILightBleeding>(part) != null;
        if (!heavy && !light)
        {
            return;
        }
        var effect = heavy ? EDamageEffectType.HeavyBleeding : EDamageEffectType.LightBleeding;
        float missing = MissingHp(health, part);
        if (Treats(current, effect) && CoversBleedAfterHp(current, effect, missing))
        {
            return;
        }
        Meds best = null;
        try
        {
            var slots = first._shallUseInSafe ? BotMedecine.secureSlots : BotMedecine.anySlots;
            bot.Player.InventoryController.GetAcceptableItemsNonAlloc(slots, _meds);
            foreach (var med in _meds)
            {
                if (med == null || med == current || Il2.Is<Stimulator>(med) || Il2.Is<Drugs>(med)
                    || !Treats(med, effect) || !CoversBleedAfterHp(med, effect, missing))
                {
                    continue;
                }
                if (best == null || med.HealthEffectsComponent.UseTimeFor(part) < best.HealthEffectsComponent.UseTimeFor(part))
                {
                    best = med;
                }
            }
        }
        finally
        {
            _meds.Clear();
        }
        if (best == null)
        {
            TacticDiagnostics.Count("medical.firstAid.bleedKitUnfunded");
            return;
        }
        first.CurUsingMeds = best;
        TacticDiagnostics.Count("medical.firstAid.bleedKitSwapped");
    }

    private static float MissingHp(IHealthController health, EBodyPart part)
    {
        if (health.IsBodyPartDestroyed(part))
        {
            return 0f;
        }
        var hp = health.GetBodyPartHealth(part, false);
        return hp.Maximum - hp.Current;
    }
}
