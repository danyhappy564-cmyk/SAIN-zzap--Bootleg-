using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.EnvironmentEffect;
using EFT.InventoryLogic;
using EFT.NetworkPackets;
using HarmonyLib;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using SAIN.Preset.Shared.Enums;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Generic
{
    namespace SetInHands
    {
        public static class Helpers
        {
            public static void SetItemEquiped(IPlayer Player, Item Item)
            {
                if (GameWorldComponent.TryGetPlayerComponent(Player, out PlayerComponent PlayerComponent))
                {
                    PlayerComponent.SetItemEquippedInHands(Item);
                }
            }
        }

        public class SetInHands_Empty : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                return AccessTools.Method(typeof(Player), nameof(Player.SetEmptyHands));
            }

            [PatchPostfix]
            public static void Patch(Player __instance)
            {
                Helpers.SetItemEquiped(__instance, null);
            }
        }

        /// <summary>
        /// Patches method which is called when weapon is swapped.
        /// </summary>
        public class Proceed_Weapon_Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                System.Type[] Params = [typeof(Weapon), typeof(Callback<IFirearmHandsController>), typeof(bool)];
                return AccessTools.Method(typeof(Player), nameof(Player.Proceed), Params);
            }

            [PatchPostfix]
            public static void Patch(Player __instance, Weapon weapon)
            {
                Helpers.SetItemEquiped(__instance, weapon);
            }
        }

        public class SetInHands_Weapon_Stationary_Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
#if SPT5
                // Player.SetStationaryWeapon is compiled into its only caller.
                return AccessTools.Method(typeof(MovementContext), nameof(MovementContext.SetStationaryWeapon));
            }

            [PatchPostfix]
            public static void Patch(MovementContext __instance)
            {
                Helpers.SetItemEquiped(__instance._player, __instance.StationaryWeapon?.Item);
            }
#else
                return AccessTools.Method(typeof(Player), nameof(Player.SetStationaryWeapon));
            }

            [PatchPostfix]
            public static void Patch(Player __instance, Weapon weapon)
            {
                Helpers.SetItemEquiped(__instance, weapon);
            }
#endif
        }

        public class SetInHands_Knife_Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
#if SPT5
                // SetInHands(knife) is compiled into its callers. They all go through Proceed, like the weapon patch above.
                System.Type[] Params = [typeof(KnifeComponent), typeof(Callback<IKnifeController>), typeof(bool)];
                return AccessTools.Method(typeof(Player), nameof(Player.Proceed), Params);
#else
                System.Type[] Params = [typeof(KnifeComponent), typeof(Callback<IKnifeController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHands), Params);
#endif
            }

            [PatchPostfix]
            public static void Patch(Player __instance, KnifeComponent knife)
            {
                Helpers.SetItemEquiped(__instance, knife?.Item);
            }
        }

        public class SetInHands_Grenade_Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
#if SPT5
                System.Type[] Params = [typeof(ThrowWeap), typeof(Callback<IGrenadeController>), typeof(bool)];
                return AccessTools.Method(typeof(Player), nameof(Player.Proceed), Params);
#else
                System.Type[] Params = [typeof(ThrowWeap), typeof(Callback<IGrenadeController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHands), Params);
