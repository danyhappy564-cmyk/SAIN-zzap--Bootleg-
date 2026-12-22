using SAIN.Preset.Shared.Enums;

namespace SAIN.Preset.Shared.Preset;

public enum ERoleFaction
{
    None,
    BlackDivision,
    RUAF,
    UNTAR,
    Rogue,
}

/// <summary>
/// zzap Rebuild: one table for "which faction is this bot type", shared by the server (defaults), the settings screens and the
/// client. Black Division, the Russian army and the peacekeepers used to exist only as other mods' custom types (848420-848426,
/// "ruaf...", "untar..."); the game has its own types for them now. By type id, never by the start of a name.
/// </summary>
public static class RoleFactions
{
    public static ERoleFaction Of(ESainWildSpawnType role)
    {
        if ((int)role is >= 848420 and <= 848426)
        {
            return ERoleFaction.BlackDivision;
        }
        return role switch
        {
            ESainWildSpawnType.blackDivision
            or ESainWildSpawnType.pmcBotBlackDiv
            or ESainWildSpawnType.pmcBotBlackDivSeason
            or ESainWildSpawnType.bossWedge
            or ESainWildSpawnType.bossWedgeLab
            or ESainWildSpawnType.followerWedgeLab => ERoleFaction.BlackDivision,
            ESainWildSpawnType.vsRF or ESainWildSpawnType.vsRFSniper or ESainWildSpawnType.vsRFFight => ERoleFaction.RUAF,
            ESainWildSpawnType.peacemaker => ERoleFaction.UNTAR,
            ESainWildSpawnType.exUsec or ESainWildSpawnType.exUsecFree => ERoleFaction.Rogue,
            _ => ERoleFaction.None,
        };
    }

    public static bool IsWedge(ESainWildSpawnType role) =>
        (int)role == 848424 || role is ESainWildSpawnType.bossWedge or ESainWildSpawnType.bossWedgeLab;

    /// <summary>A trained soldier of one of the game's own factions: same movement and personality defaults as rogues and raiders.</summary>
    public static bool IsFactionSoldier(ESainWildSpawnType role) =>
        role
            is ESainWildSpawnType.blackDivision
                or ESainWildSpawnType.pmcBotBlackDiv
                or ESainWildSpawnType.pmcBotBlackDivSeason
                or ESainWildSpawnType.followerWedgeLab
                or ESainWildSpawnType.bossWedge
                or ESainWildSpawnType.bossWedgeLab
                or ESainWildSpawnType.bossBullyBlackDiv
                or ESainWildSpawnType.followerBullyBlackDiv
                or ESainWildSpawnType.vsRF
                or ESainWildSpawnType.vsRFSniper
                or ESainWildSpawnType.vsRFFight
                or ESainWildSpawnType.peacemaker
                or ESainWildSpawnType.exUsecFree
                or ESainWildSpawnType.bossScourgeEventLab
                or ESainWildSpawnType.followerScourgeEventLab;

    /// <summary>
    /// The game gave this type its own layers for holding a building, hiding and patrolling as a unit. They stay on with SAIN
    /// ("SAIN fights only") unless SAINSettingsGroupClass.FullSainAI takes them off. Layer names: DefaultBotTypes on the server.
    /// </summary>
    public static bool HasFactionLayers(ESainWildSpawnType role) =>
        role is ESainWildSpawnType.blackDivision or ESainWildSpawnType.vsRF or ESainWildSpawnType.vsRFFight;

    /// <summary>
    /// Starts on the game's own AI (the bot type page can switch it): the room-by-room fight of Wedge is written for his arenas,
    /// and his lab guards and Scourge run the same brain. The Russian army's sniper holds a perch like the scav snipers, who are never on SAIN.
    /// </summary>
    public static bool StartsOnGameAI(ESainWildSpawnType role) =>
        role is ESainWildSpawnType.bossWedge or ESainWildSpawnType.bossWedgeLab
            or ESainWildSpawnType.followerWedgeLab or ESainWildSpawnType.bossScourgeEventLab
            or ESainWildSpawnType.followerScourgeEventLab or ESainWildSpawnType.vsRFSniper;
}
