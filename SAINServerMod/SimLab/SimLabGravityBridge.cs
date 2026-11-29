using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace SAINServerMod.SimLab;

/// <summary>
/// zzap (2026-11-30): Gravity (spawn mod) during sim raids. Gravity's server keeps, per map, the settings its game plugin fetches
/// for the raid (<c>GravityRuntime.Instance.LastClientSettings</c>); with no entry the plugin is told "unmanaged raid" and leaves
/// every spawn to the game. Its client otherwise takes the sim's pmcUSEC/pmcBEAR boss waves as its own squads and trims their
/// escorts to its PMC cap, which its own planned start squads (removed by the sim with the other waves) kept full: 2026-11-29
/// Customs, 2 squads called, 1 bot each, 12 waiting for 20 min. Gravity builds its entry before the sim's postfix runs, so
/// removing it here is enough. Gravity's code, settings and normal raids are untouched; found by name at runtime.
/// </summary>
public static class SimLabGravityBridge
{
    public const string RUNTIME = "Gravity.Core.GravityRuntime";

    private static PropertyInfo? _instance;
    private static PropertyInfo? _settings;
    private static bool _looked;

    private static void Look()
    {
        if (_looked)
        {
            return;
        }
        _looked = true;
        var type = AccessTools.TypeByName(RUNTIME);
        if (type == null)
        {
            return;
        }
        _instance = AccessTools.Property(type, "Instance");
        _settings = AccessTools.Property(type, "LastClientSettings");
        if (_instance == null || _settings == null || !typeof(IDictionary).IsAssignableFrom(_settings.PropertyType))
        {
            _instance = null;
            _settings = null;
        }
    }

    /// <summary>Gravity's plugin gets an unmanaged raid for this map. False when Gravity isn't installed or changed shape.</summary>
    public static bool TurnOffForRaid(string map)
    {
        Look();
        if (_instance == null || _settings == null || string.IsNullOrEmpty(map))
        {
            return false;
        }
        var runtime = _instance.GetValue(null);
        if (runtime == null || _settings.GetValue(runtime) is not IDictionary settings)
        {
            return false;
        }
        string key = map.ToLowerInvariant();
        bool had = settings.Contains(key);
        settings.Remove(key);
        return had;
    }
}