#endif
            }

            [PatchPrefix]
            public static void PatchPrefix(Player __instance, ThrowWeap throwWeap)
            {
                float range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_GrenadePinDraw;
                BotManagerComponent.Instance?.BotHearing?.PlayAISound(
                    __instance.ProfileId,
                    SAINSoundType.GrenadeDraw,
                    __instance.Position,
                    range,
                    1f
                );
                Helpers.SetItemEquiped(__instance, throwWeap);
            }
        }

        public class SetInHands_Food_Patch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                System.Type[] Params = [typeof(FoodDrink), typeof(float), typeof(int), typeof(Callback<IMedsController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHands), Params);
            }

            [PatchPrefix]
            public static void PatchPrefix(Player __instance, FoodDrink foodDrink)
            {
                float range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_EatDrink;
                BotManagerComponent.Instance?.BotHearing?.PlayAISound(
                    __instance.ProfileId,
                    SAINSoundType.Food,
                    __instance.Position,
                    range,
                    1f
                );
                Helpers.SetItemEquiped(__instance, foodDrink);
            }
        }

        public class SetInHands_Meds_Patch1 : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                System.Type[] Params = [typeof(Meds), typeof(EBodyPart), typeof(int), typeof(Callback<IMedsController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHands), Params);
            }

            [PatchPrefix]
            public static void PatchPrefix(Meds meds, Player __instance)
            {
                SAINSoundType soundType;
                float range;
                if (meds != null && meds.HealthEffectsComponent.AffectsAny([EDamageEffectType.DestroyedPart]))
                {
                    soundType = SAINSoundType.Surgery;
                    range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_Surgery;
                }
                else
                {
                    soundType = SAINSoundType.Heal;
                    range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_Healing;
                }
                BotManagerComponent.Instance?.BotHearing?.PlayAISound(__instance.ProfileId, soundType, __instance.Position, range, 1f);
                Helpers.SetItemEquiped(__instance, meds);
            }
        }

        public class SetInHands_Meds_Patch2 : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                System.Type[] Params = [typeof(Meds), typeof(OneAndList<EBodyPart>), typeof(int), typeof(Callback<IMedsController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHands), Params);
            }

            [PatchPrefix]
            public static void PatchPrefix(Meds meds, Player __instance)
            {
                SAINSoundType soundType;
                float range;
                if (meds != null && meds.HealthEffectsComponent.AffectsAny([EDamageEffectType.DestroyedPart]))
                {
                    soundType = SAINSoundType.Surgery;
                    range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_Surgery;
                }
                else
                {
                    soundType = SAINSoundType.Heal;
                    range = SAINPlugin.LoadedPreset.GlobalSettings.Hearing.BaseSoundRange_Healing;
                }
                BotManagerComponent.Instance?.BotHearing?.PlayAISound(__instance.ProfileId, soundType, __instance.Position, range, 1f);
                Helpers.SetItemEquiped(__instance, meds);
            }
        }

        public class SetInHands_QuickUse_Patch1 : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
#if SPT5
                System.Type[] Params = [typeof(Item), typeof(Callback<IQuickUseItem>), typeof(bool)];
                return AccessTools.Method(typeof(Player), nameof(Player.Proceed), Params);
            }

            [PatchPrefix]
            public static void PatchPrefix(Item item, Player __instance)
            {
                Helpers.SetItemEquiped(__instance, item);
            }
#else
                System.Type[] Params = [typeof(Item), typeof(Callback<IQuickUseItem>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHandsForQuickUse), Params);
            }

            [PatchPrefix]
            public static void PatchPrefix(Item quickUseItem, Player __instance)
            {
                Helpers.SetItemEquiped(__instance, quickUseItem);
            }
#endif
        }

        public class SetInHands_QuickUse_Patch2 : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
#if SPT5
                System.Type[] Params = [typeof(ThrowWeap), typeof(Callback<IQuickGrenadeThrowController>), typeof(bool)];
                return AccessTools.Method(typeof(Player), nameof(Player.Proceed), Params);
#else
                System.Type[] Params = [typeof(ThrowWeap), typeof(Callback<IQuickGrenadeThrowController>)];
                return AccessTools.Method(typeof(Player), nameof(Player.SetInHandsForQuickUse), Params);
#endif
            }

            [PatchPrefix]
            public static void PatchPrefix(ThrowWeap throwWeap, Player __instance)
            {
                Helpers.SetItemEquiped(__instance, throwWeap);
            }
        }
    }

    /// <summary>
    /// This function is called when a bot is activated, we are patching SAIN bots to remove any global painkiller effects or health regen.
    /// </summary>
    public class BotOwnerActivatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
#if SPT5
            // EFT 1.3.5: 4.1 method_11 (boss painkiller / metabolism / regeneration effects) = ApplyEffects()
            return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.ApplyEffects));
#else
            return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.method_11));
