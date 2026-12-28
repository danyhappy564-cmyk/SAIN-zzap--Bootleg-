using SAIN.Preset.Shared.BotSettings;
using SAIN.Preset.Shared.Enums;

namespace SAINServerMod.Generators;

public static class DefaultBotTypes
{
    public static List<BotTypeInfo> All()
    {
        return
        [
            new("Scav", ESainWildSpawnType.assault, 0.3f, "Scavs", "Scavs!"),
            new("Scav Group", ESainWildSpawnType.assaultGroup, 0.35f, "Scavs", "Scavs in a Group!"),
            new("Crazy Scav Event", ESainWildSpawnType.crazyAssaultEvent, 0.35f, "Scavs", "Scavs!"),
            new("Usec", ESainWildSpawnType.pmcUSEC, 1f, "PMCs", "A PMC of the Usec Faction"),
            new("Bear", ESainWildSpawnType.pmcBEAR, 1f, "PMCs", "A PMC of the Bear Faction"),
            new("Scav Sniper", ESainWildSpawnType.marksman, 0.3f, "Scavs", "The Scav Snipers that spawn on rooftops on certain maps"),
            new(
                "Tagged and Cursed Scav",
                ESainWildSpawnType.cursedAssault,
                0.35f,
                "Scavs",
                "The type a scav is assigned when the player is marked as Tagged and Cursed"
            ),
            new(
                "Knight",
                ESainWildSpawnType.bossKnight,
                1f,
                "Goons",
                "Goons leader. Close proximity to the goons has been noted to cause smashed keyboards"
            ),
            new(
                "BigPipe",
                ESainWildSpawnType.followerBigPipe,
                1f,
                "Goons",
                "Goons follower. Close proximity to the goons has been noted to cause smashed keyboards\""
            ),
            new(
                "BirdEye",
                ESainWildSpawnType.followerBirdEye,
                1f,
                "Goons",
                "Goons follower. Close proximity to the goons has been noted to cause smashed keyboards\""
            ),
            new(
                "Rogue",
                ESainWildSpawnType.exUsec,
                0.66f,
                "Other",
                "Ex Usec Personel on Lighthouse usually found around the water treatment plant"
            ),
            new("Raider", ESainWildSpawnType.pmcBot, 0.66f, "Other", "Heavily armed scavs typically found on reserve and Labs by default"),
            new(
                "Bloodhound",
                ESainWildSpawnType.arenaFighterEvent,
                0.66f,
                "Other",
                "From the Live Event, nearly identical to raiders except with different voicelines and better gear. Found in"
            ),
            new("Cultist Priest", ESainWildSpawnType.sectantPriest, 0.75f, "Other", "Found on Customs, Woods, Factory, Shoreline at night"),
            new("Cultist", ESainWildSpawnType.sectantWarrior, 0.7f, "Other", "Found on Customs, Woods, Factory, Shoreline at night"),
            new("Killa", ESainWildSpawnType.bossKilla, 0.75f, "Bosses", "He shoot. Found on Interchange and Streets"),
            new("Rashala", ESainWildSpawnType.bossBully, 0.75f, "Bosses", "Customs Boss"),
            new("Rashala Guard", ESainWildSpawnType.followerBully, 0.55f, "Followers", "Customs Boss Follower"),
            new("Shturman", ESainWildSpawnType.bossKojaniy, 0.75f, "Bosses", "Woods Boss"),
            new("Shturman Guard", ESainWildSpawnType.followerKojaniy, 0.55f, "Followers", "Woods Boss Follower"),
            new("Tagilla", ESainWildSpawnType.bossTagilla, 0.75f, "Bosses", "He Smash"),
            new("Zombie Tagilla", ESainWildSpawnType.infectedTagilla, 0.75f, "Bosses", "Infection event. Fights like Tagilla: gun first, hammer up close"),
            new("Tagilla Guard", ESainWildSpawnType.followerTagilla, 0.55f, "Followers", "They Smash Too?"),
            new("Shadow of Tagilla", ESainWildSpawnType.bossTagillaAgro, 0.5f, "Bosses", "He Smash"),
            new("Vengeful Killa", ESainWildSpawnType.bossKillaAgro, 0.75f, "Bosses", "He no Smash"),
            new("Shadow of Tagilla Guard", ESainWildSpawnType.tagillaHelperAgro, 0.55f, "Followers", "Labyrinth Boss Follower"),
            new("Sanitar", ESainWildSpawnType.bossSanitar, 0.75f, "Bosses", "Shoreline Boss"),
            new("Sanitar Guard", ESainWildSpawnType.followerSanitar, 0.55f, "Followers", "Shoreline Boss Follower"),
            new("Gluhar", ESainWildSpawnType.bossGluhar, 0.75f, "Bosses", "Reserve Boss. Also can be found on Streets."),
            new("Gluhar Guard Snipe", ESainWildSpawnType.followerGluharSnipe, 0.55f, "Followers", "Reserve Boss Follower"),
            new("Gluhar Guard Scout", ESainWildSpawnType.followerGluharScout, 0.55f, "Followers", "Reserve Boss Follower"),
            new("Gluhar Guard Security", ESainWildSpawnType.followerGluharSecurity, 0.55f, "Followers", "Reserve Boss Follower"),
            new("Gluhar Guard Assault", ESainWildSpawnType.followerGluharAssault, 0.55f, "Followers", "Reserve Boss Follower"),
            new("Zryachiy", ESainWildSpawnType.bossZryachiy, 0.75f, "Bosses", "Lighthouse Island Sniper Boss"),
            new("Zryachiy Guard", ESainWildSpawnType.followerZryachiy, 0.55f, "Followers", "Lighthouse Island Sniper Boss Follower"),
            new("Kaban", ESainWildSpawnType.bossBoar, 0.75f, "Bosses", "Streets Gangster"),
            new("Kaban Guard", ESainWildSpawnType.followerBoar, 0.55f, "Followers", "Gangster Cannon Fodder"),
            new("Basmach", ESainWildSpawnType.followerBoarClose1, 0.55f, "Followers", "Gangster 1"),
            new("Gus", ESainWildSpawnType.followerBoarClose2, 0.55f, "Followers", "Gangster 2"),
            new("Kaban Sniper", ESainWildSpawnType.bossBoarSniper, 0.55f, "Followers", "Gangster Sniper"),
            new("Kollontay", ESainWildSpawnType.bossKolontay, 0.75f, "Bosses", "Crooked Cop"),
            new("Kollontay Assault", ESainWildSpawnType.followerKolontayAssault, 0.55f, "Followers", "Aggressive Guard"),
            new("Kollontay Security", ESainWildSpawnType.followerKolontaySecurity, 0.55f, "Followers", "Defensive Guard"),
            new("Partisan", ESainWildSpawnType.bossPartisan, 0.75f, "Bosses", "A scav legend.. who scavs hate"),
            new("BTR", ESainWildSpawnType.shooterBTR, 0.5f, "Other", "Zoom. Zoom. Bang. Bang."),
            new("Santa Claus", ESainWildSpawnType.gifter, 1f, "Bosses", "Event boss, he will jingle your bells if you try to kill him"),
            new("Zombie Scav", ESainWildSpawnType.infectedAssault, 0.5f, "Other", "Infection event. Always runs EFT's own AI"),
            new("Zombie PMC", ESainWildSpawnType.infectedPmc, 0.5f, "Other", "Infection event. Always runs EFT's own AI"),
            new("Zombie Civilian", ESainWildSpawnType.infectedCivil, 0.5f, "Other", "Infection event. Always runs EFT's own AI"),
            new("Zombie Laborant", ESainWildSpawnType.infectedLaborant, 0.5f, "Other", "Infection event. Always runs EFT's own AI"),
            new("Zombie Screamer", ESainWildSpawnType.infectedScreamer, 0.5f, "Other", "Infection event. Always runs EFT's own AI"),
            new("Civilian", ESainWildSpawnType.civilian, 0.3f, "Other", "Terminal. Always runs EFT's own AI"),
            new("Sentry", ESainWildSpawnType.sentry, 0.5f, "Other", "Terminal and Shoreline checkpoints. Always runs EFT's own AI"),
            .. GameFactions(),
        ];
    }

