using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.WeaponFunction;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Vision;

public class UpdateLightEnablePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotLight), nameof(BotLight.UpdateLightEnable));
    }

    [PatchPrefix]
    public static bool PatchPrefix(float curLightDist, ref float __result, BotLight __instance)
    {
        // No SAIN in this world (the hideout): the bot keeps the game's own way
        var timeVision = BotManagerComponent.Instance?.TimeVision;
        if (timeVision == null || BotTacticalDevices.LeftToGame(__instance))
        {
            return true;
        }

        __result = curLightDist;
        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var flashedBot) && flashedBot.Flashed.IsFlashed)
        {
            return false;
        }
        if (!__instance._owner)
        {
            return false;
        }
        __instance._curLightDist = curLightDist;

        float timeModifier = timeVision.TimeVisionDistanceModifier;
        var lookSettings = GlobalSettingsClass.Instance.Look.Light;
        float turnOnRatio = lookSettings.LightOnRatio;
        float turnOffRatio = lookSettings.LightOffRatio;

        // zzap 2026-10-20: every device on the gun, not only EFT's first one (BotLightController.Devices)
        BotLightController devices = BotTacticalDevices.Of(__instance);
        bool isOn = devices != null ? devices.AnyDeviceOn : __instance.IsEnable;
        bool allOn = devices != null ? devices.AllDevicesOn : isOn;
        bool wantOn = !allOn && timeModifier <= turnOnRatio && __instance._owner.Memory.IsPeace;
        bool wantOff = isOn && timeModifier >= turnOffRatio;
        __instance._canUseNow = timeModifier < turnOffRatio;

        if (wantOn)
        {
            try
            {
                __instance.TurnOn(true);
            }
            catch { }
        }
        if (wantOff)
        {
            try
            {
                __instance.TurnOff(true, true);
            }
            catch { }
#if DEBUG
            try
            {
                __instance.TurnOff(true, true);
            }
            catch (Exception e)
            {
                if (SAINPlugin.DebugMode)
                {
                    Logger.LogError(e);
                }
            }
#endif

            if (__instance.IsEnable)
            {
                var gameworld = GameWorldComponent.Instance;
                if (gameworld == null)
                {
#if DEBUG
                    Logger.LogError($"GameWorldComponent is null, cannot check if bot has flashlight on!");
#endif
                    return false;
                }
                PlayerComponent playerComponent = gameworld.PlayerTracker.GetPlayerComponent(__instance._owner.ProfileId);
                if (playerComponent == null)
                {
#if DEBUG
                    Logger.LogError($"Player Component is null, cannot check if bot has flashlight on!");
#endif
                    return false;
                }
                if (playerComponent.Flashlight.WhiteLight || (__instance._owner.NightVision.UsingNow && playerComponent.Flashlight.IRLight))
                {
                    float min = __instance._owner.Settings.FileSettings.Look.VISIBLE_DISNACE_WITH_LIGHT;
                    __result = Mathf.Clamp(curLightDist, min, float.MaxValue);
                }
            }
        }
        return false;
    }
}

public class UpdateLightEnablePatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotLight), nameof(BotLight.LeaveDarkPlace));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotLight __instance)
    {
        // No SAIN in this world (the hideout): the bot keeps the game's own way
        var timeVision = BotManagerComponent.Instance?.TimeVision;
        if (timeVision == null || BotTacticalDevices.LeftToGame(__instance))
        {
            return true;
        }

        BotLightController devices = BotTacticalDevices.Of(__instance);
        if (devices != null ? !devices.AnyDeviceOn : !__instance.IsEnable)
        {
            return false;
        }
        float timeModifier = timeVision.TimeVisionDistanceModifier;
        float turnOffRatio = GlobalSettingsClass.Instance.Look.Light.LightOffRatio;
        bool wantOff = timeModifier >= turnOffRatio;
        if (wantOff)
        {
            __instance.TurnOff(true, true);
        }
        return false;
    }
}

