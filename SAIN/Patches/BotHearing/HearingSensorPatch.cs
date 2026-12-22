using System.Reflection;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace SAIN.Patches.BotHearing;

/// <summary>
/// This patch is used to disable BSG's bot hearing for a bot when using SAIN
/// </summary>
public class HearingSensorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // Init is compiled into BotOwner.Activate, so the subscription can't be stopped here: SAIN takes the sensor off again
        // when it starts on a bot (BotSpawnController.OnBotActivated) and this drops what is heard before that.
        return AccessTools.Method(typeof(BotHearingSensor), nameof(BotHearingSensor.OnSoundPlayed));
#else
        return AccessTools.Method(typeof(BotHearingSensor), nameof(BotHearingSensor.Init));
#endif
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotHearingSensor __instance)
    {
        return SAINEnableClass.IsSAINDisabledForBot(__instance._botOwner);
    }
}