    // zzap Rebuild: brain and layer names read from the running game (sim raid 2026-12-22). These types have brains of their own,
    // so they are wired up one by one like a modded type instead of through the brain groups. A layer in LayersToRemove fights in
    // SAIN's place; FactionLayers (patrol, holding a building, hiding) stay and only come off with "SAIN for everything".
    private const int ABOVE_FACTION_LAYERS = 62;
    private const int ABOVE_HOLD_POSITION = 102; // the Russian army holds its ground at 100, in a fight too

    private static List<BotTypeInfo> GameFactions()
    {
        List<string> wedgeFight =
        [
            "WedgeGr", "wedgeFR", "wedgeAmbush", "WedgeRooms", "WedgeFar", "WedgeMid", "WedgeClose", "WdgTarget", "VSRFTrg",
        ];
        return
        [
            new("Black Division", ESainWildSpawnType.blackDivision, 0.9f, "Black Division", "Terminal, Icebreaker. Moves and holds buildings as a unit")
            {
                BrainsToApply = ["BlackDiv"],
                LayersToRemove = ["Enemy Building", "Pursuit", "BDAtSup", "BDass", "BDflnk", "BDfght"],
                FactionLayers = ["BDdef", "BDHide", "BD_DB", "BDptrDef"],
                CombatLayerPriority = ABOVE_FACTION_LAYERS,
            },
            new("Black Division Raider", ESainWildSpawnType.pmcBotBlackDiv, 0.9f, "Black Division", "Blackout Labs. Raider-style Black Division squad")
            {
                BrainsToApply = ["PmcBotBlackDiv"],
            },
            new("Black Division Raider (season)", ESainWildSpawnType.pmcBotBlackDivSeason, 0.9f, "Black Division", "Season event version of the Black Division squad")
            {
                BrainsToApply = ["PmcBotBlackDivSeason", "PmcBotBlackDiv"],
            },
            new("Wedge", ESainWildSpawnType.bossWedge, 1f, "Black Division", "Icebreaker boss. Starts on EFT's own AI, which knows his rooms")
            {
                BrainsToApply = ["Wedge"],
                LayersToRemove = wedgeFight,
            },
            new("Wedge (Labs)", ESainWildSpawnType.bossWedgeLab, 1f, "Black Division", "Blackout Labs boss. Starts on EFT's own AI, which knows his rooms")
            {
                BrainsToApply = ["WedgeLab"],
                LayersToRemove = wedgeFight,
            },
            new("Wedge Guard (Labs)", ESainWildSpawnType.followerWedgeLab, 0.9f, "Black Division", "Blackout Labs boss follower. Starts on EFT's own AI like Wedge")
            {
                BrainsToApply = ["WedgeLab"],
                LayersToRemove = wedgeFight,
            },
            new("Rashala (Icebreaker)", ESainWildSpawnType.bossBullyBlackDiv, 0.75f, "Bosses", "Icebreaker. Rashala with Black Division gear")
            {
                BrainsToApply = ["BossBullyBlackDiv"],
                LayersToRemove = ["Bully Layer", "GTTrg"],
                CombatLayerPriority = ABOVE_FACTION_LAYERS,
            },
            new("Rashala Guard (Icebreaker)", ESainWildSpawnType.followerBullyBlackDiv, 0.55f, "Followers", "Icebreaker. Rashala's guards with Black Division gear")
            {
                BrainsToApply = ["FollowerBullyBlackDiv"],
                LayersToRemove = ["Follower bully", "GTTrg"],
                CombatLayerPriority = ABOVE_FACTION_LAYERS,
            },
            new("Russian Army", ESainWildSpawnType.vsRF, 0.8f, "RUAF", "Terminal. Russian army soldier")
            {
                BrainsToApply = ["VSRF"],
                LayersToRemove = ["VSRFfght", "VSRFTrg"],
                FactionLayers = ["VSdef"],
                CombatLayerPriority = ABOVE_HOLD_POSITION,
            },
            new("Russian Army (assault)", ESainWildSpawnType.vsRFFight, 0.8f, "RUAF", "Terminal. Russian army soldier on the attack")
            {
                BrainsToApply = ["VSRF"],
                LayersToRemove = ["VSRFfght", "VSRFTrg"],
                FactionLayers = ["VSdef"],
                CombatLayerPriority = ABOVE_HOLD_POSITION,
            },
            new("Russian Army Sniper", ESainWildSpawnType.vsRFSniper, 0.8f, "RUAF", "Terminal. Starts on EFT's own AI like the scav snipers")
            {
                BrainsToApply = ["VSRFSnipe"],
                LayersToRemove = ["MarksmanEnemy"],
            },
            new("Peacekeeper (UNTAR)", ESainWildSpawnType.peacemaker, 0.66f, "UNTAR", "UN peacekeeper")
            {
                BrainsToApply = ["Assault"],
            },
            new("Rogue (free)", ESainWildSpawnType.exUsecFree, 0.8f, "Other", "Rogue away from the water treatment plant")
            {
                BrainsToApply = ["ExUsecFree"],
            },
            new("Scourge", ESainWildSpawnType.bossScourgeEventLab, 1f, "Bosses", "Labs event boss. Runs Wedge's brain, starts on EFT's own AI")
            {
                BrainsToApply = ["WedgeLab"],
                LayersToRemove = wedgeFight,
            },
            new("Scourge Guard", ESainWildSpawnType.followerScourgeEventLab, 0.9f, "Followers", "Labs event boss follower. Runs Wedge's brain, starts on EFT's own AI")
            {
                BrainsToApply = ["WedgeLab"],
                LayersToRemove = wedgeFight,
            },
        ];
    }