public class ToggleNightVisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotNightVisionData), nameof(BotNightVisionData.CheckWhatIWant));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotNightVisionData __instance)
    {
        // No SAIN in this world (the hideout): the bot keeps the game's own way
        var timeVision = BotManagerComponent.Instance?.TimeVision;
        if (timeVision == null)
        {
            return true;
        }

        if (SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var flashedBot) && flashedBot.Flashed.IsFlashed)
        {
            return false;
        }

        float timeModifier = timeVision.TimeVisionDistanceModifier;
        var lookSettings = GlobalSettingsClass.Instance.Look.Light;
        float turnOnRatio = lookSettings.NightVisionOnRatio;
        float turnOffRatio = lookSettings.NightVisionOffRatio;

        if (__instance._nightVisionAtPocket)
        {
            if (timeModifier < turnOnRatio)
            {
                __instance.MoveToHeadAndToggleOn();
                return false;
            }
        }
        else
        {
            if (timeModifier < turnOnRatio)
            {
                __instance.ToggleOnIfNeed();
            }
            if (timeModifier >= turnOffRatio)
            {
                __instance.MoveToHeadPocket();
            }
        }
        return false;
    }
}

/// <summary>
/// Disable the ai task registration of SAIN bots for vision updates.
/// </summary>
public class DisableLookUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // LookSensor.Activate is compiled into BotOwner.Activate, so the registration can only be taken back right after it.
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Activate));
    }

    [PatchPostfix]
    public static void Patch(BotOwner __instance)
    {
        if (SAINEnableClass.IsBotExcluded(__instance))
        {
            return;
        }

        LookSensor look = __instance.LookSensor;
        look?._taskManager?.UnregisterRegularTask(look.Cast<IAITaskUpdatable>());
    }
#else
        return AccessTools.Method(typeof(LookSensor), nameof(LookSensor.Activate));
    }

    [PatchPrefix]
    public static bool Patch(LookSensor __instance)
    {
        if (SAINEnableClass.IsBotExcluded(__instance._botOwner))
        {
            return true;
        }

        __instance.CalcVisibleDistance();
        return false;
    }
#endif
}

public class GlobalLookSettingsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // The settings' Update is compiled into the reader that calls it.
        return AccessTools.Method(typeof(BotSettingsComponents), nameof(BotSettingsComponents.Create));
    }

    [PatchPostfix]
    public static void Patch(BotSettingsComponents __result)
    {
        BotGlobalLookData __instance = __result?.Look;
        if (__instance == null)
        {
            return;
        }
#else
        return AccessTools.Method(typeof(BotGlobalLookData), nameof(BotGlobalLookData.Update));
    }

    [PatchPostfix]
    public static void Patch(BotGlobalLookData __instance)
    {
#endif
        __instance.CHECK_HEAD_ANY_DIST = true;
        __instance.MIDDLE_DIST_CAN_SHOOT_HEAD = true;
        __instance.SHOOT_FROM_EYES = false;
    }
}

#if SPT5
// The other overload has the check above compiled into it.
public class NoAIESPEnemyInfoPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.IsEnemyLookingAtMe), [typeof(EnemyInfo)]);
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotOwner __instance, ref bool __result) => NoAIESPPatch.PatchPrefix(__instance, ref __result);
}

#endif
public class NoAIESPPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(BotOwner).GetMethod(
            nameof(BotOwner.IsEnemyLookingAtMe),
            BindingFlags.Instance | BindingFlags.Public,
            null,
            [typeof(IPlayer)],
            null
        );
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotOwner __instance, ref bool __result)
    {
        // zzap: bots SAIN never runs (Zryachiy and guards, BTR, marksman, infected) keep EFT's own check - they are meant
        // to play exactly as vanilla (user 2026-10-11, Lighthouse island).
        var role = __instance?.Profile?.Info?.Settings?.Role;
        if (role != null && SAIN.Components.BotController.BotSpawnController.IsExcluded(role.Value))
        {
            return true;
        }
        __result = false;
        return false;
    }
}

