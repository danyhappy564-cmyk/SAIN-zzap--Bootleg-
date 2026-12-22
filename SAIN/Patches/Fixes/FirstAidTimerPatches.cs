using SAIN.Helpers;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Fixes;

/// <summary>zzap Rebuild (SAIN rc2, by Archangel, MIT): remembers when a bot's current first aid started, for <see cref="StaleFirstAidTimerPatch"/>.</summary>
public class FirstAidStartPatch : ModulePatch
{
    private static readonly GameTable<BotFirstAid, StartTime> _starts = new();

    internal static float TimeSinceStart(BotFirstAid aid)
    {
        return _starts.TryGetValue(aid, out var start) ? Time.time - start.Value : float.PositiveInfinity;
    }

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotFirstAid), nameof(BotFirstAid.ApplyToSelf));
    }

    [PatchPrefix]
    public static void PatchPrefix(BotFirstAid __instance)
    {
        _starts.GetOrCreateValue(__instance).Value = Time.time;
    }

    private sealed class StartTime
    {
        public float Value;
    }
}

/// <summary>
/// zzap Rebuild (SAIN rc2, by Archangel, MIT): every first aid registers a 30 second "stop" that is never cancelled. The one of an
/// earlier use ended the current one and made the bot swap its weapon out of nowhere. Only the timer of the current use may stop it.
/// </summary>
public class StaleFirstAidTimerPatch : ModulePatch
{
    private const float GAME_TIMER = 30f;
    private const float TIMER_SLACK = 0.5f;

    private static BotFirstAid _stopping;

    /// <summary>SAIN's own stop (a fake heal at a door). rc2 lacks this, so there its own patch refuses the cancel.</summary>
    internal static void StopNow(BotFirstAid aid)
    {
        _stopping = aid;
        try
        {
            aid.StopUse();
        }
        finally
        {
            _stopping = null;
        }
    }

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotFirstAid), nameof(BotFirstAid.StopUse));
    }

    [PatchPrefix]
    public static bool PatchPrefix(BotFirstAid __instance)
    {
        if (Il2.Same(_stopping, __instance))
        {
            return true;
        }
        bool current = __instance.Using && FirstAidStartPatch.TimeSinceStart(__instance) >= GAME_TIMER - TIMER_SLACK;
        if (!current)
        {
            TacticDiagnostics.Count("medical.firstAid.staleTimer");
        }
        return current;
    }
}

/// <summary>
/// zzap Rebuild (SAIN rc2, by Archangel, MIT): the game skips limbs at or under 5 percent, which left a limb at 1 health after its
/// surgery for the rest of the raid.
/// </summary>
public class LowHealthPartHealPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.PropertyGetter(typeof(BotFirstAid), nameof(BotFirstAid.min_percent));
    }

    [PatchPostfix]
    public static void PatchPostfix(ref float __result)
    {
        __result = 0f;
    }
}
