using SAIN.Preset.Shared.SimLab;

namespace SAINServerMod.SimLab;

// zzap fork: simulation lab settings, edited on the /sain/sim page and stored in <mod>/SimLab/config.json.
// Nothing here does anything unless the client says the loaded preset has Simulation Mode on (SimLabService.Armed).

public sealed class SimLabConfig
{
    /// <summary>Rotation paused: the client does not auto-start the next raid. (2026-10-20: raids started while stopped are
    /// normal raids - SimLabService.ApplyToRaid needs Running.)</summary>
    public bool Paused = false;

    /// <summary>After a map's time is up, move on to the next map of the rotation.</summary>
    public bool AutoRotate = true;

    /// <summary>Player is invincible and bots ignore him (pure bot-vs-bot observation).</summary>
    public bool Spectator = true;

    /// <summary>Move the player next to side A's zone at raid start (bots far from the player run with reduced AI).</summary>
    public bool TeleportToArena = true;

    // ORBIT during sim raids (user 2026-10-09: "ORBIT settings / zones can spoil the fight we want"). Applied by overriding
    // what ORBIT's server mod hands the game at raid start - ORBIT's own files and code are never changed.
    /// <summary>Ghost Mode off: every arena bot is a real bot (no off-screen simulated fights, no sleeping bodies).</summary>
    public bool OrbitGhostOff = true;
    /// <summary>ORBIT bots don't extract (loot / objectives done / raid clock / emergency) - squads stay in the arena.</summary>
    public bool OrbitNoExtract = true;
    /// <summary>ORBIT PMC objectives (loot runs, kill hunts elsewhere, quests) off for PMCs.</summary>
    public bool OrbitNoObjectives = true;
    /// <summary>This map's ORBIT hotspots replaced by one attractor over the arena (both sides' zones).</summary>
    public bool OrbitArenaZone = true;

    /// <summary>ABPS leaves sim raids alone. Off by default since 2026-10-09 19:xx (user: "vanilla can't spawn the squads, borrow ABPS"):
    /// ABPS spawns the sim squads and the SAIN game plugin points its spot pick at the sim zones (SimLabAbpsSpawn). On = the game's
    /// own boss spawner (Customs: 6 bots from 4 squads in 20 min).</summary>
    public bool AbpsOffInSim = false;

    /// <summary>Gravity (spawn mod) leaves sim raids to the game (zzap 2026-11-30). On by default: Gravity's client takes every
    /// pmcUSEC/pmcBEAR boss wave as its own and trims the escorts to its PMC cap, which the start squads it planned (and the sim
    /// removed with the other waves) kept full - 2026-11-29 Customs: 2 squads called, 1 bot each, 12 waiting for 20 min.</summary>
    public bool GravityOffInSim = true;

    /// <summary>Sim raids run on each map's original version - SPT's own map (user 2026-10-09: "reworked Factory is SPT's main map,
    /// judge on it"). With MapVariants installed and no pick on the map screen, the server keeps serving the variant it last
    /// installed (the backport/classic Factory); the game asks for "original" through MapVariants' own choice route before each start.</summary>
    public bool OriginalMaps = true;

    /// <summary>Daytime raids only: of the two raid times on offer (CURR / PAST, 12 h apart) the one closer to midday.</summary>
    public bool DayOnly = true;

    /// <summary>Arena leash: a sim bot that walks out of the arena circle without fighting (ORBIT roaming) for 15 s is teleported back
    /// into its side's zone (user 2026-10-09: "on Customs they keep leaving the place under test").</summary>
    public bool ArenaLeash = true;

    /// <summary>Stop after one pass through the rotation and say so (user 2026-10-10: "when a cycle is over: 'well done, sim
    /// complete' - running forever makes the logs heavy and the RAM keeps piling up"). Off = loop forever as before.</summary>
    public bool StopAfterOneCycle = true;

    /// <summary>Every other squad is an enemy, own faction included (user 2026-10-09: "every squad a different team"). SPT's pmc.json
    /// otherwise makes same-faction squads friendly 15% of the time.</summary>
    public bool AllSquadsEnemies = true;

    /// <summary>No modded weapons / attachments / gear / clothing on sim bots (user 2026-10-10: "during the sim no mod items -
    /// control APBS"). Done by emptying APBS's per-raid mod item list for sim raids only (SimLabApbsItemsBridge); APBS untouched.</summary>
    public bool NoModItemsInSim = true;