public class BotLightTurnOnPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotLight), nameof(BotLight.TurnOn));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotLight __instance, bool anyTime)
    {
        if (BotTacticalDevices.LeftToGame(__instance))
        {
            return true;
        }
        if (__instance._isInDarkPlace && !SAINPlugin.LoadedPreset.GlobalSettings.General.Flashlight.AllowLightOnForDarkBuildings)
        {
            __instance._isInDarkPlace = false;
        }
        if (__instance._isInDarkPlace || __instance._owner.Memory.GoalEnemy != null)
        {
            return BotTacticalDevices.TurnOn(__instance, anyTime);
        }
        if (!ShallTurnLightOff(__instance._owner.Profile.Info.Settings.Role))
        {
            return BotTacticalDevices.TurnOn(__instance, anyTime);
        }
        __instance._owner.BotLight.TurnOff(false, true);
        return false;
    }

    private static bool ShallTurnLightOff(WildSpawnType wildSpawnType)
    {
        FlashlightSettings settings = SAINPlugin.LoadedPreset.GlobalSettings.General.Flashlight;
        if (EnumValues.WildSpawn.IsScav(wildSpawnType))
        {
            return settings.TurnLightOffNoEnemySCAV;
        }
        if (wildSpawnType.IsPmcBot())
        {
            return settings.TurnLightOffNoEnemyPMC;
        }
        if (EnumValues.WildSpawn.IsGoons(wildSpawnType))
        {
            return settings.TurnLightOffNoEnemyGOONS;
        }
        if (wildSpawnType.IsBoss())
        {
            return settings.TurnLightOffNoEnemyBOSS;
        }
        if (wildSpawnType.IsFollower())
        {
            return settings.TurnLightOffNoEnemyFOLLOWER;
        }
        return settings.TurnLightOffNoEnemyRAIDERROGUE;
    }
}

/// <summary>
/// zzap (user 2026-10-20: "lasers, lights, anything on the rail - all off / all on together"): EFT's BotLight.TurnOff switches
/// only the first LightComponent on the gun. Same conditions as EFT's (not in a dark place, enemy not in sight unless told to
/// ignore that, 3 s between toggles unless anyTime), but every device goes off.
/// </summary>
public class BotLightTurnOffPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotLight), nameof(BotLight.TurnOff));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotLight __instance, bool dependceOnEnemy, bool anyTime)
    {
        BotLightController devices = BotTacticalDevices.Of(__instance);
        if (devices == null)
        {
            return true;
        }
        var goal = __instance._owner.Memory.GoalEnemy;
        if (!__instance._isInDarkPlace && (goal == null || !goal.IsVisible || !dependceOnEnemy) && devices.AnyDeviceOn
            && (__instance._nextCanToggleTime < Time.time || anyTime))
        {
            __instance._nextCanToggleTime = Time.time + BotLight.DELAY;
            devices.SetAllDevices(false);
        }
        return false;
    }
}

/// <summary>EFT BotLight -> the SAIN bot's light controller (every device on the gun). Null for a bot SAIN doesn't run.</summary>
internal static class BotTacticalDevices
{
    /// <summary>
    /// SeasonBackport's boss, guard and phantom: a fifth of them keep their light on for good, and the mod does that
    /// inside the same three game functions. SAIN's day/night rule on top of it would undo that.
    /// </summary>
    public static bool LeftToGame(BotLight light)
    {
        var role = light?._owner?.Profile?.Info?.Settings?.Role;
        return role.HasValue && (ESainWildSpawnType)(int)role.Value is ESainWildSpawnType.bossPovadyr
            or ESainWildSpawnType.followerPovadyr or ESainWildSpawnType.followerPovadyrPhantom;
    }

    public static BotLightController Of(BotLight light)
    {
        var owner = light?._owner;
        if (owner == null || !SAINEnableClass.GetSAIN(owner.ProfileId, out BotComponent bot) || bot?.BotLight == null)
        {
            return null;
        }
        return bot.BotLight;
    }

    /// <summary>EFT's TurnOn conditions with every device: returns the prefix result (true = run EFT's own, for non-SAIN bots).</summary>
    public static bool TurnOn(BotLight light, bool anyTime)
    {
        BotLightController devices = Of(light);
        if (devices == null)
        {
            return true;
        }
        if (light.CanUseBySettings && (anyTime || light._canUseNow) && !devices.AllDevicesOn && (light._nextCanToggleTime < Time.time || anyTime))
        {
            light._nextCanToggleTime = Time.time + BotLight.DELAY;
            devices.SetAllDevices(true);
        }
        return false;
    }
}

public class FlashbangDurationPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotFlashGrenade), nameof(BotFlashGrenade.AddBlindEffect));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotFlashGrenade __instance, float time, Vector3 position)
    {
        if (!SAINEnableClass.GetSAIN(__instance._owner.ProfileId, out var bot) || bot.Flashed == null)
        {
            return true;
        }

        bot.Flashed.ApplyFlash(time, position);
        return false;
    }
}

