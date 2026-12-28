using SAIN.Helpers;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Preset.Shared.Enums;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Hearing;

//Todo: Test all patches in this file and seperate them out under .BotHearing
//Testing should be done on Headless fika to make sure that they are fika compatible.

public class GrenadeCollisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Grenade), nameof(Grenade.OnCollisionHandler));
    }

    [PatchPostfix]
#if SPT5
    public static void Patch(Grenade __instance)
    {
        SoundBank ____collisionSoundBank = __instance._collisionSoundBank; // no ____field injection under IL2CPP
#else
    public static void Patch(Grenade __instance, SoundBank ____collisionSoundBank)
    {
#endif
        ____collisionSoundBank.Rolloff = _defaultRolloff * ROLLOFF_MULTI;
        //Logger.LogDebug($"Rolloff {_defaultRolloff} after {___soundBank_0.Rolloff}");
        BotManagerComponent.Instance?.GrenadeController.GrenadeCollided(__instance, 35);
    }

    private static float _defaultRolloff = 40;
    private const float ROLLOFF_MULTI = 1.5f;
}

public class GrenadeCollisionPatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // Throwable's own body is compiled into Grenade.OnCollisionHandler, so a patch on it never runs
        return AccessTools.Method(typeof(Grenade), nameof(Grenade.OnCollisionHandler));
#else
        return AccessTools.Method(typeof(Throwable), nameof(Throwable.OnCollisionHandler));
#endif
    }

    [PatchPostfix]
#if SPT5
    public static void Patch(Throwable __instance)
    {
        __instance.IgnoreCollisionTrackingTimer = Time.time + 0.35f;
    }
#else
    public static void Patch(ref float ___IgnoreCollisionTrackingTimer, Throwable __instance)
    {
        ___IgnoreCollisionTrackingTimer = Time.time + 0.35f;
    }
#endif
}

public class TryPlayShootSoundPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(AIData), nameof(AIData.TryPlayShootSound));
    }

    [PatchPrefix]
    public static bool PatchPrefix(AIData __instance)
    {
        __instance.UseFlare = true;
        return false;
    }
}

public class OnWeaponModifiedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.WeaponModified));
    }

    [PatchPrefix]
#if SPT5
    public static void PatchPrefix(Player.FirearmController __instance)
    {
        Player ____player = __instance._player; // no ____field injection under IL2CPP
#else
    public static void PatchPrefix(Player.FirearmController __instance, Player ____player)
    {
#endif
        if (GameWorldComponent.TryGetPlayerComponent(____player, out PlayerComponent PlayerComponent))
        {
            PlayerComponent.Equipment.WeaponModified(__instance.Weapon);
        }
    }
}

public class SoundClipNameCheckerPatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BaseSoundPlayer), nameof(BaseSoundPlayer.SoundAtPointEventHandler));
    }

    [PatchPrefix]
    public static void PatchPrefix(string soundName, BaseSoundPlayer __instance)
    {
        if (soundName == FUSE)
        {
            BaseSoundPlayer.SoundElement soundElement = __instance.AdditionalSounds.Find(
                (BaseSoundPlayer.SoundElement elem) => elem.EventName == FUSE || elem.EventName == "Snd" + FUSE
            );
            if (soundElement != null)
            {
                soundElement.RollOff = 60;
                soundElement.Volume = 1;
            }
        }
    }

    private const string FUSE = "SndFuse";
}

/// <summary>
/// Replacement for <c>ToggleSoundPatch</c> targeting <c>Player.PlayToggleSound</c>
/// </summary>
public class TogglableSetPatch : ModulePatch
{
#if SPT5
    private static readonly System.Func<Player, Vector3> _speechLocalPosition = player => player.SpeechLocalPosition;
#else
    private static readonly AccessTools.FieldRef<Player, Vector3> _speechLocalPosition = AccessTools.FieldRefAccess<Player, Vector3>(
        "SpeechLocalPosition"
    );
#endif

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(TogglableComponent), nameof(TogglableComponent.Set));
    }

    [PatchPrefix]
    public static void PatchPrefix(TogglableComponent __instance, bool value, bool simulate, bool silent)
    {
        // Only the sound for the bots is skipped below. An error in here would also stop the game's own switch, so everything
        // this reads is checked first (night vision did not turn on in the hideout, reported 2026-12-28).
        if (simulate || silent || __instance.On == value)
        {
            return;
        }

        var hearing = BotManagerComponent.Instance?.BotHearing;
        if (hearing == null || HideoutWorld.Is(Singleton<EFT.GameWorld>.Instance))
        {
            return;
        }

        if (!Il2.Is<Player.PlayerInventoryController>(__instance.Item?.Owner, out var inventoryController))
        {
            return;
        }

        Player player = inventoryController.Player;
        if (player == null)
        {
            return;
        }

        const float baseRange = 10f;
        hearing.PlayAISound(player.ProfileId, SAINSoundType.GearSound, player.Position + _speechLocalPosition(player), baseRange, 1f);
    }
}

public class SpawnInHandsSoundPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.SpawnInHands));
    }

    [PatchPostfix]
    public static void PatchPostfix(Player __instance, Item item)
    {
        //AudioClip itemClip = Singleton<GUISounds>.Instance.GetItemClip(item.ItemSound, EInventorySoundType.pickup);
        //if (itemClip != null) {
        //    SAINBotController.Instance?.BotHearing.PlayAISound(__instance.ProfileId, SAINSoundType.GearSound, __instance.Position, 30f, 1f);
        //}
    }
}
