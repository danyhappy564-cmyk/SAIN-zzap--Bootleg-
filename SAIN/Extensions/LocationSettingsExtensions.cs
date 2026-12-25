using SAIN.Components;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.GlobalSettings.Categories;

namespace SAIN.Extensions;

public static class LocationSettingsExtensions
{
    /// <summary>zzap 2026-12-25: a map SAIN has no name for plays at 1x. LocationClass already warns once per map; this used to
    /// log two errors for every bot.</summary>
    private static readonly DifficultySettings _neutral = new();

    public static DifficultySettings Current(this SAINLocationSettingsClass settings)
    {
        var gameworld = GameWorldComponent.Instance;
        if (gameworld == null || gameworld.Location == null)
        {
            Logger.LogError($"Gameworld or location is null");
            return null;
        }

        if (settings.LocationSettings.TryGetValue(gameworld.Location.Location, out var locationSettings))
        {
            return locationSettings;
        }

        return _neutral;
    }
}