    /// <summary>The bosses SeasonBackport adds. Listed only when that mod is installed, and kept out of All() so the personality lists don't change.</summary>
    public static List<BotTypeInfo> Season() =>
    [
        new("Povodyr", ESainWildSpawnType.bossPovadyr, 1f, "Bosses", "End of the Line boss. Always runs EFT's own AI"),
        new("Povodyr Guard", ESainWildSpawnType.followerPovadyr, 0.9f, "Followers", "End of the Line boss follower. Always runs EFT's own AI"),
        new("Povodyr Phantom", ESainWildSpawnType.followerPovadyrPhantom, 0.9f, "Followers", "End of the Line boss phantom. Always runs EFT's own AI"),
    ];

    /// <summary>zzap (2026-11-07): excluded from SAIN like the rest of the list, but listed in F6 as "vanilla · fixed".</summary>
    public static List<ESainWildSpawnType> ListedFixedVanilla { get; } =
    [
        ESainWildSpawnType.infectedAssault,
        ESainWildSpawnType.infectedPmc,
        ESainWildSpawnType.infectedCivil,
        ESainWildSpawnType.infectedLaborant,
        ESainWildSpawnType.infectedScreamer,
        ESainWildSpawnType.civilian,
        ESainWildSpawnType.sentry,
        ESainWildSpawnType.bossPovadyr,
        ESainWildSpawnType.followerPovadyr,
        ESainWildSpawnType.followerPovadyrPhantom,
    ];

    public static List<ESainWildSpawnType> StrictExclusionList { get; } =
    [
        ESainWildSpawnType.bossZryachiy,
        ESainWildSpawnType.followerZryachiy,
        ESainWildSpawnType.peacefullZryachiyEvent,
        ESainWildSpawnType.ravangeZryachiyEvent,
        ESainWildSpawnType.shooterBTR,
        ESainWildSpawnType.marksman,
        ESainWildSpawnType.infectedAssault,
        ESainWildSpawnType.infectedCivil,
        ESainWildSpawnType.infectedLaborant,
        ESainWildSpawnType.infectedPmc,
        ESainWildSpawnType.infectedScreamer,
        ESainWildSpawnType.civilian,
        ESainWildSpawnType.sentry,
        ESainWildSpawnType.assaultTutorial,
        // SeasonBackport's boss fight: the mod runs these on Wedge's brain with its own layers.
        ESainWildSpawnType.bossPovadyr,
        ESainWildSpawnType.followerPovadyr,
        ESainWildSpawnType.followerPovadyrPhantom,
    ];
}
