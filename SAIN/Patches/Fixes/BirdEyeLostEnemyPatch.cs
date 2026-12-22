using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Generic;

/// <summary>
/// zzap (2026-12-22, sim factory, 17 NullReferenceExceptions in BirdEyeHoldLayer.OnGoalEnemyChanged): Birdeye's hold layer
/// remembers his last enemy to watch that player's inventory. When that enemy is dead, EFT looks him up among the living, gets
/// nothing and throws - and because the remembered enemy is never replaced, it throws again on every goal change, which stops
/// his look sensor half way each time. Forget an enemy who is gone before EFT looks him up.
/// </summary>
public class BirdEyeLostEnemyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BirdEyeHoldLayer), nameof(BirdEyeHoldLayer.OnGoalEnemyChanged));
    }

    [PatchPrefix]
    public static bool Prefix(BirdEyeHoldLayer __instance)
    {
        if (__instance._lastEnemy != null && !IsAlive(__instance._lastEnemy))
        {
            __instance._lastEnemy = null;
            TacticDiagnostics.Count("fix.birdEyeLostEnemy");
        }
        EnemyInfo goal = __instance._owner?.Memory?.GoalEnemy;
        return goal == null || IsAlive(goal);
    }

    private static bool IsAlive(EnemyInfo enemy)
    {
        string id = enemy.Person?.ProfileId;
        return !string.IsNullOrEmpty(id) && Singleton<EFT.GameWorld>.Instance?.GetAlivePlayerByProfileID(id) != null;
    }
}
