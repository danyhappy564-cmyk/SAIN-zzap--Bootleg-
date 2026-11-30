namespace SAINServerMod.Web.Services;

/// <summary>
/// zzap (user 2026-11-30: "lock the settings when the mod isn't installed"): client mods that some settings depend on, found on
/// this PC from the server's own folder (&lt;game&gt;/SPT_Runtime is the server, &lt;game&gt;/BepInEx/plugins the client's mods).
/// Only reads the folder - nothing of the other mod is loaded. Rechecked at most every 10 seconds.
/// </summary>
public static class ClientMods
{
    private const string AdvancedMovementDll = "AdvancedMovement.dll";
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(10);

    private static bool _advancedMovement;
    private static DateTime _checkedAt = DateTime.MinValue;

    /// <summary>Advanced Movement (slides and dives) is in the game's BepInEx/plugins folder.</summary>
    public static bool AdvancedMovementInstalled
    {
        get
        {
            if (DateTime.UtcNow - _checkedAt > RecheckAfter)
            {
                _advancedMovement = FindPlugin(AdvancedMovementDll);
                _checkedAt = DateTime.UtcNow;
            }
            return _advancedMovement;
        }
    }

    private static bool FindPlugin(string fileName)
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            try
            {
                var dir = new DirectoryInfo(start);
                for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
                {
                    string plugins = Path.Combine(dir.FullName, "BepInEx", "plugins");
                    if (!Directory.Exists(plugins))
                    {
                        continue;
                    }
                    if (File.Exists(Path.Combine(plugins, fileName)))
                    {
                        return true;
                    }
                    foreach (string sub in Directory.EnumerateDirectories(plugins))
                    {
                        if (File.Exists(Path.Combine(sub, fileName)))
                        {
                            return true;
                        }
                    }
                    return false;
                }
            }
            catch
            {
            }
        }
        return false;
    }
}
