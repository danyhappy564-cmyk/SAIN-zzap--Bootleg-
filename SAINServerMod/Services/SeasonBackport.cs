using SAINServerMod.Hostility;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace SAINServerMod.Services;

/// <summary>SPTushonka Season Backport adds a map and three bot roles the game does not know. Everything for them is off without that mod.</summary>
public static class SeasonBackport
{
    // The mod's id, not its folder: the folder name may change between builds.
    public const string Guid = "com.sptushonka.seasonbackport.server";

    public static bool Installed { get; set; }

    public static void Detect(IReadOnlyList<SptMod> mods)
    {
        Installed = mods.Any(m => string.Equals(m.ModMetadata.ModGuid, Guid, StringComparison.OrdinalIgnoreCase));
        if (Installed)
        {
            FactionHostility.AddSeasonBosses();
        }
    }
}