    /// <summary>Blackout (Labs power-cut event mod) never goes dark in a sim raid, so Labs data isn't a mix of lit and dark fights
    /// (user 2026-10-10). Done by setting Blackout's rolled state for this raid to "normal" (SimLabBlackoutBridge).</summary>
    public bool BlackoutOffInSim = true;

    /// <summary>Personality mix for sim PMCs: "Chad:2,Normal:1" weights, "even" = the main personalities alike, empty = SAIN's
    /// normal assignment.</summary>
    public string Personalities = string.Empty;

    /// <summary>Name of the sim preset last applied (shown on the page and in the analysis; cleared when the settings are edited).</summary>
    public string ActivePreset = string.Empty;

    /// <summary>Saved sim presets: map lineup + spawn pace + personality mix + what the run is for (user 2026-10-10).</summary>
    public List<SimPreset> Presets = [];

    // ---- remake5 cross-check (user 2026-10-11). The TEST preset's test switches (diamond test mode, all-PMC GigaChad doors,
    // run-by 100%, reposition test mode, no mistakes, no adaptation) and PMC-only squads hid bugs that only zzap users saw.

    /// <summary>Sim raids play with the zzap preset's behaviour values (only the logging switches stay from the sim preset).</summary>
    public bool ZzapCrossCheck = true;

    /// <summary>
    /// Door check (user 2026-10-13: "the door preset was meant as a sim preset, not a SAIN F6 preset"): in sim raids only, on
    /// top of the cross-check, every bot sprint ram whose conditions are met is used (100%) and every PMC plans door tactics
    /// like a GigaChad (start chance 100%). Put back when the raid ends; the SAIN preset itself is never changed.
    /// </summary>
    public bool DoorTestInSim;

    /// <summary>
    /// zzap (2026-10-23) modded bot check: in sim raids only, the faction squads are the bot types other mods registered with SAIN
    /// (Black Division, RUAF, UNTAR... - whatever is installed; bosses left out) and half of the refills are faction squads.
    /// No modded type installed = normal faction squads.
    /// </summary>
    public bool ModdedBotCheckInSim;

    /// <summary>Mix faction squads into the refills (rogues, raiders; spawned by the game's boss spawner, ABPS leaves them alone).</summary>
    public bool FactionMix = true;

    /// <summary>Roles of the faction squads (WildSpawnType names).</summary>
    public List<string> FactionRoles = ["exUsec", "pmcBot"];

    /// <summary>Chance a refill is a faction squad instead of a PMC squad (0-1).</summary>
    public float FactionShare = 0.3f;

    /// <summary>One random boss (with followers) per sim raid (user 2026-10-11: "random boss each time, not followers - to learn the
    /// bosses' patterns"). Template from the server's own location data (what ABPS put in) or a built-in fallback.</summary>
    public bool RandomBoss = true;

    /// <summary>Seconds after the first squads before the boss wave is called.</summary>
    public int BossDelaySeconds = 60;

    /// <summary>Keep waves of modded factions (Black Division and other custom bot types) when the map's spawns are cleared.</summary>
    public bool KeepModdedFactionWaves = true;

    /// <summary>Remaining sim time at the top right of the game screen (user 2026-10-09: on by default, switchable on the page).</summary>
    public bool ShowTimer = true;

    /// <summary>Bumped when new per-map defaults should be filled into an older saved config.</summary>
    public int DefaultsVersion;

    /// <summary>Remove every other spawn of the raid (vanilla/ABPS PMC waves, scav waves, bosses) - only the arena squads.</summary>
    public bool RemoveOtherSpawns = true;

    public int MaxAliveBots = 12;
    public int SquadSizeMin = 3;
    public int SquadSizeMax = 4;

    /// <summary>Minimum seconds between two refill squads.</summary>
    public int RespawnSeconds = 45;

    /// <summary>Seconds to wait in the main menu between two sim maps (RAM recovers in the menu - user 2026-10-09).</summary>
    public int GapSeconds = 120;

    /// <summary>At the start of that wait, the client also unloads unused assets and runs the GC.</summary>
    public bool CleanMemoryBetweenMaps = true;

    /// <summary>Minutes for a map that is not in the rotation list (a raid you started yourself).</summary>
    public float DefaultMinutes = 20f;

    /// <summary>Location ids containing any of these are never touched (places that are not raid maps). Icebreaker and Terminal are game maps here, so they are allowed.</summary>
    public List<string> ExcludedMapKeywords = ["hideout", "develop", "privatearea", "suburbs", "town"];