public class VisionSpeedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetVisibilityChangeSpeedK));
    }

    [PatchPostfix]
    public static void PatchPostfix(ref float __result, EnemyInfo __instance)
    {
        if (SAINEnableClass.GetSAIN(__instance.Owner.ProfileId, out var sain))
        {
            Enemy enemy = sain.EnemyController.GetEnemy(__instance.ProfileId, false);
            enemy ??= sain.EnemyController.CheckAddEnemy(__instance.Person);
            if (enemy != null)
            {
                float sainMod = EnemyGainSightClass.GetGainSightModifier(enemy);
                __result /= sainMod;
                enemy.Vision.LastGainSightResult = __result;
            }
        }
    }
}

public class WeatherVisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetWeatherK));
    }

    [PatchPrefix]
    public static bool PatchPrefix(EnemyInfo __instance, ref float __result)
    {
        if (SAINEnableClass.IsBotExcluded(__instance.Owner))
        {
            return true;
        }

        __result = 1f;
        return false;
    }
}

public class IsPointInVisibleSectorCallerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EnemyPartVision), nameof(EnemyPartVision.CheckLineOfSight));
    }

    [PatchPrefix]
    public static bool PatchPrefix(EnemyPartVision __instance, BotOwner owner, EnemyPart part)
    {
        if (SAINEnableClass.GetSAIN(owner.ProfileId, out var sain))
        {
            Enemy enemy = sain.EnemyController.GetEnemy(part.EnemyPlayer.ProfileId, false);
            if (enemy != null)
            {
                if (enemy.Vision.Angles.CanBeSeen && enemy.Vision.EnemyParts.CanBeSeen)
                {
                    // Allow original method to run, which ends up checking LookSensor.IsPointInVisibleSector next
                    return true;
                }
                else
                {
                    // Exit method early, set BotToTargetHit and HasLineOfSight back to default
                    __instance.BotToTargetHit = default;
                    __instance.HasLineOfSight = false;
                    return false;
                }
            }
        }

        // Run original method if SAIN is not enabled
        return true;
    }
}

public class IsPointInVisibleSectorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(LookSensor), nameof(LookSensor.IsPointInVisibleSector));
    }

    [PatchPrefix]
    public static bool PatchPrefix(LookSensor __instance, ref bool __result)
    {
        // We already executed this check in the patch above, just need to patch this method to complete early.
        if (SAINEnableClass.GetSAIN(__instance._botOwner.ProfileId, out var _))
        {
            __result = true;
            return false;
        }

        // Run original method if SAIN is not enabled
        return true;
    }
}

#if !SPT5
// SPT5: compiled into EnemyInfo.CheckLookEnemy - SAINBotLookClass adds the distance around that call instead.
public class VisionDistancePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetAdditionalSensorDistance));
    }

    [PatchPostfix]
    public static void PatchPrefix(ref float __result, EnemyInfo __instance)
    {
        if (SAINEnableClass.GetSAIN(__instance.Owner.ProfileId, out var sain))
        {
            Enemy enemy = sain.EnemyController.GetEnemy(__instance.ProfileId, false);
            if (enemy != null)
            {
                __result += enemy.Vision._visionDistance.Value;
            }
        }
    }
}
#endif

public class CheckFlashlightPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.SetLightsState));
    }

    [PatchPostfix]
#if SPT5
    public static void PatchPostfix(Player.FirearmController __instance)
    {
        Player ____player = __instance._player; // no ____field injection under IL2CPP
#else
    public static void PatchPostfix(Player ____player)
    {
#endif
        PlayerComponent playerComponent = GameWorldComponent.Instance?.PlayerTracker.GetPlayerComponent(____player?.ProfileId);
        if (playerComponent != null)
        {
            BotManagerComponent.Instance?.BotHearing?.PlayAISound(
                playerComponent,
                SAINSoundType.GearSound,
                playerComponent.Player.WeaponRoot.position,
                35f,
                1f,
                true
            );
            var flashLight = playerComponent.Flashlight;
            flashLight.CheckDevice();

            if (!flashLight.WhiteLight && !flashLight.Laser)
            {
                Il2.As<AIData>(____player.AIData).UsingLight = false;
            }
        }
    }
}
