using System.Collections.Generic;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.Enums;

namespace SAIN.Preset.Shared.Preset;

/// <summary>
/// Bot types the game got after the zzap presets were tuned. No preset file holds them, so they are filled in from SAIN's
/// hardest defaults, which aim at the head 66% of the time while the tuned PMCs sit at 5%. This brings them to the same 5%.
/// </summary>
public static class AddedBotTypes
{
    public const float HeadAimChance = 5f;

    public static readonly HashSet<ESainWildSpawnType> All = new()
    {
        ESainWildSpawnType.infectedTagilla,
        ESainWildSpawnType.blackDivision,
        ESainWildSpawnType.pmcBotBlackDiv,
        ESainWildSpawnType.pmcBotBlackDivSeason,
        ESainWildSpawnType.bossBullyBlackDiv,
        ESainWildSpawnType.followerBullyBlackDiv,
        ESainWildSpawnType.vsRF,
        ESainWildSpawnType.vsRFFight,
        ESainWildSpawnType.vsRFSniper,
        ESainWildSpawnType.peacemaker,
        ESainWildSpawnType.exUsecFree,
        ESainWildSpawnType.bossWedge,
        ESainWildSpawnType.bossWedgeLab,
        ESainWildSpawnType.followerWedgeLab,
        ESainWildSpawnType.bossScourgeEventLab,
        ESainWildSpawnType.followerScourgeEventLab,
    };

    /// <summary>For a group just filled in from the defaults: never raises a chance and never switches head aim on.</summary>
    public static void CapHeadAim(ESainWildSpawnType type, SAINSettingsGroupClass filledIn)
    {
        if (!All.Contains(type))
        {
            return;
        }
        foreach (var settings in filledIn.Settings.Values)
        {
            if (settings.Aiming.AimForHeadChance > HeadAimChance)
            {
                settings.Aiming.AimForHeadChance = HeadAimChance;
            }
        }
    }
}