    public List<SimMapEntry> Rotation = [];

    /// <summary>Per location id (lower case): where the two sides spawn and what the map's test looks at.</summary>
    public Dictionary<string, SimScenario> Scenarios = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// zzap (user 2026-10-10: "a sim preset before the start - not a SAIN preset: this one = this map lineup, this spawn mix, these
/// personalities, for checking that"). Applying one copies its values into the live settings; built-ins are refilled on start.
/// </summary>
public sealed class SimPreset
{
    public string Name = string.Empty;
    /// <summary>What a run with this preset is for (shown under the picker and in the analysis).</summary>
    public string Purpose = string.Empty;
    /// <summary>English name / purpose for the web page's English mode (built-ins only; Name stays the key).</summary>
    public string NameEn = string.Empty;
    public string PurposeEn = string.Empty;
    public bool BuiltIn;
    public List<SimMapEntry> Rotation = [];
    public int MaxAliveBots = 12;
    public int SquadSizeMin = 3;
    public int SquadSizeMax = 4;
    public int RespawnSeconds = 45;
    public string Personalities = string.Empty;
    public bool NoModItems = true;
    /// <summary>Door check switches on for this preset's raids (SimLabConfig.DoorTestInSim).</summary>
    public bool DoorTest;
    /// <summary>Modded bot check switches on for this preset's raids (SimLabConfig.ModdedBotCheckInSim).</summary>
    public bool ModdedBotCheck;
}

public sealed class SimMapEntry
{
    public string Map = string.Empty;
    public bool Enabled = true;
    public float Minutes = 20f;

    // Per-map spawn pace (user 2026-10-09: "factory should refill faster to see more fights"). 0 = use the common value.
    public int MaxAliveBots;
    public int RespawnSeconds;
    public int SquadSizeMin;
    public int SquadSizeMax;
}

public sealed class SimScenario
{
    public string Name = string.Empty;

    /// <summary>What this map's test is for (shown on the page and in the analysis).</summary>
    public string Focus = string.Empty;

    /// <summary>English name / focus for the web page in English (empty = the Korean text is shown).</summary>
    public string NameEn = string.Empty;
    public string FocusEn = string.Empty;

    /// <summary>Bot zones (comma separated) for side A / side B. Empty = anywhere on the map.</summary>
    public string ZonesA = string.Empty;
    public string ZonesB = string.Empty;

    public string SideA = "pmcUSEC";
    public string SideB = "pmcBEAR";

    /// <summary>
    /// ORBIT's sim attractor sits on side A's zone instead of halfway between the sides - for "A holds a building" scenarios
    /// (Customs dorms): halfway was the open ground between them, so the fights happened outside (user 2026-10-13).
    /// </summary>
    public bool ArenaOnA;

    /// <summary>Counter prefixes the analysis highlights for this map (comma separated, e.g. "door.,diamond.").</summary>
    public string Watch = string.Empty;
}

/// <summary>Rotation position, kept across server restarts (&lt;mod&gt;/SimLab/state.json).</summary>
public sealed class SimLabState
{
    public string RunId = string.Empty;
    public int Step;
    /// <summary>Maps finished (time up) since the start button; one full rotation = done.</summary>
    public int MapsDone;
    /// <summary>The last run went once through the whole rotation and stopped (user 2026-10-10).</summary>
    public bool Completed;
}

public sealed class SimSample
{
    public float T;
    public int Alive;
    public int Deaths;
    public float Fps;
    public long Mono;
    public int Errors;
}

public sealed class SimMapRecord
{
    public int Index;
    public string Map = string.Empty;
    public string MapName = string.Empty;
    public string Scenario = string.Empty;
    public string Focus = string.Empty;
    public string Watch = string.Empty;

    /// <summary>running / done / interrupted / ended (raid ended by something else than the sim timer).</summary>
    public string Status = "running";
    public DateTime Started;
    public DateTime Updated;
    public DateTime? Ended;
    public float PlannedMinutes;
    public SimRaidInfo? Raid;
    public SimBeat? Last;
    public List<SimSample> Samples = [];
}

public sealed class SimRunRecord
{
    public string RunId = string.Empty;
    public DateTime Started;
    public DateTime Updated;
    public string Preset = string.Empty;
    public string Build = string.Empty;
    public List<SimMapRecord> Maps = [];
}
