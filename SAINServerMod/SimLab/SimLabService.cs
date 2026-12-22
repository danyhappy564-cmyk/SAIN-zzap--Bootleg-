using System.Reflection;
using SAIN.Preset.Shared.Preset;
using SAIN.Preset.Shared.SimLab;
using SAINServerMod.Utils;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Utils;

namespace SAINServerMod.SimLab;

/// <summary>
/// zzap fork: simulation lab (user 2026-10-09). Holds the rotation settings, sets up each sim raid's spawns
/// (<see cref="SimLabRaidPatch"/>), and stores what the client reports (every minute + at the end) so the /sain/sim/analysis
/// page can show it - also after Alt+F4, because every report is written to disk as it arrives.
/// Armed only while the client says its loaded preset has Simulation Mode on; never saved, so a server restart or any
/// other preset leaves raids untouched.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 6)]
public sealed class SimLabService(
    ModHelper modHelper,
    LocationTable locationTable,
    SAINServerMod.Generators.PresetGenerationService presetGeneration,
    ISptLogger<SimLabService> logger
) : IOnLoad
{
    /// <summary>Reserve waves start at this Time (seconds) - far beyond any raid, so only the client activates them.</summary>
    public const float RESERVE_TIME_BASE = 90000f;

    private const int RESERVE_WAVES_PER_SIDE = 60;
    private const int MAX_SAMPLES = 400;

    public static SimLabService? Instance { get; private set; }

    private readonly object _lock = new();
    private string _dir = string.Empty;
    private SimLabRaidPatch? _patch;

    public SimLabConfig Config { get; private set; } = new();
    public SimLabState State { get; private set; } = new();

    public bool Armed { get; private set; }
    public string ArmedPreset { get; private set; } = string.Empty;
    public DateTime LastHello { get; private set; }
    public SimRaidInfo? LastRaid { get; private set; }
    public SimBeat? LastBeat { get; private set; }
    /// <summary>When <see cref="LastBeat"/> arrived (server clock) - the web page shows a raid as live only while beats keep coming.</summary>
    public DateTime LastBeatAt { get; private set; }

    private string ConfigPath => Path.Combine(_dir, "config.json");
    private string StatePath => Path.Combine(_dir, "state.json");
    public string RunsDir => Path.Combine(_dir, "runs");

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        Instance = this;
        _dir = Path.Combine(modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly()), "SimLab");
        try
        {
            Directory.CreateDirectory(RunsDir);
            Config = ReadJson<SimLabConfig>(ConfigPath) ?? new SimLabConfig();
            State = ReadJson<SimLabState>(StatePath) ?? new SimLabState();
            FillDefaults(Config);
            SaveConfig();
        }
        catch (Exception ex)
        {
            logger.Error($"[SAIN SimLab] could not load {_dir}: {ex.Message}");
        }
        try
        {
            _patch = new SimLabRaidPatch();
            _patch.Enable();
            new SimLabHostilityPatch().Enable();
        }
        catch (Exception ex)
        {
            logger.Error($"[SAIN SimLab] raid patch failed - sim spawns will not apply: {ex}");
        }
        if (SimLabApbsItemsBridge.Method() != null)
        {
            try
            {
                new SimLabApbsItemsPatch().Enable();
                ApbsItemsFound = true;
                logger.Info("[SAIN SimLab] APBS found - sim raids can run without modded weapons / gear (its per-raid mod item list is emptied)");
            }
            catch (Exception ex)
            {
                logger.Warning($"[SAIN SimLab] APBS mod item bridge failed (sim bots may carry mod items): {ex.Message}");
            }
        }
        if (SimLabOrbitBridge.Method("ConfigForGame") != null)
        {
            try
            {
                new SimLabOrbitConfigPatch().Enable();
                new SimLabOrbitZonesPatch().Enable();
                OrbitFound = true;
                logger.Info("[SAIN SimLab] ORBIT server mod found - its config/zones are adjusted during sim raids only");
            }
            catch (Exception ex)
            {
                logger.Warning($"[SAIN SimLab] ORBIT bridge failed (sim runs with ORBIT's normal settings): {ex.Message}");
            }
        }
        return Task.CompletedTask;
    }

    public bool OrbitFound { get; private set; }

    /// <summary>Server log line from the sim bridges (static Harmony patches have no logger of their own).</summary>
    public void Log(string line)
    {
        logger.Info(line);
    }

    /// <summary>APBS (Acid's Progressive Bot System) with its per-raid mod item list is installed (SimLabApbsItemsBridge).</summary>
    public bool ApbsItemsFound { get; private set; }

    public bool AbpsFound => SimLabAbpsBridge.Found;

    public bool BlackoutFound => SimLabBlackoutBridge.Found;

    /// <summary>Called after SPT applied pmc.json hostility to the raid's location (SimLabHostilityPatch).</summary>
    public void ApplySimHostility(SPTarkov.Server.Core.Models.Eft.Common.LocationBase location)
    {
        var raid = LastRaid;
        if (!Armed || !Running || !Config.AllSquadsEnemies || raid == null || !raid.Applied || location == null
            || !string.Equals(location.Id, raid.Map, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            string? roles = SimLabHostilityPatch.Apply(location, raid.SideA, raid.SideB);
            if (roles != null)
            {
                raid.AllSquadsEnemies = true;
                logger.Info($"[SAIN SimLab] {raid.Map}: every other squad is an enemy ({roles}: USEC/BEAR enemy chance 100)");
            }
            if (!string.IsNullOrEmpty(raid.FactionRoles) || !string.IsNullOrEmpty(raid.Boss))
            {
                string families = SimLabFactions.ApplyHostility(location, raid);
                raid.AllSquadsEnemies = true;
                logger.Info($"[SAIN SimLab] {raid.Map}: sim roles hostile to each other (boss + own followers friends): {families}");
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] hostility not adjusted: {ex.Message}");
        }
    }

    /// <summary>ORBIT's /orbit/config answer, changed only while the sim runs (armed + started on the web) (see SimLabOrbitBridge).</summary>
    public void OrbitConfig(ref string json)
    {
        if (!Armed || !Running)
        {
            return;
        }
        try
        {
            var changes = new List<string>();
            json = SimLabOrbitBridge.EditConfig(json, Config, changes) ?? json;
            NoteOrbit("config: " + string.Join(", ", changes));
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] ORBIT config not adjusted: {ex.Message}");
        }
    }

    /// <summary>ORBIT's /orbit/zones answer: the sim map's hotspots become one arena attractor (sim armed + arena known).</summary>
    public void OrbitZones(ref string json)
    {
        var raid = LastRaid;
        if (!Armed || !Running || !Config.OrbitArenaZone || raid == null || !raid.Applied)
        {
            return;
        }
        try
        {
            var changes = new List<string>();
            json = SimLabOrbitBridge.EditZones(json, raid.Map, raid, changes) ?? json;
            NoteOrbit("zones: " + string.Join(", ", changes));
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] ORBIT zones not adjusted: {ex.Message}");
        }
    }

    private void NoteOrbit(string what)
    {
        var raid = LastRaid;
        if (raid != null && (raid.OrbitOverrides == null || !raid.OrbitOverrides.Contains(what, StringComparison.Ordinal)))
        {
            raid.OrbitOverrides = string.IsNullOrEmpty(raid.OrbitOverrides) ? what : raid.OrbitOverrides + " | " + what;
        }
        logger.Info($"[SAIN SimLab] ORBIT {what}");
    }

    /// <summary>Adds the built-in scenarios / rotation entries that the saved config does not have yet (new maps, first run).</summary>
    private static void FillDefaults(SimLabConfig config)
    {
        config.Scenarios ??= new(StringComparer.OrdinalIgnoreCase);
        var scenarios = new Dictionary<string, SimScenario>(config.Scenarios, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in SimLabDefaults.Scenarios())
        {
            if (!scenarios.TryAdd(kv.Key, kv.Value) && scenarios[kv.Key] is { } saved && string.IsNullOrEmpty(saved.NameEn))
            {
                // Config saved before the English texts existed: fill them in while the Korean text is still the default.
                if (saved.Name == kv.Value.Name)
                {
                    saved.NameEn = kv.Value.NameEn;
                }
                if (saved.Focus == kv.Value.Focus)
                {
                    saved.FocusEn = kv.Value.FocusEn;
                }
            }
        }
        config.Scenarios = scenarios;
        config.Rotation ??= [];
        if (config.Rotation.Count == 0)
        {
            config.Rotation = SimLabDefaults.Rotation();
        }
        else
        {
            foreach (var entry in SimLabDefaults.Rotation())
            {
                if (!config.Rotation.Any(x => string.Equals(x.Map, entry.Map, StringComparison.OrdinalIgnoreCase)))
                {
                    entry.Enabled = false;
                    config.Rotation.Add(entry);
                }
            }
        }
        if (config.DefaultsVersion < 2)
        {
            // Older config without per-map pace: give each map its default pace (only where nothing was set).
            foreach (var entry in config.Rotation)
            {
                if (entry.MaxAliveBots == 0 && entry.RespawnSeconds == 0 && entry.SquadSizeMin == 0 && entry.SquadSizeMax == 0)
                {
                    SimLabDefaults.ApplyPace(entry);
                }
            }
            config.DefaultsVersion = 2;
        }
        if (config.DefaultsVersion < 3)
        {
            // Customs side B without the far gas station zone - only if the saved value is still the old default.
            if (config.Scenarios.TryGetValue("bigmap", out var customs) && customs != null && customs.ZonesB == "ZoneGasStation,ZoneCrossRoad")
            {
                var fresh = SimLabDefaults.Scenarios()["bigmap"];
                customs.ZonesB = fresh.ZonesB;
                if (customs.Focus.StartsWith("A는 기숙사(수비), B는 주유소", StringComparison.Ordinal))
                {
                    customs.Focus = fresh.Focus;
                    customs.FocusEn = fresh.FocusEn;
                }
            }
            config.DefaultsVersion = 3;
        }
        if (config.DefaultsVersion < 4)
        {
            // Sim squads go back to ABPS (spawned in the sim zones by the game plugin) - the game's own spawner stalled.
            config.AbpsOffInSim = false;
            config.DefaultsVersion = 4;
        }
        if (config.DefaultsVersion < 5)
        {
            config.NoModItemsInSim = true;
            config.DefaultsVersion = 5;
        }
        if (config.DefaultsVersion < 6)
        {
            // Customs: ORBIT's attractor on the dorms (side A) instead of the open ground between dorms and crossroad.
            if (config.Scenarios.TryGetValue("bigmap", out var customs) && customs != null && customs.ZonesA == "ZoneDormitory")
            {
                customs.ArenaOnA = true;
            }
            config.DefaultsVersion = 6;
        }
        // Icebreaker and Terminal used to be other mods' maps (left alone); they are game maps now, so an older config lets go of them once.
        if (config.DefaultsVersion < 7)
        {
            config.ExcludedMapKeywords?.RemoveAll(k => k is "icebreaker" or "terminal");
            config.DefaultsVersion = 7;
        }
        // Built-in sim presets: always the current definitions (user-saved ones are kept as they are).
        config.Presets ??= [];
        config.Presets.RemoveAll(x => x == null || x.BuiltIn);
        config.Presets.InsertRange(0, SimLabDefaults.Presets());
        config.Personalities ??= string.Empty;
        config.ActivePreset ??= string.Empty;
        config.ExcludedMapKeywords ??= [];
        config.MaxAliveBots = Math.Clamp(config.MaxAliveBots, 2, 40);
        config.SquadSizeMin = Math.Clamp(config.SquadSizeMin, 1, 6);
        config.SquadSizeMax = Math.Clamp(config.SquadSizeMax, config.SquadSizeMin, 6);
        config.RespawnSeconds = Math.Clamp(config.RespawnSeconds, 5, 600);
        config.GapSeconds = Math.Clamp(config.GapSeconds, 0, 1800);
    }

    // ---------------------------------------------------------------- config / state

    public void SaveConfig()
    {
        lock (_lock)
        {
            FillDefaults(Config);
            WriteJson(ConfigPath, Config);
        }
    }

    public void ResetDefaults()
    {
        lock (_lock)
        {
            Config = new SimLabConfig();
            FillDefaults(Config);
            WriteJson(ConfigPath, Config);
        }
    }

    private void SaveState()
    {
        WriteJson(StatePath, State);
    }

    public bool IsExcluded(string map)
    {
        return string.IsNullOrEmpty(map) || Config.ExcludedMapKeywords.Any(k => !string.IsNullOrEmpty(k) && map.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    public List<SimMapEntry> EnabledRotation()
    {
        return Config.Rotation.Where(x => x.Enabled && !IsExcluded(x.Map) && locationTable.GetLocation(x.Map) != null).ToList();
    }

    /// <summary>Location ids the server knows (for the page's map list), custom/excluded maps left out.</summary>
    public List<string> KnownMaps()
    {
        var list = new List<string>();
        foreach (string id in SimLabDefaults.MapNames.Keys)
        {
            if (!IsExcluded(id) && locationTable.GetLocation(id) != null)
            {
                list.Add(id);
            }
        }
        return list;
    }

    /// <summary>Bot zones of a map with how many boss/PMC-capable spawn points each has (for the zone picker).</summary>
    public List<(string Zone, int Points)> ZonesOf(string map)
    {
        var result = new List<(string, int)>();
        try
        {
            var points = locationTable.GetLocation(map)?.Base?.SpawnPointParams;
            if (points == null)
            {
                return result;
            }
            foreach (var group in points.Where(p => !string.IsNullOrEmpty(p.BotZoneName)).GroupBy(p => p.BotZoneName!))
            {
                int usable = group.Count(p => p.Categories != null && p.Categories.Any(c => c is "Boss" or "Bot"));
                result.Add((group.Key, usable));
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] zones of {map}: {ex.Message}");
        }
        return result.OrderBy(x => x.Item1).ToList();
    }

    public SimScenario ScenarioFor(string map)
    {
        if (Config.Scenarios.TryGetValue(map, out SimScenario? scenario) && scenario != null)
        {
            return scenario;
        }
        return new SimScenario { Name = $"{SimLabDefaults.NameOf(map)} 무작위", Focus = "맵 전체 무작위 스폰 (시나리오 없음)", NameEn = $"{(SimLabDefaults.MapNamesEn.TryGetValue(map, out string? mapEn) ? mapEn : map)} random", FocusEn = "Random spawns over the whole map (no scenario)" };
    }

    public float MinutesFor(string map)
    {
        var entry = Config.Rotation.FirstOrDefault(x => string.Equals(x.Map, map, StringComparison.OrdinalIgnoreCase));
        return entry?.Minutes > 0f ? entry.Minutes : Math.Max(1f, Config.DefaultMinutes);
    }

    // ---------------------------------------------------------------- rotation

    /// <summary>
    /// Only the web page's start button starts the rotation (user 2026-10-09: "the countdown ran as soon as the game started").
    /// Memory only: a server restart, the game starting, or the stop button turns it off again.
    /// </summary>
    public bool Running { get; private set; }

    /// <summary>
    /// The next start button press begins a new run (user 2026-10-10: "every time I quit the sim mid-way with Alt+F4 or
    /// reconnect, start a new run" - continuing the old run after a restart added the maps to the previous analysis and,
    /// once, no bots spawned). Set when the server starts and when the game (re)starts; a pause and resume inside one
    /// game session keeps the run.
    /// </summary>
    public bool FreshRunOnStart { get; private set; } = true;

    public bool CycleCompleted => State.Completed;
    public int MapsDone => State.MapsDone;

    public void SetRunning(bool running)
    {
        lock (_lock)
        {
            if (Running != running)
            {
                logger.Info($"[SAIN SimLab] rotation {(running ? "started" : "stopped")} from the web page");
            }
            Running = running;
            if (running && (string.IsNullOrEmpty(State.RunId) || State.Completed || FreshRunOnStart))
            {
                MarkStaleRunning("new run started"); // an old map left 'running' by a closed game
                NewRun(); // a finished cycle or a restarted game is not continued - a new run from the first map
                logger.Info($"[SAIN SimLab] new run {State.RunId}");
            }
            if (running)
            {
                FreshRunOnStart = false;
            }
            if (running)
            {
                State.MapsDone = 0;
                State.Completed = false;
                SaveState();
            }
        }
    }

    public void SetStep(int step)
    {
        lock (_lock)
        {
            int count = Math.Max(1, EnabledRotation().Count);
            State.Step = ((step % count) + count) % count;
            SaveState();
        }
    }

    /// <summary>Starts a new run record (the analysis groups maps by run).</summary>
    public string NewRun()
    {
        lock (_lock)
        {
            State.RunId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            State.Step = 0;
            FreshRunOnStart = false;
            SaveState();
            var run = new SimRunRecord { RunId = State.RunId, Started = DateTime.Now, Updated = DateTime.Now, Preset = ArmedPreset };
            WriteJson(RunPath(run.RunId), run);
            return State.RunId;
        }
    }

    public SimPlan Hello(SimHello hello)
    {
        lock (_lock)
        {
            bool wasArmed = Armed;
            Armed = hello?.Armed == true;
            ArmedPreset = hello?.Preset ?? string.Empty;
            LastHello = DateTime.Now;
            if (Armed != wasArmed)
            {
                logger.Info($"[SAIN SimLab] {(Armed ? "armed" : "disarmed")} by client ({hello?.Reason}, preset '{ArmedPreset}')");
            }
            if (hello?.Reason == "start")
            {
                FreshRunOnStart = true;
            }
            if (hello?.Reason == "start" && Running)
            {
                Running = false; // game (re)started: wait for the start button again
                logger.Info("[SAIN SimLab] game started - rotation waits for the start button on /sain/sim");
            }
            if (Armed && hello?.Reason == "menu")
            {
                MarkStaleRunning("main menu reached without an end report");
            }
            return BuildPlan();
        }
    }

    private SimPlan BuildPlan()
    {
        if (Armed && string.IsNullOrEmpty(State.RunId))
        {
            NewRun(); // lock is re-entrant
        }
        var rotation = EnabledRotation();
        var plan = new SimPlan
        {
            Armed = Armed,
            Paused = !Running,
            AutoRotate = Config.AutoRotate,
            RunId = State.RunId,
            GapSeconds = Config.GapSeconds,
            CleanMemory = Config.CleanMemoryBetweenMaps,
            ShowTimer = Config.ShowTimer,
            OriginalMaps = Config.OriginalMaps,
            DayOnly = Config.DayOnly,
            StepCount = rotation.Count,
            Completed = State.Completed,
            MapsDone = State.MapsDone,
        };
        if (rotation.Count == 0)
        {
            plan.Message = "순회에 켜진 맵이 없습니다 (/sain/sim에서 맵을 켜 주세요).";
            return plan;
        }
        int step = ((State.Step % rotation.Count) + rotation.Count) % rotation.Count;
        var entry = rotation[step];
        plan.Step = step;
        plan.NextMap = entry.Map;
        plan.NextMapName = SimLabDefaults.NameOf(entry.Map);
        plan.Minutes = entry.Minutes;
        plan.ScenarioName = ScenarioFor(entry.Map).Name;
        return plan;
    }

    public SimPlan Plan()
    {
        lock (_lock)
        {
            return BuildPlan();
        }
    }

    // ---------------------------------------------------------------- sim presets (user 2026-10-10)

    public SimPreset? FindPreset(string name)
    {
        return Config.Presets.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
    }

    /// <summary>
    /// zzap (2026-10-23) modded bot check: bot-db names of the types with a brain entry of their own (other mods' and the game's own factions),
    /// bosses left out - a faction squad is a leader plus escorts of the same role.
    /// </summary>
    private List<string> ModdedFactionRoles()
    {
        var types = presetGeneration
            .AllBotTypes()
            .Where(t => t.BrainsToApply is { Count: > 0 } || !string.IsNullOrEmpty(t.BaseBrain))
            .Where(t => !RoleFactions.StartsOnGameAI(t.WildSpawnType))
            .Select(t => (Key: t.BotDbKey ?? t.WildSpawnType.ToString(), t.Section))
            .Where(t => !t.Key.StartsWith("boss", StringComparison.OrdinalIgnoreCase))
            .ToList();
        // One mod's roles stay one side in the sim (Black Division doesn't fight Black Division); the section is the mod's group.
        SimLabFactions.ModdedFamilies = types
            .GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Section ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        return types.Select(t => t.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Copies a preset's lineup / pace / personality mix / mod item switch into the live settings and saves.</summary>
    public bool ApplyPreset(string name)
    {
        var preset = FindPreset(name);
        if (preset == null)
        {
            return false;
        }
        lock (_lock)
        {
            Config.Rotation = preset.Rotation.Select(CopyEntry).ToList();
            Config.MaxAliveBots = preset.MaxAliveBots;
            Config.SquadSizeMin = preset.SquadSizeMin;
            Config.SquadSizeMax = preset.SquadSizeMax;
            Config.RespawnSeconds = preset.RespawnSeconds;
            Config.Personalities = preset.Personalities ?? string.Empty;
            Config.NoModItemsInSim = preset.NoModItems;
            Config.DoorTestInSim = preset.DoorTest;
            Config.ModdedBotCheckInSim = preset.ModdedBotCheck;
            Config.ActivePreset = preset.Name;
            // a new lineup starts from its first map
            State.Step = 0;
            SaveConfig();
            SaveState();
        }
        logger.Info($"[SAIN SimLab] sim preset '{preset.Name}' applied");
        return true;
    }

    /// <summary>Saves the live settings as a (user) preset - replaces a user preset of the same name; built-in names are refused.</summary>
    public string? SaveAsPreset(string name, string purpose)
    {
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return Web.Services.WebText.T("이름이 비어 있습니다.", "The name is empty.");
        }
        lock (_lock)
        {
            var old = FindPreset(name);
            if (old is { BuiltIn: true })
            {
                return Web.Services.WebText.T("기본 프리셋과 같은 이름은 쓸 수 없습니다.", "A built-in preset already has that name.");
            }
            Config.Presets.RemoveAll(x => !x.BuiltIn && string.Equals(x.Name, name, StringComparison.Ordinal));
            Config.Presets.Add(new SimPreset
            {
                Name = name,
                Purpose = purpose ?? string.Empty,
                Rotation = Config.Rotation.Select(CopyEntry).ToList(),
                MaxAliveBots = Config.MaxAliveBots,
                SquadSizeMin = Config.SquadSizeMin,
                SquadSizeMax = Config.SquadSizeMax,
                RespawnSeconds = Config.RespawnSeconds,
                Personalities = Config.Personalities ?? string.Empty,
                NoModItems = Config.NoModItemsInSim,
                DoorTest = Config.DoorTestInSim,
                ModdedBotCheck = Config.ModdedBotCheckInSim,
            });
            Config.ActivePreset = name;
            SaveConfig();
        }
        return null;
    }

    public bool DeletePreset(string name)
    {
        lock (_lock)
        {
            int removed = Config.Presets.RemoveAll(x => !x.BuiltIn && string.Equals(x.Name, name, StringComparison.Ordinal));
            if (removed > 0 && Config.ActivePreset == name)
            {
                Config.ActivePreset = string.Empty;
            }
            SaveConfig();
            return removed > 0;
        }
    }

    /// <summary>The active preset's name, with "(수정됨)" when the live settings no longer match it; empty when none.</summary>
    public string ActivePresetLabel()
    {
        var preset = string.IsNullOrEmpty(Config.ActivePreset) ? null : FindPreset(Config.ActivePreset);
        if (preset == null)
        {
            return string.Empty;
        }
        return PresetMatches(preset) ? preset.Name : preset.Name + " (수정됨)";
    }

    /// <summary>The active preset (null when none) and whether the live settings were changed since it was applied.</summary>
    public (SimPreset? Preset, bool Modified) ActivePreset()
    {
        var preset = string.IsNullOrEmpty(Config.ActivePreset) ? null : FindPreset(Config.ActivePreset);
        return (preset, preset != null && !PresetMatches(preset));
    }

    private bool PresetMatches(SimPreset p)
    {
        if (p.MaxAliveBots != Config.MaxAliveBots || p.SquadSizeMin != Config.SquadSizeMin || p.SquadSizeMax != Config.SquadSizeMax
            || p.RespawnSeconds != Config.RespawnSeconds || p.NoModItems != Config.NoModItemsInSim
            || p.DoorTest != Config.DoorTestInSim
            || p.ModdedBotCheck != Config.ModdedBotCheckInSim
            || !string.Equals(p.Personalities ?? string.Empty, Config.Personalities ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            || p.Rotation.Count != Config.Rotation.Count)
        {
            return false;
        }
        for (int i = 0; i < p.Rotation.Count; i++)
        {
            var a = p.Rotation[i];
            var b = Config.Rotation[i];
            if (!string.Equals(a.Map, b.Map, StringComparison.OrdinalIgnoreCase) || a.Enabled != b.Enabled || Math.Abs(a.Minutes - b.Minutes) > 0.01f
                || a.MaxAliveBots != b.MaxAliveBots || a.RespawnSeconds != b.RespawnSeconds || a.SquadSizeMin != b.SquadSizeMin || a.SquadSizeMax != b.SquadSizeMax)
            {
                return false;
            }
        }
        return true;
    }

    private static SimMapEntry CopyEntry(SimMapEntry e)
    {
        return new SimMapEntry
        {
            Map = e.Map, Enabled = e.Enabled, Minutes = e.Minutes, MaxAliveBots = e.MaxAliveBots, RespawnSeconds = e.RespawnSeconds,
            SquadSizeMin = e.SquadSizeMin, SquadSizeMax = e.SquadSizeMax,
        };
    }

    /// <summary>
    /// Called right after APBS rolled its per-raid mod item list (/client/match/local/start, after SPT generated the raid and our
    /// raid setup ran): true = this is the sim raid and mod items are off, so the bridge empties the list.
    /// </summary>
    public bool BlockModItemsFor(string? location)
    {
        var raid = LastRaid;
        if (!Armed || !Config.NoModItemsInSim || raid == null || !raid.Applied || string.IsNullOrEmpty(location)
            || !string.Equals(location, raid.Map, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        raid.ModItemsBlocked = true;
        return true;
    }

    // ---------------------------------------------------------------- raid setup (called from the patch)

    public void ApplyToRaid(string name, LocationBase location)
    {
        if (!Armed || location == null)
        {
            return;
        }
        string map = (name ?? location.Id ?? string.Empty).ToLowerInvariant();
        if (IsExcluded(map))
        {
            logger.Info($"[SAIN SimLab] {map} is excluded - raid left as is");
            return;
        }
        if (!Running)
        {
            // zzap (user 2026-10-20: "stop does not stop the sim"): a raid started while the rotation is stopped is a normal raid.
            // Was: sim spawns applied to any raid while the sim preset was loaded. LastRaid is replaced so the client does not
            // pick up the previous map's setup.
            lock (_lock)
            {
                LastRaid = new SimRaidInfo { Applied = false, Stopped = true, Map = map, Note = "시뮬 정지 상태 — 일반 레이드" };
            }
            logger.Info($"[SAIN SimLab] {map}: sim stopped on the web page - normal raid, no sim setup");
            return;
        }
        lock (_lock)
        {
            try
            {
                LastRaid = Apply(map, location);
                if (Config.BlackoutOffInSim && SimLabBlackoutBridge.TurnOff() is bool wasDark)
                {
                    LastRaid.BlackoutOff = true;
                    LastRaid.BlackoutWasDark = wasDark;
                    if (wasDark || map.StartsWith("laboratory", StringComparison.OrdinalIgnoreCase))
                    {
                        logger.Info($"[SAIN SimLab] {map}: Blackout event off for this sim raid{(wasDark ? " (it had rolled dark)" : "")}");
                    }
                }
                if (Config.GravityOffInSim && SimLabGravityBridge.TurnOffForRaid(map))
                {
                    LastRaid.GravityOff = true;
                    logger.Info($"[SAIN SimLab] {map}: Gravity told to leave this sim raid to the game (its client gets an unmanaged raid)");
                }
                if (Config.AbpsOffInSim && SimLabAbpsBridge.TurnOffForRaid(map))
                {
                    LastRaid.AbpsOff = true;
                    logger.Info($"[SAIN SimLab] {map}: ABPS told to leave this sim raid alone (its game plugin spawns our PMC squads elsewhere or not at all)");
                }
                logger.Success(
                    $"[SAIN SimLab] {map}: '{LastRaid.ScenarioName}' A={LastRaid.SideA}@[{LastRaid.ZonesA}] B={LastRaid.SideB}@[{LastRaid.ZonesB}] "
                        + $"cap {LastRaid.MaxAliveBots}, {LastRaid.Minutes:0} min, removed {LastRaid.RemovedBossWaves} boss/PMC + {LastRaid.RemovedWaves} scav waves"
                );
                logger.Info(
                    $"[SAIN SimLab] {map}: zzap cross-check {(LastRaid.ZzapBehaviour ? "on" : "off")}, factions [{LastRaid.FactionRoles}] x{LastRaid.FactionWaves} share {LastRaid.FactionShare:0.00}, "
                        + $"boss {(string.IsNullOrEmpty(LastRaid.Boss) ? "none" : $"{LastRaid.Boss} +[{LastRaid.BossEscorts}] from {LastRaid.BossSource}")}, kept modded [{LastRaid.KeptModdedWaves}]"
                        + (string.IsNullOrEmpty(LastRaid.PresetDiffUncovered) ? "" : $", sim preset differs from zzap outside the reset sections: {LastRaid.PresetDiffUncovered}")
                );
            }
            catch (Exception ex)
            {
                logger.Error($"[SAIN SimLab] could not set up {map}: {ex}");
                LastRaid = new SimRaidInfo { Applied = false, Map = map, Note = "서버 설정 실패: " + ex.Message };
            }
        }
    }

    private SimRaidInfo Apply(string map, LocationBase location)
    {
        var scenario = ScenarioFor(map);
        float minutes = MinutesFor(map);
        var entry = Config.Rotation.FirstOrDefault(x => string.Equals(x.Map, map, StringComparison.OrdinalIgnoreCase));
        int cap = entry?.MaxAliveBots > 0 ? entry.MaxAliveBots : Config.MaxAliveBots;
        int respawn = entry?.RespawnSeconds > 0 ? entry.RespawnSeconds : Config.RespawnSeconds;
        int squadMin = entry?.SquadSizeMin > 0 ? entry.SquadSizeMin : Config.SquadSizeMin;
        int squadMax = Math.Max(squadMin, entry?.SquadSizeMax > 0 ? entry.SquadSizeMax : Config.SquadSizeMax);
        var info = new SimRaidInfo
        {
            Applied = true,
            RunId = State.RunId,
            Map = map,
            MapName = SimLabDefaults.NameOf(map),
            ScenarioName = scenario.Name,
            Focus = scenario.Focus,
            Minutes = minutes,
            Spectator = Config.Spectator,
            ShowTimer = Config.ShowTimer,
            RemoveOtherSpawns = Config.RemoveOtherSpawns,
            MaxAliveBots = cap,
            SquadSizeMin = squadMin,
            SquadSizeMax = squadMax,
            RespawnSeconds = respawn,
            ZonesA = scenario.ZonesA ?? string.Empty,
            ZonesB = scenario.ZonesB ?? string.Empty,
            SideA = string.IsNullOrEmpty(scenario.SideA) ? "pmcUSEC" : scenario.SideA,
            SideB = string.IsNullOrEmpty(scenario.SideB) ? "pmcBEAR" : scenario.SideB,
            ReserveTimeBase = RESERVE_TIME_BASE,
            SimPreset = ActivePresetLabel(),
            Personalities = Config.Personalities ?? string.Empty,
            NoModItems = Config.NoModItemsInSim,
            DoorTest = Config.DoorTestInSim,
        };

        var zones = new HashSet<string>(
            (location.SpawnPointParams ?? []).Select(p => p.BotZoneName ?? string.Empty),
            StringComparer.OrdinalIgnoreCase
        );
        info.ZonesA = KeepKnownZones(info.ZonesA, zones, out string droppedA);
        info.ZonesB = KeepKnownZones(info.ZonesB, zones, out string droppedB);
        if (droppedA.Length + droppedB.Length > 0)
        {
            info.Note = $"맵에 없는 구역 무시: {droppedA} {droppedB}".Trim();
        }

        location.BossLocationSpawn ??= [];
        location.Waves ??= [];
        var keptModded = new List<BossLocationSpawn>();
        if (Config.RemoveOtherSpawns && Config.KeepModdedFactionWaves)
        {
            // remake5: modded factions (Black Division...) stay in the sim - forced on, into the sim zones when theirs isn't here.
            foreach (var w in location.BossLocationSpawn.Where(SimLabFactions.IsModdedWave))
            {
                bool zoneHere = SimLabFactions.Split(w.BossZone).Any(z => zones.Contains(z));
                keptModded.Add(w with { BossChance = 100, BossZone = zoneHere ? w.BossZone : info.ZonesA });
            }
        }
        if (Config.RemoveOtherSpawns)
        {
            info.RemovedBossWaves = location.BossLocationSpawn.Count - keptModded.Count;
            info.RemovedWaves = location.Waves.Count;
            location.BossLocationSpawn.Clear();
            location.BossLocationSpawn.AddRange(keptModded);
            location.Waves.Clear();
            // Vanilla non-wave scav refill (and ABPS's version of it reads the same fields): off.
            location.NewSpawn = false;
            location.OfflineNewSpawn = false;
            location.BotStop = 0;
            location.BotSpawnCountStep = 0;
            location.MinMaxBots = [];
        }

        int escortMin = Math.Max(0, squadMin - 1);
        int escortMax = Math.Max(escortMin, squadMax - 1);
        string escorts = string.Join(",", Enumerable.Range(escortMin, escortMax - escortMin + 1));
        for (int i = 0; i < RESERVE_WAVES_PER_SIDE * 2; i++)
        {
            bool sideA = i % 2 == 0;
            string role = sideA ? info.SideA : info.SideB;
            location.BossLocationSpawn.Add(
                new BossLocationSpawn
                {
                    BossChance = 100,
                    BossDifficulty = "normal",
                    BossEscortAmount = escorts,
                    BossEscortDifficulty = "normal",
                    BossEscortType = role,
                    BossName = role,
                    IsBossPlayer = false,
                    BossZone = sideA ? info.ZonesA : info.ZonesB,
                    IsRandomTimeSpawn = false,
                    ShowOnTarkovMap = false,
                    ShowOnTarkovMapPvE = false,
                    Time = RESERVE_TIME_BASE + i,
                    TriggerId = string.Empty,
                    TriggerName = string.Empty,
                    Delay = 0,
                    DependKarma = false,
                    DependKarmaPVE = false,
                    ForceSpawn = true,
                    IgnoreMaxBots = true,
                    Supports = null!,
                    SpawnMode = ["regular", "pve"],
                }
            );
        }
        info.ReserveWaves = RESERVE_WAVES_PER_SIDE * 2;

        // remake5 cross-check (user 2026-10-11): zzap behaviour values, faction squads, one random boss.
        info.ZzapBehaviour = Config.ZzapCrossCheck;
        try
        {
            SimLabFactions.AddFactionWaves(location, info, Config, escorts, Config.ModdedBotCheckInSim ? ModdedFactionRoles() : null, presetGeneration.HasBotData);
        }
        catch (Exception ex)
        {
            info.Note = (info.Note + " 팩션 분대 추가 실패: " + ex.Message).Trim();
        }
        try
        {
            SimLabFactions.AddBoss(locationTable, location, info, Config);
        }
        catch (Exception ex)
        {
            info.BossSource = "failed: " + ex.Message;
            info.Boss = string.Empty;
        }
        info.KeptModdedWaves = string.Join(",", keptModded.Select(w => $"{w.BossName}@{w.BossZone}"));
        info.ExpectedRoles = string.Join(",",
            new[] { info.SideA, info.SideB, info.FactionRoles, info.Boss, info.BossEscorts, string.Join(",", keptModded.Select(w => w.BossName)), string.Join(",", keptModded.Select(w => w.BossEscortType)) }
                .SelectMany(SimLabFactions.Split).Distinct(StringComparer.OrdinalIgnoreCase));
        if (Config.ZzapCrossCheck)
        {
            info.PresetDiffUncovered = SimLabFactions.UncoveredPresetDiff(
                Path.Combine(modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly()), "Presets"));
        }

        cap = Math.Max(cap, 2);
        location.BotMax = cap + squadMax;
        location.BotMaxPvE = cap + squadMax;
        location.MaxBotPerZone = Math.Max(location.MaxBotPerZone, cap); // 5.0: int? → int
        // Raid timer: the sim ends the raid itself after `minutes`; leave room so the game's own timer never runs out first.
        location.EscapeTimeLimit = minutes + 15;
        location.EscapeTimeLimitPVE = (int)Math.Ceiling(minutes + 15);

        if (Config.Spectator && Config.TeleportToArena)
        {
            PickSpectatorPoint(location, info);
        }
        FindArena(location, info, scenario.ArenaOnA);
        info.Leash = Config.ArenaLeash && info.HasArena;
        return info;
    }

    /// <summary>
    /// Arena = middle of side A's and side B's spawn points, radius covering both (for ORBIT's sim attractor). With
    /// <paramref name="onA"/> (a defended building) the center is side A's zone and the radius still reaches side B.
    /// </summary>
    private static void FindArena(LocationBase location, SimRaidInfo info, bool onA)
    {
        var points = (location.SpawnPointParams ?? []).ToList(); // 5.0: Position이 빈 값 없는 Vector3
        Vector3? Center(string zones)
        {
            var set = new HashSet<string>(zones.Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            if (set.Count == 0)
            {
                return null;
            }
            var inZone = points.Where(p => set.Contains(p.BotZoneName ?? string.Empty)).Select(p => p.Position).ToList();
            if (inZone.Count == 0)
            {
                return null;
            }
            return new Vector3(inZone.Average(v => v.X), 0f, inZone.Average(v => v.Z));
        }
        var a = Center(info.ZonesA);
        var b = Center(info.ZonesB);
        if (a == null && b == null)
        {
            return;
        }
        var ca = a ?? b!.Value;
        var cb = b ?? a!.Value;
        float dx = ca.X - cb.X;
        float dz = ca.Z - cb.Z;
        float span = MathF.Sqrt(dx * dx + dz * dz);
        info.HasArena = true;
        if (onA && a != null)
        {
            info.ArenaX = ca.X;
            info.ArenaZ = ca.Z;
            info.ArenaRadius = Math.Clamp(span + 40f, 80f, 450f);
            return;
        }
        info.ArenaX = (ca.X + cb.X) / 2f;
        info.ArenaZ = (ca.Z + cb.Z) / 2f;
        info.ArenaRadius = Math.Clamp(span / 2f + 60f, 80f, 450f);
    }

    private static string KeepKnownZones(string zones, HashSet<string> known, out string dropped)
    {
        var keep = new List<string>();
        var drop = new List<string>();
        foreach (string z in (zones ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            (known.Contains(z) ? keep : drop).Add(z);
        }
        dropped = string.Join(",", drop);
        return string.Join(",", keep);
    }

    /// <summary>Spectator stands on a spawn point of side A's zone (a point the game itself uses, so it is on the ground).</summary>
    private static void PickSpectatorPoint(LocationBase location, SimRaidInfo info)
    {
        var zonesA = new HashSet<string>(info.ZonesA.Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        var points = (location.SpawnPointParams ?? []).ToList(); // 5.0: Position이 빈 값 없는 Vector3
        var inZone = zonesA.Count == 0 ? points : points.Where(p => zonesA.Contains(p.BotZoneName ?? string.Empty)).ToList();
        if (inZone.Count == 0)
        {
            return;
        }
        var pick = inZone.FirstOrDefault(p => p.Categories != null && p.Categories.Contains("Player"))
            ?? inZone.FirstOrDefault(p => p.Categories != null && p.Categories.Contains("Bot"))
            ?? inZone[0];
        var pos = pick.Position; // 5.0: Vector3? → Vector3
        info.HasSpectatorPos = true;
        info.SpectatorX = pos.X;
        info.SpectatorY = pos.Y + 0.3f;
        info.SpectatorZ = pos.Z;
    }

    // ---------------------------------------------------------------- reports

    public string RunPath(string runId)
    {
        return Path.Combine(RunsDir, JsonFileStoreUtil.SanitizeFileName(runId) + ".json");
    }

    public SimRunRecord? LoadRun(string runId)
    {
        lock (_lock)
        {
            return ReadJson<SimRunRecord>(RunPath(runId));
        }
    }

    public List<SimRunRecord> ListRuns()
    {
        lock (_lock)
        {
            var list = new List<SimRunRecord>();
            if (!Directory.Exists(RunsDir))
            {
                return list;
            }
            foreach (string file in Directory.GetFiles(RunsDir, "*.json"))
            {
                var run = ReadJson<SimRunRecord>(file);
                if (run != null)
                {
                    list.Add(run);
                }
            }
            return list.OrderByDescending(x => x.Started).ToList();
        }
    }

    public bool DeleteRun(string runId)
    {
        lock (_lock)
        {
            string path = RunPath(runId);
            if (!File.Exists(path))
            {
                return false;
            }
            File.Delete(path);
            return true;
        }
    }

    /// <summary>
    /// The game's SAIN-zzap data folder on this PC (BepInEx/config/SAIN-zzap), found from the server's own folder
    /// (&lt;game&gt;/SPT_Runtime is the server, &lt;game&gt;/BepInEx the client). Null when it isn't there.
    /// </summary>
    public string? ClientDataDir()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            try
            {
                var dir = new DirectoryInfo(start);
                for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "BepInEx", "config", "SAIN-zzap");
                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
            }
        }
        return null;
    }

    /// <summary>
    /// Bulk delete (user 2026-10-09: "old data piles up"). Server run records + summaries; optionally the PC's sim files and raid
    /// journals. The run being played right now and files the game still has open are kept. Returns (deleted, kept/failed).
    /// </summary>
    public (int Deleted, int Kept) DeleteAll(bool serverRuns, bool pcSimFiles, bool journals)
    {
        int deleted = 0;
        int kept = 0;
        lock (_lock)
        {
            if (serverRuns && Directory.Exists(RunsDir))
            {
                foreach (string file in Directory.GetFiles(RunsDir))
                {
                    if (Running && !string.IsNullOrEmpty(State.RunId) && Path.GetFileName(file).StartsWith(State.RunId, StringComparison.Ordinal))
                    {
                        kept++;
                        continue;
                    }
                    TryDelete(file, ref deleted, ref kept);
                }
                if (!Running)
                {
                    State.RunId = string.Empty;
                    State.Step = 0;
                    SaveState();
                }
            }
            string? client = ClientDataDir();
            if (client != null)
            {
                if (pcSimFiles && Directory.Exists(Path.Combine(client, "SimLab")))
                {
                    foreach (string file in Directory.GetFiles(Path.Combine(client, "SimLab"), "*.jsonl"))
                    {
                        TryDelete(file, ref deleted, ref kept);
                    }
                }
                if (journals && Directory.Exists(Path.Combine(client, "Journal")))
                {
                    foreach (string file in Directory.GetFiles(Path.Combine(client, "Journal")))
                    {
                        TryDelete(file, ref deleted, ref kept);
                    }
                }
            }
        }
        logger.Info($"[SAIN SimLab] bulk delete: {deleted} files deleted, {kept} kept (in use / current run)");
        return (deleted, kept);
    }

    private static void TryDelete(string file, ref int deleted, ref int kept)
    {
        try
        {
            File.Delete(file);
            deleted++;
        }
        catch
        {
            kept++; // still open by the game (current journal) or read-only
        }
    }

    public void Beat(SimBeat beat)
    {
        if (beat == null)
        {
            return;
        }
        lock (_lock)
        {
            LastBeat = beat;
            LastBeatAt = DateTime.Now;
            string runId = string.IsNullOrEmpty(beat.RunId) ? State.RunId : beat.RunId;
            if (string.IsNullOrEmpty(runId))
            {
                return;
            }
            string path = RunPath(runId);
            var run = ReadJson<SimRunRecord>(path) ?? new SimRunRecord { RunId = runId, Started = DateTime.Now };
            run.Updated = DateTime.Now;
            run.Preset = beat.Preset ?? run.Preset;
            run.Build = beat.Build ?? run.Build;

            var record = run.Maps.LastOrDefault();
            bool sameMap = record != null && string.Equals(record.Map, beat.Map, StringComparison.OrdinalIgnoreCase);
            // "recovered" = the client found its own sim file without an end line: it belongs to the last record of that map.
            bool needNew = beat.Kind == "recovered" ? !sameMap : beat.Kind == "start" || !sameMap || record!.Status != "running";
            if (needNew)
            {
                if (record != null && record.Status == "running")
                {
                    record.Status = "interrupted";
                    record.Ended = record.Updated;
                }
                var scenario = ScenarioFor(beat.Map ?? string.Empty);
                bool fromLastRaid = LastRaid != null && string.Equals(LastRaid.Map, beat.Map, StringComparison.OrdinalIgnoreCase);
                record = new SimMapRecord
                {
                    Index = run.Maps.Count,
                    Map = beat.Map ?? string.Empty,
                    MapName = SimLabDefaults.NameOf(beat.Map ?? string.Empty),
                    Scenario = fromLastRaid ? LastRaid!.ScenarioName : scenario.Name,
                    Focus = scenario.Focus,
                    Watch = scenario.Watch,
                    Started = DateTime.Now,
                    PlannedMinutes = beat.PlannedSeconds / 60f,
                    Raid = fromLastRaid ? LastRaid : null,
                };
                run.Maps.Add(record);
            }

            record!.Updated = DateTime.Now;
            if (beat.Kind == "recovered")
            {
                // A late copy of the last state from the client's own file: keep the richer one.
                if (record.Last == null || beat.RaidSeconds >= record.Last.RaidSeconds)
                {
                    record.Last = beat;
                }
                record.Status = "interrupted";
                record.Ended ??= DateTime.Now;
            }
            else
            {
                record.Last = beat;
            }
            if (beat.Kind is "beat" or "end" or "start")
            {
                record.Samples.Add(new SimSample
                {
                    T = beat.RaidSeconds,
                    Alive = beat.AliveBots,
                    Deaths = beat.BotDeaths,
                    Fps = beat.Fps,
                    Mono = beat.MonoUsedMB,
                    Errors = beat.Errors?.Where(e => !SimLabAnalyzer.IsOtherModLoadWarning(e)).Sum(e => e.Count) ?? 0,
                });
                if (record.Samples.Count > MAX_SAMPLES)
                {
                    record.Samples.RemoveAt(0);
                }
            }
            if (beat.Kind == "end")
            {
                record.Ended = DateTime.Now;
                bool timeUp = beat.EndReason == "timeUp";
                // "gameClosed" = Alt+F4 / window closed mid-map: the client managed one last report on the way out.
                record.Status = timeUp ? "done" : beat.EndReason == "gameClosed" ? "interrupted" : "ended";
                if (timeUp && Config.AutoRotate && runId == State.RunId)
                {
                    var rotation = EnabledRotation();
                    int index = rotation.FindIndex(x => string.Equals(x.Map, beat.Map, StringComparison.OrdinalIgnoreCase));
                    int count = Math.Max(1, rotation.Count);
                    State.Step = index >= 0 ? (index + 1) % count : (State.Step + 1) % count;
                    State.MapsDone++;
                    if (Config.StopAfterOneCycle && State.MapsDone >= rotation.Count)
                    {
                        Running = false;
                        State.Completed = true;
                        State.Step = 0;
                        logger.Success($"[SAIN SimLab] run {runId}: one full rotation done ({State.MapsDone} maps) - rotation stopped");
                    }
                    SaveState();
                }
            }
            WriteJson(path, run);
        }
    }

    /// <summary>The client is in the main menu but the last map never reported its end (Alt+F4, crash, closed by hand).</summary>
    private void MarkStaleRunning(string why)
    {
        if (string.IsNullOrEmpty(State.RunId))
        {
            return;
        }
        string path = RunPath(State.RunId);
        var run = ReadJson<SimRunRecord>(path);
        var record = run?.Maps.LastOrDefault();
        if (run == null || record == null || record.Status != "running")
        {
            return;
        }
        record.Status = "interrupted";
        record.Ended = record.Updated;
        record.Last ??= new SimBeat();
        record.Last.Notes ??= [];
        record.Last.Notes.Add($"서버 판단: {why} (마지막 보고 {record.Updated:HH:mm:ss})");
        WriteJson(path, run);
        logger.Warning($"[SAIN SimLab] {record.Map} marked interrupted: {why}");
    }

    // ---------------------------------------------------------------- json

    private T? ReadJson<T>(string path)
        where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            return SAINJsonUtil.Deserialize<T>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] could not read {path}: {ex.Message}");
            return null;
        }
    }

    private void WriteJson(string path, object value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, SAINJsonUtil.Serialize(value));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            logger.Warning($"[SAIN SimLab] could not write {path}: {ex.Message}");
        }
    }
}
