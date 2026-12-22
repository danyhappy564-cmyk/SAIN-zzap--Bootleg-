using SAIN.Helpers;
using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SAIN.Components.Helpers;
using SPT.Reflection.Patching;

namespace SAIN.Patches.BotHearing;

/// <summary>
/// This patch hooks into the base sound player and passes certain events on to SAIN to use as hearing for bots
/// </summary>
public class SoundClipNameCheckerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BaseSoundPlayer), nameof(BaseSoundPlayer.SoundEventHandler));
    }

    [PatchPrefix]
#if SPT5
    public static void PatchPrefix(BaseSoundPlayer __instance, string soundName)
    {
        var ___playersBridge = __instance.playersBridge; // no ___field injection under IL2CPP
        if (___playersBridge == null)
        {
            return;
        }
#else
    public static void PatchPrefix(string soundName, BaseSoundPlayer.IObserverToPlayerBridge ___playersBridge)
    {
#endif
        if (BotManagerComponent.Instance != null)
        {
            Player player = Il2.As<Player>(___playersBridge.iPlayer);
            SAINSoundTypeHandler.AISoundFileChecker(soundName, player);
        }
    }
}