#endif
        }

        [PatchPrefix]
        public static bool PatchPrefix(BotOwner __instance)
        {
            if (SAINEnableClass.IsSAINDisabledForBot(__instance))
            {
                return true;
            }
            // ORIGINAL METHOD:
            //if (__instance.Settings.FileSettings.Boss.EFFECT_PAINKILLER)
            //{
            //	__instance.GetPlayer.ActiveHealthController.DoPainKiller();
            //}
            //if (__instance.Settings.FileSettings.Boss.DISABLE_METABOLISM)
            //{
            //	__instance.GetPlayer.HealthController.DisableMetabolism();
            //}
            //if (__instance.Settings.FileSettings.Boss.EFFECT_REGENERATION_PER_MIN > 0f)
            //{
            //	__instance.GetPlayer.ActiveHealthController.DoScavRegeneration(__instance.Settings.FileSettings.Boss.EFFECT_REGENERATION_PER_MIN);
            //}
            // END ORIGINAL METHOD
            __instance.GetPlayer.HealthController.DisableMetabolism();
            return false;
        }
    }

    public class StopRequestExecutePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(FightRequestLayer), nameof(FightRequestLayer.HaveRequests));
        }

        [PatchPrefix]
        public static bool Patch(FightRequestLayer __instance, ref bool __result)
        {
            var request = __instance._owner.BotRequestController.CurRequest;
            if (request == null)
            {
                __result = false;
                return false;
            }
            if (
                request.Requester != null
                && request.Requester.IsAI
                && SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var sain)
                && sain.SAINLayersActive
            )
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    public class SetEnvironmentPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
#if SPT5
            // StubAIData's version is an empty function whose code is shared with thousands of others, a patch there runs for all
            // of them. The real one, used by the player and every bot, is AIData's.
            return AccessTools.Method(typeof(AIData), nameof(AIData.SetEnvironment));
        }

        [PatchPostfix]
        public static void Patch(AIData __instance, IndoorTrigger trigger)
        {
            BotManagerComponent.Instance?.PlayerEnviromentChanged(__instance?.Player?.ProfileId, trigger);
        }
#else
            return AccessTools.Method(typeof(StubAIData), nameof(StubAIData.SetEnvironment));
        }

        [PatchPostfix]
        public static void Patch(StubAIData __instance, IndoorTrigger trigger)
        {
            BotManagerComponent.Instance?.PlayerEnviromentChanged(__instance?.Player?.ProfileId, trigger);
        }
#endif
    }

    public class AddPointToSearchPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddPointToSearch));
        }

        [PatchPrefix]
        public static bool PatchPrefix(BotsGroup __instance, BotOwner owner)
        {
            if (SAINEnableClass.IsBotInCombat(owner))
            {
                return false;
            }

            return true;
        }
    }

    public class SetPanicPointPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotMemory), nameof(BotMemory.SetPanicPoint));
        }

        [PatchPrefix]
        public static bool PatchPrefix(BotMemory __instance)
        {
            return !SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out _);
        }
    }

    public class HaveSeenEnemyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
#if SPT5
            // HaveSeen is compiled into every caller. Its one use for a SAIN bot is EFT picking a goal enemy, so give the
            // enemy SAIN knows about when EFT finds none.
            return AccessTools.Method(typeof(BotEnemyChooser), nameof(BotEnemyChooser.FindDangerEnemy));
        }

        [PatchPostfix]
        public static void PatchPostfix(ref EnemyInfo __result, BotEnemyChooser __instance)
        {
            if (__result == null && SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var sain))
            {
                __result = sain.EnemyController.GoalEnemy?.EnemyInfo;
            }
        }
#else
            return AccessTools.PropertyGetter(typeof(EnemyInfo), nameof(EnemyInfo.HaveSeen));
        }

        [PatchPostfix]
        public static void PatchPostfix(ref bool __result, EnemyInfo __instance)
        {
            if (__result == true)
            {
                return;
            }
            if (
                SAINEnableClass.GetSAIN(__instance.Owner.ProfileId, out var sain)
                //&& sain.Info.Profile.IsPMC
                && sain.EnemyController.CheckAddEnemy(__instance.Person)?.EnemyKnown == true
            )
            {
                __result = true;
            }
        }
