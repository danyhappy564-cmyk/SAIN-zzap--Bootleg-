using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.Bots;
using EFT.Game.Spawning;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace SAIN.SimLab;

/// <summary>
/// zzap SimLab (12-04, #121): load the sim squads' gear and voice bundles in the loading screen, not after the raid started.
/// SimLab calls its squads once the raid runs, so each PMC's bundles were loaded mid-raid: EasyAssets loads one bundle at a time
/// under a single lock, and an English PMC voice alone is 80+ bundles. On Factory the first squads sat 3-5 min in the game's
/// "loading" count (BotCreatorClient.BotsLoading / BundlesLoading, read in game), which also filled SimLab's alive-bot cap.
/// Same idea as Gravity's StartupPmcPatch (wait for the start squads' bodies in the loading stage): after the game's own bot setup
/// (LocalGame.vmethod_1, which already fetched the profiles of every boss wave incl. SimLab's reserve squads) load the bundles of
/// those PMC profiles, at most <see cref="SimLabBundleWarmup.MaxSeconds"/>. Only while the sim runs (armed and not paused);
/// nothing is spawned, capped or changed - the squads later take the same profiles and find their bundles loaded.
/// </summary>
#if SPT5
// SPT 5.0 (EFT 1.3.5): not ported. LoadBundlesAndCreatePools now takes a native ICollection + yield delegate and returns an
// Il2CppSystem Task (no managed await wrap of __result), and the profile cache is read by reflection on interop fields (always
// null there). Sim squads load their bundles on spawn, as in 4.1 before #121.
[IgnoreAutoPatch]
#endif
public class SimLabBundleWarmupPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(LocalGame), "vmethod_1", new[] { typeof(BotControllerSettings), typeof(ISpawnSystem) });
    }

    [PatchPostfix]
    public static void PatchPostfix(LocalGame __instance, BotControllerSettings controllerSettings, ref Task __result)
    {
#if !SPT5
        if (__result == null || !controllerSettings.IsEnabled || !SimLabBundleWarmup.Wanted())
        {
            return;
        }
        __result = SimLabBundleWarmup.After(__result, __instance);
#endif
    }
}

public static class SimLabBundleWarmup
{
    public const float MaxSeconds = 180f;

    /// <summary>One line for the run journal: what the last warm-up did (null when it did not run).</summary>
    public static string LastNote;

    public static bool Wanted()
    {
        var plan = SimLab.Plan;
        return SimLab.Active && plan != null && plan.Armed && !plan.Paused;
    }

#if !SPT5
    public static async Task After(Task native, LocalGame game)
    {
        await native; // the game's own setup: its failure or cancel goes through unchanged
        LastNote = null;
        try
        {
            await Warm(game);
        }
        catch (Exception ex)
        {
            LastNote = $"bundle warm-up failed: {ex.Message}";
            Logger.LogWarning($"[SimLab] {LastNote}");
        }
    }

    private static async Task Warm(LocalGame game)
    {
        var watch = Stopwatch.StartNew();
        List<Profile> profiles = PmcProfiles(game);
        if (profiles == null)
        {
            LastNote = "bundle warm-up skipped: the game's bot profile cache was not found";
            Logger.LogWarning($"[SimLab] {LastNote}");
            return;
        }
        var keys = new Dictionary<string, ResourceKey>();
        foreach (Profile profile in profiles)
        {
            foreach (ResourceKey key in profile.GetAllPrefabPaths(false))
            {
                if (key != null && !string.IsNullOrEmpty(key.path) && !keys.ContainsKey(key.path))
                {
                    keys.Add(key.path, key);
                }
            }
        }
        if (keys.Count == 0)
        {
            LastNote = $"bundle warm-up: {profiles.Count} PMC profiles, nothing to load";
            Logger.LogWarning($"[SimLab] {LastNote}");
            return;
        }
        Task load = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid,
            ObjectsFactory.AssemblyType.Local, keys.Values.ToArray(), JobYieldPriority.General, null, ObjectsFactory.DefaultCancellationToken);
        Task first = await Task.WhenAny(load, Task.Delay(TimeSpan.FromSeconds(MaxSeconds)));
        if (first == load)
        {
            await load; // surface a failure
            LastNote = $"bundle warm-up: {profiles.Count} PMC profiles, {keys.Count} bundles loaded in the loading screen ({watch.Elapsed.TotalSeconds:0}s)";
        }
        else
        {
            LastNote = $"bundle warm-up: {profiles.Count} PMC profiles, {keys.Count} bundles still loading after {MaxSeconds:0}s - raid starts anyway";
        }
        Logger.LogWarning($"[SimLab] {LastNote}");
    }

    /// <summary>
    /// The PMC profiles the game fetched for this raid (BotProfileClient._simpleProfiles, filled by TryLoadBotsProfilesOnStart for
    /// every boss wave, which includes SimLab's reserve squads). A copy: the game takes profiles out of the list as bots spawn.
    /// </summary>
    private static List<Profile> PmcProfiles(LocalGame game)
    {
        BotSpawner spawner = (game as IBotGame)?.BotsController?.BotSpawner;
        object creator = spawner == null ? null : AccessTools.Field(spawner.GetType(), "_botCreator")?.GetValue(spawner);
        object profileCreator = creator == null ? null : AccessTools.Field(creator.GetType(), "_creatorProfile")?.GetValue(creator);
        var cache = profileCreator == null ? null : AccessTools.Field(profileCreator.GetType(), "_simpleProfiles")?.GetValue(profileCreator) as List<Profile>;
        if (cache == null)
        {
            return null;
        }
        return cache.Where(p => p?.Info?.Settings != null
            && (p.Info.Settings.Role == WildSpawnType.pmcUSEC || p.Info.Settings.Role == WildSpawnType.pmcBEAR)).ToList();
    }
#endif
}
