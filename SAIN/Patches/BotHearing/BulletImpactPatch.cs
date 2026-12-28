using System.Reflection;
using EFT.Ballistics;
using HarmonyLib;
using SAIN.Components;
using SPT.Reflection.Patching;
#if SPT5
using Il2CppSystems.Effects; // SPT 5.0: interop이 System* 게임 네임스페이스에 Il2Cpp를 붙임
#else
using Systems.Effects;
#endif

namespace SAIN.Patches.BotHearing;

/// <summary>
/// This patch allows bots to hear if a bullet has impacted nearby
/// </summary>
public class BulletImpactPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EffectsCommutator), nameof(EffectsCommutator.PlayHitEffect));
    }

    [PatchPostfix]
    public static void PatchPostfix(Shot info)
    {
        if (BotManagerComponent.Instance != null)
        {
            BotManagerComponent.Instance?.BotHearing?.BulletImpacted(info);
        }
    }
}