#endif
    }

    /// <summary>
    /// zzap (from liquidwarp/SPT-SAIN 82d121c6, MIT): a weapon draw animation can finish after death has disposed the bot's weapon
    /// manager; EFT then still runs BotWeaponSelector.OnWeaponTaken on the dead bot. Skip it then.
    /// </summary>
    public class WeaponTakenAfterDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotWeaponSelector), nameof(BotWeaponSelector.OnWeaponTaken));
        }

        [PatchPrefix]
        public static bool PatchPrefix(BotWeaponSelector __instance)
        {
            var owner = __instance._owner;
            if (owner == null || owner.IsDead)
            {
                return false;
            }
            var weaponManager = owner.WeaponManager;
            return weaponManager != null && !weaponManager._disposed;
        }
    }

    public class TurnDamnLightOffPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotWeaponSelector), nameof(BotWeaponSelector.TryChangeToSlot));
        }

        [PatchPrefix]
        public static void PatchPrefix(BotWeaponSelector __instance)
        {
            // Try to turn a gun's light off before swapping weapon.
            __instance._owner?.BotLight?.TurnOff(false, true);
        }
    }

    internal class ShallKnowEnemyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.ShallKnowEnemy));
        }

        [PatchPostfix]
        public static void PatchPostfix(EnemyInfo __instance, ref bool __result)
        {
            if (!SAINEnableClass.GetSAIN(__instance.Owner.ProfileId, out var botComponent))
            {
                return;
            }
            var enemy = botComponent.EnemyController.CheckAddEnemy(__instance.Person);
            __result = enemy?.EnemyKnown == true;
        }
    }

    internal class ShallKnowEnemyLatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.ShallKnowEnemyLate));
        }

        [PatchPostfix]
        public static void PatchPostfix(EnemyInfo __instance, ref bool __result)
        {
            if (!SAINEnableClass.GetSAIN(__instance.Owner.ProfileId, out var botComponent))
            {
                return;
            }
            var enemy = botComponent.EnemyController.CheckAddEnemy(__instance.Person);
            __result = enemy?.EnemyKnown == true;
        }
    }

    public class GrenadeThrownActionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotsController), nameof(BotsController.OnGrenadeThrow));
        }

        [PatchPrefix]
        public static bool PatchPrefix(BotsController __instance, Grenade grenade, Vector3 position, Vector3 force, float mass)
        {
            Vector3 danger = Vector.DangerPoint(position, force, mass);
            foreach (BotOwner bot in __instance.Bots.BotOwners)
            {
                if (!SAINEnableClass.GetSAIN(bot.ProfileId, out _))
                {
                    bot.BewareGrenade.AddGrenadeDanger(danger, grenade);
                }
            }
            return false;
        }
    }

    public class GrenadeExplosionActionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotsController), nameof(BotsController.OnGrenadeExplosive));
        }

        [PatchPrefix]
        public static bool PatchPrefix()
        {
            return false;
        }
    }

    /// <summary>
    /// This function is called when a voice line or gesture is activated.
    /// We dont want bot voicelines or gestures triggering behavior here in other ai.
    /// </summary>
    public class BlockVoiceRequestsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotReceiver), nameof(BotReceiver.CanApply));
        }

        [PatchPrefix]
        public static bool Patch(BotReceiver __instance, IPlayer player)
        {
            if (!SAINEnableClass.IsBotInCombat(__instance._owner))
            {
                return true;
            }

            if (player?.IsAI == true)
            {
                return false;
            }

            return true;
        }
    }

    public class BlockGrenadeThrowRequestsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotRequestController), nameof(BotRequestController.TryActivateThrowGrenadeRequestToPlace));
        }

        [PatchPrefix]
        public static bool Patch(BotRequestController __instance, Player targetToThrow, ref bool __result)
        {
            if (!SAINEnableClass.IsBotInCombat(__instance._owner))
            {
                return true;
            }

            __result = false;
            return false;
        }
    }

    public class BlockRequestPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AIDataRequestController), nameof(AIDataRequestController.TryAdd));
        }

        [PatchPrefix]
        public static bool Patch(BotRequest request, AIDataRequestController __instance, ref bool __result)
        {
#if SPT5
            if (!SAINEnableClass.IsBotInCombat(__instance._aiData?.Player))
#else
            if (!SAINEnableClass.IsBotInCombat(__instance._aiData?._player))
#endif
            {
                return true;
            }

            if (request.Requester?.IsAI == true)
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
