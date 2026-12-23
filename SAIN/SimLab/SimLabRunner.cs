using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Bots;
using EFT.Communications;
using EFT.UI;
using HarmonyLib;
using JsonType;
using SAIN.Preset.Shared.SimLab;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SimLab;

/// <summary>
/// zzap SimLab: drives the map rotation. Lives on the SAIN plugin object for the whole game.
///   main menu  -> hello (arms the server, gets the next map) -> countdown -> starts that map's raid
///   in raid    -> spectator (god mode, bots ignore the player, moved next to side A), reserve squads called in as bots die,
///                 a full report every 10 s to the local file and every 60 s to the server, raid ended after its minutes
///   raid end   -> final report (GameWorld.Dispose prefix), result screens skipped, back to the menu
/// Costs one bool check per frame when the sim preset is not loaded.
/// </summary>
public sealed class SimLabRunner : MonoBehaviour
{
#if SPT5
    public SimLabRunner(System.IntPtr pointer)
        : base(pointer) { }
#endif

    // zzap fork (2026-10-18): in-game sim messages follow the F6 language switch (한/EN).
    private static string L(string korean, string english) => SAIN.Editor.EditorText.Korean ? korean : english;

    private const float TICK = 2f;
    private const float LOCAL_BEAT = 10f;
    private const float SERVER_BEAT = 60f;
    private const float START_TIMEOUT = 300f;
    private const float MENU_POLL = 10f;
    // zzap (user 2026-10-20: "stop did not stop it before the start"): the countdown asked the server only when it reached 0,
    // so a stop on the web page left the countdown running on screen. Ask every few seconds instead.
    private const float COUNTDOWN_POLL = 3f;
    // ... and during a sim raid the stop button did nothing at all (user picked: end the raid right away).
    private const float STOP_POLL = 5f;

    public static SimLabRunner Instance { get; private set; }

    private bool _lastActive;
    private bool _startHelloDone;

    // menu
    private float _handledMenuTime = -2f;
    private float _autoStartAt = -1f;
    private float _startRequestedAt = -1f;
    private string _autoStartMap;
    private float _nextCountdownNote;
    private float _nextPoll;
    private float _nextCountdownPoll;
    private float _nextStopPoll;
    private bool _menuHelloDone;
    private bool _pausedNoted;
    private float _lastRaidEnd = -1f;
    private volatile bool _startFailed;
    private bool _gapCleaned;

    // raid
    private int _worldId;
    private bool _inRaid;
    private bool _setupDone;
    private float _raidStart = -1f;
    private float _plannedSeconds;
    private string _map;
    private string _runId;
    private string _endReason;
    private bool _endRequested;
    private float _nextTick;
    private float _nextLocalBeat;
    private float _nextServerBeat;
    private Player _player;

    // spawns
    private readonly List<BossLocationSpawn> _reserveA = new();
    private readonly List<BossLocationSpawn> _reserveB = new();
    // remake5 cross-check: faction squads per side and the raid's boss wave (see SimLabFactions on the server)
    private readonly List<BossLocationSpawn> _factionA = new();
    private readonly List<BossLocationSpawn> _factionB = new();
    private BossLocationSpawn _bossWave;
    private float _firstSquadsAt = -1f;
    private float _bossCalledAt = -1f;
    private bool _bossSeen;
    private bool _bossMissNoted;
    private bool _bossSlowNoted;
    private int _factionCalled;
    private int _activated;
    private float _lastSpawn = -999f;
    private bool _nextIsA = true;
    private bool _reserveEmptyNoted;
    private float _waitingSince = -1f;
    private int _waitingAlive;
    private bool _firstSquadsPending;
    private bool _probeErrorLogged;
    private bool _waitingNoted;

    // stats
    private readonly Dictionary<string, string> _seenBots = new();
    private readonly Dictionary<string, int> _roles = new();
    private readonly List<string> _notes = new();
    private readonly List<string> _zzapChanges = new();
    private int _alive;
    private int _stalls;
    private int _fpsFrames;
    private float _fpsSince;
    private float _lastFps;
    private float _fpsMin;

    public void Awake()
    {
        Instance = this;
        Application.quitting += OnQuit;
    }

    public void OnDestroy()
    {
        Application.quitting -= OnQuit;
    }

    public void Update()
    {
        bool active = SimLab.Active;
        if (active != _lastActive || !_startHelloDone)
        {
            _lastActive = active;
            SayHello(_startHelloDone ? "preset" : "start");
        }
        if (!active && !_inRaid)
        {
            if (SimLabZzapCheck.Applied)
            {
                SimLabZzapCheck.Restore();
            }
            return;
        }
        try
        {
            var world = Singleton<GameWorld>.Instance;
            bool raidWorld = world != null && world.MainPlayer != null && !string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase);
            if (raidWorld)
            {
                RaidUpdate(world);
            }
            else if (active)
            {
                MenuUpdate();
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"[SimLab] update failed: {ex}");
        }
    }

    private void SayHello(string reason)
    {
        _startHelloDone = true;
        var plan = SimLab.Hello(reason);
        if (reason == "start" && SimLab.Active && plan != null)
        {
            SimLabFile.RecoverUnfinished();
        }
    }

    // ================================================================ main menu

    private void MenuUpdate()
    {
        float now = Time.realtimeSinceStartup;
        if (_startRequestedAt > 0f && now - _startRequestedAt > START_TIMEOUT)
        {
            _startRequestedAt = -1f;
            Notify(L($"[시뮬] {_autoStartMap} 자동 시작이 {START_TIMEOUT:0}초 안에 안 됐습니다. 직접 시작하거나 게임을 재시작해 주세요.", $"[Sim] {_autoStartMap} did not auto-start within {START_TIMEOUT:0} s. Start it yourself or restart the game."), true);
            Logger.LogError($"[SimLab] auto start of {_autoStartMap} did not reach a raid within {START_TIMEOUT:0}s");
        }
        if (SimLab.MenuReadyTime < 0f)
        {
            return; // main menu not loaded yet
        }
        if (SimLab.MenuReadyTime != _handledMenuTime)
        {
            // A new main menu visit (game start or back from a raid).
            _handledMenuTime = SimLab.MenuReadyTime;
            _startRequestedAt = -1f;
            _autoStartAt = -1f;
            _pausedNoted = false;
            _menuHelloDone = false;
            _nextPoll = 0f;
        }
        if (_startFailed)
        {
            _startFailed = false;
            _startRequestedAt = -1f;
            Notify(L("[시뮬] 자동 시작 실패 — LogOutput.log의 [SimLab] raid start failed 줄을 보내 주세요. 웹에서 '시뮬 정지'를 눌러 멈출 수 있습니다", "[Sim] Auto start failed - please send the [SimLab] raid start failed line of LogOutput.log. 'Stop sim' on the web page stops it"), true);
            _nextPoll = Time.realtimeSinceStartup + 60f; // don't hammer a failing start
        }
        if (_startRequestedAt > 0f)
        {
            return; // raid is loading
        }
        if (_autoStartAt >= 0f)
        {
            TickCountdown(now);
            return;
        }
        // Keep asking the server while waiting in the menu, so un-pausing / "next map" / a new run on the web page takes effect
        // without leaving the menu (field 2026-10-09: paused at the first menu visit, un-paused on the page, nothing started).
        if (now < _nextPoll)
        {
            return;
        }
        _nextPoll = now + MENU_POLL;
        var plan = SimLab.Hello(_menuHelloDone ? "poll" : "menu");
        _menuHelloDone = true;
        var settings = SimLab.Settings;
        if (plan == null || !plan.Armed || settings == null || !settings.AutoStart)
        {
            return;
        }
        if (plan.Paused)
        {
            if (plan.Completed && _completedNoted != plan.RunId)
            {
                // user 2026-10-10: say it when a cycle is over instead of looping forever (logs and RAM keep piling up)
                _completedNoted = plan.RunId;
                _pausedNoted = true;
                Notify(L($"[시뮬] 수고했습니다. 시뮬레이션 완료됨 ({plan.MapsDone}맵 한 바퀴, 실행 {plan.RunId}) — 결과는 웹 /sain/sim/analysis", $"[Sim] Well done - simulation complete ({plan.MapsDone} maps, run {plan.RunId}) - results on the web at /sain/sim/analysis"), false);
                ShowBanner(L($"수고했습니다. 시뮬레이션 완료됨 ({plan.MapsDone}맵)", $"Well done - simulation complete ({plan.MapsDone} maps)"));
                return;
            }
            if (!_pausedNoted)
            {
                _pausedNoted = true;
                Notify(L("[시뮬] 대기 중 — 웹 https://127.0.0.1:6969/sain/sim 에서 '시뮬 시작'을 누르면 시작합니다", "[Sim] Waiting - press 'Start sim' on https://127.0.0.1:6969/sain/sim"), false);
            }
            return;
        }
        if (string.IsNullOrEmpty(plan.NextMap))
        {
            if (!_pausedNoted)
            {
                _pausedNoted = true;
                Notify(L("[시뮬] " + (plan.Message ?? "다음 맵 없음"), "[Sim] No map in the rotation is switched on (turn maps on at /sain/sim)."), true);
            }
            return;
        }
        _pausedNoted = false;
        // Gap between maps (user 2026-10-09: RAM has to come back in the main menu before the next map). Counted from the moment the
        // main menu finished loading after the raid, not from the raid's end - leaving a raid takes a different time on every map.
        float gapLeft = _lastRaidEnd > 0f ? plan.GapSeconds - (now - SimLab.MenuReadyTime) : 0f;
        float wait = Mathf.Max(Mathf.Max(5f, settings.AutoStartDelay), gapLeft);
        if (_lastRaidEnd > 0f && plan.CleanMemory && !_gapCleaned)
        {
            _gapCleaned = true;
            if (RamCleanerInstalled())
            {
                Logger.LogWarning("[SimLab] RAM cleaner mod installed - it already cleans after the raid, sim's own memory clean skipped");
            }
            else
            {
                CleanMemory();
            }
        }
        _autoStartMap = plan.NextMap;
        _autoStartAt = now + wait;
        _nextCountdownNote = 0f;
        _nextCountdownPoll = now + COUNTDOWN_POLL;
        Logger.LogWarning($"[SimLab] countdown {wait:0}s to {plan.NextMap} (gap left {Mathf.Max(0f, gapLeft):0}s)");
    }

    /// <summary>Between maps: unload what the last raid left and collect (EFT also collects on the way back; this is on top).</summary>
    private static void CleanMemory()
    {
        try
        {
            long before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024 * 1024);
            Resources.UnloadUnusedAssets();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long after = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024 * 1024);
            Logger.LogWarning($"[SimLab] memory clean between maps: mono used {before} -> {after} MB (GC mode {UnityEngine.Scripting.GarbageCollector.GCMode})");
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[SimLab] memory clean failed: {ex.Message}");
        }
    }

    private static bool RamCleanerInstalled()
    {
        try
        {
            return BepInEx.Bootstrap.Chainloader.PluginInfos.Values.Any(p =>
                p?.Metadata != null
                && (p.Metadata.GUID.IndexOf("RamCleaner", StringComparison.OrdinalIgnoreCase) >= 0
                    || p.Metadata.Name.IndexOf("RamCleaner", StringComparison.OrdinalIgnoreCase) >= 0
                    || p.Metadata.Name.IndexOf("RAM 클리너", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        catch
        {
            return false;
        }
    }

    // ================================================================ on-screen timer

    private GUIStyle _timerStyle;

    /// <summary>
    /// Remaining sim time at the top right (user 2026-10-09: "show it like a stopwatch", on by default, switch on the web page),
    /// and the countdown to the next map while waiting in the main menu.
    /// </summary>
    public void OnGUI()
    {
        if (!SimLab.Active)
        {
            return;
        }
        string text = null;
        if (_inRaid && _setupDone && SimLab.Raid != null && SimLab.Raid.ShowTimer)
        {
            float left = Mathf.Max(0f, _plannedSeconds - (Time.realtimeSinceStartup - _raidStart));
            var plan = SimLab.Plan;
            text = L($"시뮬 {SimLab.Raid.MapName}  남은 시간 {(int)(left / 60f):00}:{(int)(left % 60f):00}", $"Sim {SimLab.Raid.MapName}  time left {(int)(left / 60f):00}:{(int)(left % 60f):00}")
                + (plan != null && plan.StepCount > 0 ? $"  ({plan.Step + 1}/{plan.StepCount})" : string.Empty)
                + L($"\n봇 {_alive}명 · 분대 {_activated}", $"\nbots {_alive} · squads {_activated}");
        }
        else if (!_inRaid && _autoStartAt > 0f && SimLab.Plan?.ShowTimer != false)
        {
            float left = Mathf.Max(0f, _autoStartAt - Time.realtimeSinceStartup);
            text = L($"시뮬 다음 맵 {SimLab.Plan?.NextMapName ?? _autoStartMap}  {(int)(left / 60f):00}:{(int)(left % 60f):00} 뒤 시작", $"Sim next map {SimLab.Plan?.NextMapName ?? _autoStartMap}  starts in {(int)(left / 60f):00}:{(int)(left % 60f):00}");
        }
        else if (!_inRaid && _bannerText != null && Time.realtimeSinceStartup < _bannerUntil)
        {
            text = _bannerText;
        }
        if (text == null)
        {
            return;
        }
        _timerStyle ??= new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleRight, wordWrap = false };
        var size = _timerStyle.CalcSize(new GUIContent(text));
        var rect = new Rect(Screen.width - size.x - 20f, 10f, size.x + 10f, size.y + 6f);
        GUI.Box(rect, text, _timerStyle);
    }

    private void TickCountdown(float now)
    {
        float left = _autoStartAt - now;
        if (left > 0f && now >= _nextCountdownPoll)
        {
            _nextCountdownPoll = now + COUNTDOWN_POLL;
            var check = SimLab.Hello("poll"); // "poll": logged only when the plan changes
            if (check != null && (!check.Armed || check.Paused || !string.Equals(check.NextMap, _autoStartMap, StringComparison.OrdinalIgnoreCase)))
            {
                _autoStartAt = -1f;
                _nextPoll = 0f; // the menu poll takes over (waiting notice, or a new countdown for a changed map)
                Logger.LogWarning($"[SimLab] countdown to {_autoStartMap} cancelled (armed={check.Armed} paused={check.Paused} next={check.NextMap})");
                if (check.Paused)
                {
                    Notify(L("[시뮬] 웹에서 '시뮬 정지' — 다음 맵 시작을 취소했습니다", "[Sim] 'Stop sim' on the web page - next map cancelled"), false);
                }
                return;
            }
        }
        if (now >= _nextCountdownNote && left > 1f)
        {
            _nextCountdownNote = now + (left > 30f ? 15f : 5f);
            var plan = SimLab.Plan;
            Notify(L($"[시뮬] {left:0}초 후 {plan?.NextMapName ?? _autoStartMap} 시작 ({(plan?.Step ?? 0) + 1}/{plan?.StepCount}, {plan?.Minutes:0}분) — 멈추려면 웹 /sain/sim에서 '시뮬 정지'", $"[Sim] {plan?.NextMapName ?? _autoStartMap} starts in {left:0} s ({(plan?.Step ?? 0) + 1}/{plan?.StepCount}, {plan?.Minutes:0} min) - 'Stop sim' on /sain/sim stops it"), false);
        }
        if (left > 0f)
        {
            return;
        }
        _autoStartAt = -1f;
        // Paused or changed on the page during the countdown?
        var fresh = SimLab.Hello("countdown");
        if (fresh == null || !fresh.Armed || fresh.Paused || !SimLab.Active || !string.Equals(fresh.NextMap, _autoStartMap, StringComparison.OrdinalIgnoreCase))
        {
            Logger.LogWarning($"[SimLab] auto start cancelled (armed={fresh?.Armed} paused={fresh?.Paused} next={fresh?.NextMap}, was {_autoStartMap})");
            _nextPoll = 0f; // the menu poll starts a new countdown if the rotation still wants a map
            return;
        }
        StartRaid(_autoStartMap);
    }

    private void StartRaid(string map)
    {
        // Last safety check: only from a fully loaded main menu with no raid (or raid leftover) in the way.
        // (A preloaded hideout world is fine - only a raid world / raid game blocks.)
        var world = Singleton<GameWorld>.Instance;
        bool raidWorld = world != null && !string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase);
        bool raidGame = Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance);
        if (SimLab.MenuReadyTime < 0f || raidWorld || raidGame)
        {
            Logger.LogWarning($"[SimLab] start of {map} skipped: menu not ready (menuReady={SimLab.MenuReadyTime:0}, raidWorld={raidWorld}, raidGame={raidGame})");
            _nextPoll = 0f;
            return;
        }
        if (!TarkovApplication.Exist(out TarkovApplication app) || app.Session?.LocationSettings?.locations == null)
        {
            Logger.LogError("[SimLab] no TarkovApplication/session - cannot start a raid");
            return;
        }
        var location = app.Session.LocationSettings.locations.Values.FirstOrDefault(l => string.Equals(l.Id, map, StringComparison.OrdinalIgnoreCase));
        if (location == null)
        {
            Notify(L($"[시뮬] 맵 '{map}'을 찾지 못했습니다.", $"[Sim] Map '{map}' not found."), true);
            Logger.LogError($"[SimLab] location '{map}' not in the session's location list");
            return;
        }
        // Same settings the menu's Ready button ends with in PvE (MainMenuShowOperation: Local + IsPveOffline), PMC, current time.
        var raid = app._raidSettings;
        raid.Side = ESideType.Pmc;
        raid.SelectedLocation = location;
        raid.RaidMode = ERaidMode.Local;
        raid.IsPveOffline = true;
        raid.isInTransition = false;
        raid.SelectedDateTime = PickRaidTime(app, SimLab.Plan?.DayOnly != false, out float hour);
        SimLab.RaidHour = map.StartsWith("factory4", StringComparison.OrdinalIgnoreCase) ? (map.EndsWith("night", StringComparison.OrdinalIgnoreCase) ? 3.5f : 15.5f) : hour;
        raid.MetabolismDisabled = true;
        raid.BotSettings = new BotControllerSettings(false, EBotAmount.AsOnline); // same as BSG's own quick start (InternalStartGame)
        // Do NOT set _menuOperation.IsInSession here: its setter clears the menu's health controller, and
        // OnReadyToStartMatchingAsync -> MainMenuShowOperation.StoreProfile() reads it first (field 2026-10-09: NRE in StoreProfile).
        // The menu's own Ready path never sets it either - only reconnect and BSG's InternalStartGame do.
        try
        {
            // leak check: what is still alive from earlier raids once everything collectable is collected (menu, before loading)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
            SimLab.MenuMonoMB = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024 * 1024);
            Logger.LogWarning($"[SimLab] menu managed heap before {map}: {SimLab.MenuMonoMB} MB (after a full GC)");
        }
        catch (Exception ex)
        {
            SimLab.MenuMonoMB = -1;
            Logger.LogWarning($"[SimLab] menu heap not measured: {ex.Message}");
        }
        if (SimLab.Plan?.OriginalMaps != false)
        {
            // Must land before the raid's location is generated (MapVariants swaps the served map data at that point).
            string served = SimLab.ChooseOriginalVariant(location.Id);
            Logger.LogWarning($"[SimLab] MapVariants: asked for the original {location.Id}, server answered '{served ?? "error"}'");
        }
        _startRequestedAt = Time.realtimeSinceStartup;
        Logger.LogWarning(
            $"[SimLab] auto start: {map} ({location.Name}, id {location.Id}), side {raid.Side}, mode {raid.RaidMode}, pveOffline {raid.IsPveOffline}, run {SimLab.Plan?.RunId}"
        );
        Notify(L($"[시뮬] {SimLab.Plan?.NextMapName ?? map} 시작", $"[Sim] starting {SimLab.Plan?.NextMapName ?? map}"), false);
        try
        {
            var task = app.OnReadyToStartMatchingAsync();
            task.ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    Logger.LogError($"[SimLab] raid start failed: {t.Exception}");
                    _startFailed = true; // handled on the main thread (Notify needs it)
                }
                else
                {
                    Logger.LogWarning($"[SimLab] raid start call finished ({t.Status})");
                }
            });
        }
        catch (Exception ex)
        {
            _startRequestedAt = -1f;
            Notify(L($"[시뮬] 자동 시작 실패: {ex.Message}", $"[Sim] Auto start failed: {ex.Message}"), true);
            Logger.LogError($"[SimLab] raid start threw: {ex}");
        }
    }

    /// <summary>
    /// CURR is the in-game clock now, PAST the same minus 12 h (the menu's two time toggles). With "day only" the one closer to
    /// 13:00 is taken (user 2026-10-09: sometimes a night raid came up). Factory has fixed times (its night is its own map).
    /// </summary>
    private static EDateTime PickRaidTime(TarkovApplication app, bool dayOnly, out float hour)
    {
        hour = -1f;
        try
        {
#if SPT5
            DateTime now = app.Session.GetCurrentLocationTime.ToManaged(); // Il2CppSystem.DateTime in 1.3.5
#else
            DateTime now = app.Session.GetCurrentLocationTime;
#endif
            float curr = (float)now.TimeOfDay.TotalHours;
            float past = (curr + 12f) % 24f;
            bool pickPast = dayOnly && Mathf.Abs(past - 13f) < Mathf.Abs(curr - 13f);
            hour = pickPast ? past : curr;
            return pickPast ? EDateTime.PAST : EDateTime.CURR;
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[SimLab] raid clock not readable, current time used: {ex.Message}");
            return EDateTime.CURR;
        }
    }

    public static bool IsNight(float hour)
    {
        return hour >= 0f && (hour < 6f || hour >= 21f);
    }

    // ================================================================ raid

    private void RaidUpdate(GameWorld world)
    {
        if (world.GetInstanceID() != _worldId)
        {
            BeginRaid(world);
        }
        if (!_inRaid)
        {
            return;
        }
        float dt = Time.unscaledDeltaTime;
        if (dt > 1f && _setupDone)
        {
            _stalls++;
        }
        _fpsFrames++;
        float now = Time.realtimeSinceStartup;

        var game = Singleton<AbstractGame>.Instance;
        if (!_setupDone)
        {
            if (game == null || game.Status != GameStatus.Started)
            {
                return;
            }
            Setup(world);
            return;
        }

        float raidSeconds = now - _raidStart;
        SimLogListener.RaidSeconds = raidSeconds;
        if (now >= _nextTick)
        {
            _nextTick = now + TICK;
            Tick(world, now);
        }
        if (now >= _nextLocalBeat)
        {
            _nextLocalBeat = now + LOCAL_BEAT;
            if (!_endRequested)
            {
                UpdateFps(now); // the frames while the game unloads the raid are not raid frames
            }
#if SPT5
            SimLabHostilityLog.Tick(world, raidSeconds);
#endif
            var beat = BuildBeat("beat");
            SimLabFile.Write(beat);
            if (now >= _nextServerBeat)
            {
                _nextServerBeat = now + SERVER_BEAT;
                SimLab.PostInBackground("/sain/sim/beat", beat);
            }
        }
        if (!_endRequested && now >= _nextStopPoll)
        {
            _nextStopPoll = now + STOP_POLL;
            SimLab.PollStopInBackground();
        }
        if (!_endRequested && SimLab.StopSeen)
        {
            SimLab.StopSeen = false;
            _notes.Add($"웹에서 '시뮬 정지' — {raidSeconds / 60f:0.0}분에 레이드 끝냄");
            Notify(L("[시뮬] 웹에서 '시뮬 정지' — 레이드를 끝냅니다", "[Sim] 'Stop sim' on the web page - ending the raid"), false);
            EndRaid("stopped");
            return;
        }
        if (!_endRequested && raidSeconds >= _plannedSeconds)
        {
            EndRaid("timeUp");
        }
    }

    private void BeginRaid(GameWorld world)
    {
        _worldId = world.GetInstanceID();
#if SPT5
        SimLabHostilityLog.Reset();
#endif
        _inRaid = false;
        _setupDone = false;
        _startRequestedAt = -1f;
        _autoStartAt = -1f;
        SimLab.MenuReadyTime = -1f; // a raid world exists: the menu has to load again before anything starts
        if (!SimLab.Active)
        {
            return;
        }
        _inRaid = true;
        _map = (world.LocationId ?? "?").ToLowerInvariant();
        _endReason = null;
        _endRequested = false;
        _reserveA.Clear();
        _reserveB.Clear();
        _factionA.Clear();
        _factionB.Clear();
        _bossWave = null;
        _firstSquadsAt = -1f;
        _bossCalledAt = -1f;
        _bossSeen = false;
        _bossMissNoted = false;
        _bossSlowNoted = false;
        _factionCalled = 0;
        _zzapChanges.Clear();
        _activated = 0;
        _lastSpawn = -999f;
        _nextIsA = true;
        _reserveEmptyNoted = false;
        _waitingSince = -1f;
        _waitingNoted = false;
        _firstSquadsPending = false;
        _probeErrorLogged = false;
        _seenBots.Clear();
        _roles.Clear();
        _notes.Clear();
        _stalls = 0;
        _fpsMin = 0f;
        _lastFps = 0f;
        _player = world.MainPlayer;

        var info = SimLab.Post<SimRaidInfo>("/sain/sim/raid", new object());
        if (info != null && info.Stopped && string.Equals(info.Map, _map, StringComparison.OrdinalIgnoreCase))
        {
            // zzap (user 2026-10-20): started while the sim is stopped on the web page - a normal raid: no timer, no sim log,
            // no end at the sim time. Was: every raid with the sim preset loaded ran as a sim raid.
            _inRaid = false;
            SimLab.Raid = null;
            SimLabZzapCheck.Restore();
            Logger.LogWarning($"[SimLab] {_map}: sim stopped on the web page - normal raid");
            return;
        }
        SimLab.StopSeen = false;
        _nextStopPoll = 0f;
        if (info != null && info.Applied && string.Equals(info.Map, _map, StringComparison.OrdinalIgnoreCase))
        {
            SimLab.Raid = info;
        }
        else
        {
            SimLab.Raid = null;
            _notes.Add(
                info == null
                    ? "서버에서 시뮬 설정을 받지 못함 — 시뮬 스폰 없이 진행"
                    : $"이 레이드에는 시뮬 스폰이 적용되지 않음 (서버 마지막 적용 맵: {info.Map ?? "-"} {info.Note})"
            );
        }
        // remake5 cross-check: this raid plays on zzap's behaviour values (before any bot spawns - the journal's [Tactics] SETTINGS
        // lines, written at the first bot, then show what was really used).
        if (SimLab.Raid?.ZzapBehaviour == true)
        {
            _zzapChanges.AddRange(SimLabZzapCheck.Apply());
            if (TacticDiagnostics.LogOn)
            {
                RaidJournal.Line("[SimLab] zzap cross-check: " + string.Join(", ", _zzapChanges));
            }
        }
        else
        {
            SimLabZzapCheck.Restore();
        }
        // sim "door check" switch (a sim preset's, not the SAIN preset's): rams 100% + all-PMC GigaChad door tactics
        if (SimLab.Raid?.DoorTest == true)
        {
            var doorChanges = SimLabZzapCheck.ApplyDoorTest();
            _zzapChanges.AddRange(doorChanges);
            if (TacticDiagnostics.LogOn)
            {
                RaidJournal.Line("[SimLab] door check: " + (doorChanges.Count > 0 ? string.Join(", ", doorChanges) : "already on"));
            }
        }
        _runId = SimLab.Raid?.RunId ?? SimLab.Plan?.RunId;
        float minutes = SimLab.Raid?.Minutes ?? SimLab.Plan?.Minutes ?? 20f;
        if (minutes <= 0f)
        {
            minutes = 20f;
        }
        _plannedSeconds = minutes * 60f;
        Logger.LogWarning($"[SimLab] sim raid on {_map}: {(SimLab.Raid != null ? $"'{SimLab.Raid.ScenarioName}'" : "no sim setup")}, {minutes:0} min, run {_runId}");
    }

    private void Setup(GameWorld world)
    {
        _setupDone = true;
        float now = Time.realtimeSinceStartup;
        _raidStart = now;
        _nextTick = now + 1f;
        _nextLocalBeat = now + LOCAL_BEAT;
        _nextServerBeat = now + 20f; // first server report early: proves the map started
        _fpsSince = now;
        _fpsFrames = 0;
        _player = world.MainPlayer;
        var info = SimLab.Raid;

        SimLogListener.Attach();
        SimLogListener.Ending = false;
        SimLogListener.EndingErrors = 0;
        SimLabFile.Open(_runId, _map);

        if (info != null && info.Spectator && _player != null)
        {
            SimLab.SpectatorProfileId = _player.ProfileId;
            SimLab.SpectatorActive = true;
            ApplyGodMode();
            if (info.HasSpectatorPos)
            {
                try
                {
                    _player.Teleport(new Vector3(info.SpectatorX, info.SpectatorY, info.SpectatorZ), true);
                    _notes.Add($"관전 위치로 이동 ({info.SpectatorX:0},{info.SpectatorY:0},{info.SpectatorZ:0}) - A쪽 구역 [{info.ZonesA}]");
                }
                catch (Exception ex)
                {
                    _notes.Add("관전 위치 이동 실패: " + ex.Message);
                }
            }
            ForgetSpectator(world);
        }

        if (info != null)
        {
            var botGame = Singleton<IBotGame>.Instance;
            var spawner = botGame?.BotsController?.BotSpawner;
            if (spawner != null)
            {
                spawner.SetMaxBots(info.MaxAliveBots + Math.Max(1, info.SquadSizeMax));
            }
            if (info.RemoveOtherSpawns)
            {
                StopOtherScenarios();
            }
            SimLabProbe.Reset(info);
            SimLabLeash.Reset();
            SimLabAbpsSpawn.EnsurePatched();
            CollectReserves(info);
            // First squads wait until the game (and ABPS) can spawn - see TickFirstSquads.
            _firstSquadsPending = true;
        }

        var start = BuildBeat("start");
        SimLabFile.Write(start);
        SimLab.PostInBackground("/sain/sim/beat", start);
        Notify(L($"[시뮬] {SimLab.Raid?.MapName ?? _map}: {SimLab.Raid?.ScenarioName ?? "시뮬 스폰 없음"} — {_plannedSeconds / 60f:0}분", $"[Sim] {SimLab.Raid?.MapName ?? _map}: {SimLab.Raid?.ScenarioName ?? "no sim spawns"} - {_plannedSeconds / 60f:0} min"), false);
    }

    private void ApplyGodMode()
    {
        try
        {
            var health = _player?.ActiveHealthController;
            if (health == null)
            {
                return;
            }
            health.SetDamageCoeff(0f);
            health.RestoreFullHealth();
        }
        catch (Exception ex)
        {
            _notes.Add("무적 설정 실패: " + ex.Message);
        }
    }

    /// <summary>Bots that already listed the player as an enemy (before the AddEnemy patch could stop it) drop him.</summary>
    private void ForgetSpectator(GameWorld world)
    {
        if (!SimLab.SpectatorActive || _player == null)
        {
            return;
        }
        foreach (var p in world.AllAlivePlayersList)
        {
            if (p == null || !p.IsAI)
            {
                continue;
            }
            var group = p.AIData?.BotOwner?.BotsGroup;
            if (group != null && group.IsEnemy(_player))
            {
                group.RemoveEnemy(_player);
            }
        }
    }

    private void StopOtherScenarios()
    {
        if (!Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance, out var game))
        {
            return;
        }
#if SPT5
        try
        {
            game._nonWavesSpawnScenario?.Stop();
            game._wavesSpawnScenario?.Stop();
        }
        catch (Exception ex)
        {
            _notes.Add($"다른 스폰 정지 실패: {ex.Message}");
        }
#else
        foreach (string field in new[] { "_nonWavesSpawnScenario", "_wavesSpawnScenario" })
        {
            try
            {
                object scenario = AccessTools.Field(typeof(LocalGame), field)?.GetValue(game);
                AccessTools.Method(scenario?.GetType(), "Stop")?.Invoke(scenario, null);
            }
            catch (Exception ex)
            {
                _notes.Add($"{field} 정지 실패: {ex.Message}");
            }
        }
#endif
    }

    private void CollectReserves(SimRaidInfo info)
    {
        if (!Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance, out var game) || game.BossSpawnScenario?.BossSpawnWaves == null)
        {
            _notes.Add("예비 분대를 찾지 못함 (LocalGame/BossSpawnScenario 없음)");
            return;
        }
        float factionBase = info.FactionTimeBase > 0f ? info.FactionTimeBase : float.MaxValue;
        float bossTime = info.BossTime > 0f ? info.BossTime : float.MaxValue;
        float pmcLimit = Mathf.Min(factionBase, bossTime);
        foreach (var wave in game.BossSpawnScenario.BossSpawnWaves)
        {
            if (wave == null || wave.Time < info.ReserveTimeBase || wave.Activated)
            {
                continue;
            }
            if (wave.Time >= bossTime - 0.5f)
            {
                _bossWave ??= wave;
                continue;
            }
            if (wave.Time >= factionBase - 0.5f)
            {
                int f = Mathf.RoundToInt(wave.Time - factionBase);
                (f % 2 == 0 ? _factionA : _factionB).Add(wave);
                continue;
            }
            if (wave.Time >= pmcLimit)
            {
                continue;
            }
            int index = Mathf.RoundToInt(wave.Time - info.ReserveTimeBase);
            (index % 2 == 0 ? _reserveA : _reserveB).Add(wave);
        }
        _reserveA.Sort((a, b) => a.Time.CompareTo(b.Time));
        _reserveB.Sort((a, b) => a.Time.CompareTo(b.Time));
        _factionA.Sort((a, b) => a.Time.CompareTo(b.Time));
        _factionB.Sort((a, b) => a.Time.CompareTo(b.Time));
        string boss = _bossWave != null ? $"{_bossWave.BossName} (+{info.BossEscorts}, from {info.BossSource})" : string.IsNullOrEmpty(info.Boss) ? "none" : $"MISSING {info.Boss}";
        Logger.LogWarning($"[SimLab] faction squads: A {_factionA.Count}, B {_factionB.Count} [{info.FactionRoles}] share {info.FactionShare:0.00}; boss wave: {boss}; kept modded waves [{info.KeptModdedWaves}]");
        if (!string.IsNullOrEmpty(info.Boss) && _bossWave == null)
        {
            _notes.Add($"보스 웨이브({info.Boss})를 게임 보스 목록에서 못 찾음 — 다른 모드가 보스 웨이브를 바꿨을 수 있음");
            TacticDiagnostics.Count("sim.boss.waveMissing");
        }
        if (_reserveA.Count + _reserveB.Count == 0)
        {
            _notes.Add($"예비 분대 0개 (서버는 {info.ReserveWaves}개를 넣었다고 함) — 다른 모드가 보스 웨이브를 바꿨을 수 있음");
        }
        Logger.LogWarning($"[SimLab] reserve squads: A {_reserveA.Count}, B {_reserveB.Count}");
    }

    private void Tick(GameWorld world, float now)
    {
        if (SimLab.SpectatorActive)
        {
            ApplyGodMode();
        }
        int alive = 0;
        int aliveA = 0;
        int aliveB = 0;
        var info = SimLab.Raid;
        foreach (var p in world.AllAlivePlayersList)
        {
            if (p == null || !p.IsAI || p.Profile?.Info?.Settings == null)
            {
                continue;
            }
            alive++;
            string role = p.Profile.Info.Settings.Role.ToString();
            try
            {
                SimLabProbe.Sample(p, TICK);
            }
            catch (Exception ex)
            {
                // One bot's half-built state must not stop the tick: the tick also counts bots and calls the next squads.
                if (!_probeErrorLogged)
                {
                    _probeErrorLogged = true;
                    Logger.LogError($"[SimLab] probe failed on {p.ProfileId} (later ones not logged): {ex}");
                }
            }
            try
            {
                SimLabLeash.Check(p, role, info, now);
            }
            catch (Exception ex)
            {
                if (!_probeErrorLogged)
                {
                    _probeErrorLogged = true;
                    Logger.LogError($"[SimLab] leash failed on {p.ProfileId}: {ex}");
                }
            }
            if (!_seenBots.ContainsKey(p.ProfileId))
            {
                _seenBots[p.ProfileId] = role;
                SimLabProbe.OnNewBot(p, role, now - _raidStart);
                TacticDiagnostics.Count($"faction.{SimFaction.Of(p.Profile.Info.Settings.Role)}.spawned");
                if (info != null && !_bossSeen && !string.IsNullOrEmpty(info.Boss) && string.Equals(role, info.Boss, StringComparison.OrdinalIgnoreCase))
                {
                    _bossSeen = true;
                    float after = _bossCalledAt > 0f ? now - _bossCalledAt : -1f;
                    TacticDiagnostics.Count("sim.boss.seen");
                    if (_bossSlowNoted)
                    {
                        _notes.Add($"보스 {role}가 호출 {after:0}초 뒤 늦게 나옴 (동시 생존 상한 때문에 생성 대기였을 수 있음)");
                    }
                    Logger.LogWarning($"[SimLab] boss {role} spawned {(after >= 0f ? $"{after:0}s after the call" : "(not called by the sim)")}");
                    if (TacticDiagnostics.LogOn)
                    {
                        RaidJournal.Line($"[SimLab] boss {role} spawned at t={(now - _raidStart):0}s");
                    }
                }
                _roles.TryGetValue(role, out int count);
                _roles[role] = count + 1;
                var group = p.AIData?.BotOwner?.BotsGroup;
                if (SimLab.SpectatorActive && _player != null && group != null && group.IsEnemy(_player))
                {
                    group.RemoveEnemy(_player);
                }
            }
            if (info != null && info.SideA != info.SideB)
            {
                if (role == info.SideA)
                {
                    aliveA++;
                }
                else if (role == info.SideB)
                {
                    aliveB++;
                }
            }
        }
        _alive = alive;
        if (info == null || _endRequested)
        {
            return;
        }
        var spawner = Singleton<IBotGame>.Instance?.BotsController?.BotSpawner;
        if (_firstSquadsPending)
        {
            TickFirstSquads(spawner, now);
            return;
        }
        int total = spawner?.AllBotsWithDelayed ?? alive;
        NoteStuckSpawns(total, alive, now);
        TickBoss(info, now);
        int squad = Math.Max(1, info.SquadSizeMax);
        // 12-04 (user: "bots come in far too slowly", again): the old test was total + a full squad > MaxAliveBots, and a squad
        // takes 10-40 s to load mid-raid (bundles one at a time). With one squad loading, a 10-bot Factory stopped calling at 5
        // alive - the 12-04 induced run held 4-7 alive with calls 50-90 s apart instead of every 20 s. Now: call while alive +
        // loading is under the cap (the game's own cap is MaxAliveBots + a squad, see SetMaxBots) and at most two squads load.
        int loading = Math.Max(0, total - alive);
        if (total >= info.MaxAliveBots || loading >= 2 * squad || now - _lastSpawn < Math.Max(5f, info.RespawnSeconds))
        {
            return;
        }
        bool sideA = info.SideA != info.SideB ? (aliveA != aliveB ? aliveA < aliveB : _nextIsA) : _nextIsA;
        Spawn(sideA, now);
    }

    // The first two squads used to be called the moment the raid started (user 2026-10-09: "early Factory spawns don't work").
    // Then the game may still be loading bot profiles (BotSpawner.IsProfilesLoaded false: its boss spawner parks the wave in a
    // 20 s retry loop) and ABPS's group spawner may not be set up yet. So wait for both, 3 s at least, 60 s at most.
    private void TickFirstSquads(BotSpawner spawner, float now)
    {
        float waited = now - _raidStart;
        bool profiles = spawner?.IsProfilesLoaded == true;
        bool abps = SimLabAbpsSpawn.Ready;
        if (waited < 3f || (waited < 60f && !(profiles && abps)))
        {
            return;
        }
        _firstSquadsPending = false;
        _firstSquadsAt = now;
        Logger.LogWarning($"[SimLab] first squads after {waited:0}s (bot profiles loaded {profiles}, ABPS ready {abps})");
        if (SimLabBundleWarmup.LastNote != null)
        {
            _notes.Add($"로딩 화면 번들 미리 불러오기 — {SimLabBundleWarmup.LastNote}");
        }
        if (!(profiles && abps))
        {
            _notes.Add($"첫 분대를 60초 기다린 뒤 부름 (봇 프로필 준비 {profiles}, ABPS 준비 {abps})");
        }
        Spawn(true, now);
        Spawn(false, now);
    }

    // Squads the game counts as "being spawned" (AllBotsWithDelayed) that never appear block every later call (the cap counts
    // them). 2026-10-09: 2 squads called on Factory, 0 bots in 1 min, no error - ABPS had taken the PMC waves over.
    private void NoteStuckSpawns(int total, int alive, float now)
    {
        if (total <= alive)
        {
            _waitingSince = -1f;
            return;
        }
        // 12-04: with squads called every RespawnSeconds there is nearly always one on its way, so "total > alive for 45 s" also
        // fired while bots kept arriving. Stuck now means no new bot appeared in those 45 s.
        bool arrived = alive > _waitingAlive;
        _waitingAlive = alive;
        if (_waitingSince < 0f || arrived)
        {
            _waitingSince = now;
            return;
        }
        if (_waitingNoted || now - _waitingSince < 45f)
        {
            return;
        }
        _waitingNoted = true;
        string abps = (SimLab.Raid?.AbpsOff == true ? "ABPS는 서버가 끔" : "ABPS가 켜져 있으면 PMC 분대를 가로챔")
            + (SimLab.Raid?.GravityOff == true ? ", Gravity는 서버가 끔" : ", Gravity가 켜져 있으면 분대원을 자기 PMC 상한에 맞춰 자름");
        _notes.Add($"봇 {total - alive}명이 45초 넘게 생성 대기에서 안 나옴 (분대 호출 {_activated}, 살아 있는 봇 {alive}; {abps})");
        Logger.LogWarning($"[SimLab] {total - alive} bots stuck waiting to spawn for 45 s (squads called {_activated}, alive {alive}, abpsOff {SimLab.Raid?.AbpsOff}, gravityOff {SimLab.Raid?.GravityOff})");
    }

    // remake5: the raid's boss (with followers) is called once, BossDelaySeconds (60) after the first squads; the game's boss spawner
    // makes it (ABPS only takes PMC waves). Not seen 90 s after the call = logged + noted (2026-10-09 Customs: the vanilla spawner
    // can park waves in a 20 s retry loop).
    private void TickBoss(SimRaidInfo info, float now)
    {
        if (_bossWave == null || _firstSquadsAt < 0f)
        {
            return;
        }
        if (_bossCalledAt < 0f)
        {
            if (now - _firstSquadsAt < Mathf.Max(0f, info.BossDelay))
            {
                return;
            }
            _bossCalledAt = now;
            if (Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance, out var game) && game.BossSpawnScenario != null)
            {
                try
                {
                    game.BossSpawnScenario.ActivateWave(_bossWave);
                    TacticDiagnostics.Count("sim.boss.called");
                    Logger.LogWarning($"[SimLab] boss called: {_bossWave.BossName} in [{_bossWave.BossZone}] escorts '{info.BossEscorts}' (alive bots {_alive})");
                    if (TacticDiagnostics.LogOn)
                    {
                        RaidJournal.Line($"[SimLab] boss called: {_bossWave.BossName} +[{info.BossEscorts}] in [{_bossWave.BossZone}] at t={(now - _raidStart):0}s");
                    }
                }
                catch (Exception ex)
                {
                    TacticDiagnostics.Count("sim.boss.callFailed");
                    _notes.Add($"보스 호출 실패: {ex.Message}");
                    Logger.LogError($"[SimLab] boss ActivateWave failed: {ex}");
                }
            }
            return;
        }
        // 10/12 sim: the boss came 115 s after the call (the alive cap of 10 held the spawn queue) and the 90 s check
        // flagged it as a bad signal. 90 s now only counts as slow; not seen = 5 minutes.
        if (!_bossSeen && !_bossSlowNoted && now - _bossCalledAt > 90f)
        {
            _bossSlowNoted = true;
            TacticDiagnostics.Count("sim.boss.slow");
            Logger.LogWarning($"[SimLab] boss {info.Boss} not seen yet 90 s after the call (zone [{_bossWave.BossZone}]) - waiting up to 5 min");
        }
        if (!_bossSeen && !_bossMissNoted && now - _bossCalledAt > 300f)
        {
            _bossMissNoted = true;
            TacticDiagnostics.Count("sim.boss.notSeen");
            _notes.Add($"보스 {info.Boss}를 불렀지만 5분 안에 안 나옴 (구역 [{_bossWave.BossZone}], 템플릿 {info.BossSource}) — 게임 보스 생성기가 막혔거나 구역이 맞지 않음");
            Logger.LogWarning($"[SimLab] boss {info.Boss} not seen 5 min after the call (zone [{_bossWave.BossZone}], template {info.BossSource})");
        }
    }

    private void Spawn(bool sideA, float now)
    {
        var info = SimLab.Raid;
        var factions = sideA ? _factionA : _factionB;
        if (info != null && factions.Count > 0 && _firstSquadsAt > 0f && UnityEngine.Random.value < info.FactionShare)
        {
            var fw = factions[0];
            factions.RemoveAt(0);
            if (Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance, out var fgame) && fgame.BossSpawnScenario != null)
            {
                try
                {
                    fgame.BossSpawnScenario.ActivateWave(fw);
                    _activated++;
                    _factionCalled++;
                    _lastSpawn = now;
                    _nextIsA = !sideA;
                    TacticDiagnostics.Count($"sim.faction.called.{fw.BossName}");
                    Logger.LogWarning($"[SimLab] faction squad {_factionCalled}: {fw.BossName} x{fw.BossEscortAmount}+1 in [{fw.BossZone}] (alive bots {_alive})");
                    if (TacticDiagnostics.LogOn)
                    {
                        RaidJournal.Line($"[SimLab] faction squad: {fw.BossName} x{fw.BossEscortAmount}+1 in [{fw.BossZone}] (alive bots {_alive})");
                    }
                    return;
                }
                catch (Exception ex)
                {
                    TacticDiagnostics.Count("sim.faction.callFailed");
                    _notes.Add($"팩션 분대 호출 실패: {ex.Message}");
                }
            }
        }
        var list = sideA ? _reserveA : _reserveB;
        if (list.Count == 0)
        {
            list = sideA ? _reserveB : _reserveA;
        }
        if (list.Count == 0)
        {
            if (!_reserveEmptyNoted)
            {
                _reserveEmptyNoted = true;
                _notes.Add($"예비 분대를 다 씀 (t={(now - _raidStart) / 60f:0.0}분)");
            }
            return;
        }
        var wave = list[0];
        list.RemoveAt(0);
        _lastSpawn = now;
        _nextIsA = !sideA;
        if (!Il2.Is<LocalGame>(Singleton<AbstractGame>.Instance, out var game) || game.BossSpawnScenario == null)
        {
            return;
        }
        try
        {
            game.BossSpawnScenario.ActivateWave(wave);
            _activated++;
            var spawner = Singleton<IBotGame>.Instance?.BotsController?.BotSpawner;
            Logger.LogWarning($"[SimLab] squad {_activated}: {wave.BossName} x{wave.BossEscortAmount}+1 in [{wave.BossZone}] (alive bots {_alive}, spawner total {spawner?.AllBotsWithDelayed ?? -1}, abpsOff {SimLab.Raid?.AbpsOff}, gravityOff {SimLab.Raid?.GravityOff})");
            if (TacticDiagnostics.LogOn)
            {
                int loading = Math.Max(0, (spawner?.AllBotsWithDelayed ?? _alive) - _alive);
                RaidJournal.Line($"[SimLab] squad {_activated}: {wave.BossName} x{wave.BossEscortAmount}+1 in [{wave.BossZone}] (alive bots {_alive}, still loading {loading})");
            }
        }
        catch (Exception ex)
        {
            _notes.Add($"분대 호출 실패: {ex.Message}");
            Logger.LogError($"[SimLab] ActivateWave failed: {ex}");
        }
    }

    private void UpdateFps(float now)
    {
        float span = now - _fpsSince;
        if (span <= 0f)
        {
            return;
        }
        _lastFps = _fpsFrames / span;
        if (_fpsMin <= 0f || _lastFps < _fpsMin)
        {
            _fpsMin = _lastFps;
        }
        _fpsFrames = 0;
        _fpsSince = now;
    }

    private SimBeat BuildBeat(string kind)
    {
        var beat = new SimBeat
        {
            RunId = _runId,
            Map = _map,
            Kind = kind,
            RaidHour = SimLab.RaidHour,
            LeashTeleports = SimLabLeash.Teleports,
            MenuMonoMB = SimLab.MenuMonoMB,
            Night = IsNight(SimLab.RaidHour),
            ClientTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Build = SimLab.Build,
            Preset = SimLab.PresetName,
            JournalFile = RaidJournal.File,
            RaidSeconds = _raidStart > 0f ? Time.realtimeSinceStartup - _raidStart : 0f,
            PlannedSeconds = _plannedSeconds,
            EndReason = _endReason,
            AliveBots = _alive,
            SimWavesActivated = _activated,
            SimWavesLeft = _reserveA.Count + _reserveB.Count,
            BotsSeen = _seenBots.Count,
            Fps = _lastFps,
            FpsMin = _fpsMin,
            MonoUsedMB = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024 * 1024),
            Stalls = _stalls,
            SpawnedRoles = new Dictionary<string, int>(_roles),
            Notes = new List<string>(_notes),
            ZzapOverrides = new List<string>(_zzapChanges),
        };
        try
        {
            BattleStats.FillSim(beat);
            TacticDiagnostics.CopyCounts(beat.Counters);
            SimLabProbe.Fill(beat);
            SimLogListener.CopyTo(beat.Errors);
        }
        catch (Exception ex)
        {
            beat.Notes.Add("보고 만들기 일부 실패: " + ex.Message);
        }
        return beat;
    }

    private void EndRaid(string reason)
    {
        _endRequested = true;
        SimLogListener.Ending = true;
        _endReason = reason;
        try
        {
            if (!Il2.Is<BaseLocalGame<EftGamePlayerOwner>>(Singleton<AbstractGame>.Instance, out var game) || _player == null)
            {
                _notes.Add("레이드를 끝내지 못함 (게임 객체 없음)");
                return;
            }
            SimLab.SkipNextResults = true;
            Logger.LogWarning(reason == "stopped"
                ? $"[SimLab] {_map}: stopped on the web page - ending the raid"
                : $"[SimLab] {_map}: time is up ({_plannedSeconds / 60f:0} min) - ending the raid");
            game.Stop(_player.ProfileId, ExitStatus.Survived, null, 0f);
        }
        catch (Exception ex)
        {
            SimLab.SkipNextResults = false;
            _notes.Add("레이드 종료 실패: " + ex.Message);
            Logger.LogError($"[SimLab] ending the raid failed: {ex}");
        }
    }

    /// <summary>GameWorld.Dispose prefix (before SAIN's own raid-end saves clear the scoreboard): the final report.</summary>
    public static void OnRaidWorldDisposing()
    {
        Instance?.FinishRaid(null);
    }

    private void FinishRaid(string forcedReason)
    {
        if (!_inRaid)
        {
            return;
        }
        _inRaid = false;
        _lastRaidEnd = Time.realtimeSinceStartup;
        // The menu we waited in before this raid is gone: nothing may start until the main menu has loaded again
        // (OnApplicationLoaded), so the next map can never start while the game is still leaving this raid.
        SimLab.MenuReadyTime = -1f;
        _gapCleaned = false;
        try
        {
            if (_setupDone)
            {
                UpdateFps(Time.realtimeSinceStartup);
            }
            _endReason = forcedReason ?? _endReason ?? "raidEnded";
            if (SimLogListener.EndingErrors > 0)
            {
                _notes.Add($"레이드 종료 처리 중 게임 오류 {SimLogListener.EndingErrors}건 (게임이 레이드를 정리하는 과정, 집계에서 뺌)");
            }
            var beat = BuildBeat("end");
            SimLabFile.Close(beat);
            SimLab.Post<object>("/sain/sim/beat", beat);
            Logger.LogWarning($"[SimLab] {_map} finished ({_endReason}) after {beat.RaidSeconds / 60f:0.0} min: bots seen {beat.BotsSeen}, deaths {beat.BotDeaths}, errors {beat.Errors.Sum(e => e.Count)}");
        }
        catch (Exception ex)
        {
            Logger.LogError($"[SimLab] final report failed: {ex}");
        }
        finally
        {
            SimLogListener.Detach();
            SimLabProbe.Clear();
            SimLab.SpectatorActive = false;
            SimLab.Raid = null;
            SimLabZzapCheck.Restore();
            _reserveA.Clear();
            _reserveB.Clear();
            _factionA.Clear();
            _factionB.Clear();
            _bossWave = null;
            _player = null;
        }
    }

    private void OnQuit()
    {
        // Alt+F4 / closing the window mid-map: one last report on the way out (the local file already has the last 10 s).
        FinishRaid("gameClosed");
    }

    private string _completedNoted;
    private string _bannerText;
    private float _bannerUntil;

    /// <summary>Top-right box in the menu for a while (same place as the sim timer).</summary>
    private void ShowBanner(string text)
    {
        _bannerText = text;
        _bannerUntil = Time.realtimeSinceStartup + 120f;
    }

    private static void Notify(string message, bool warning)
    {
        try
        {
            NotificationManager.DisplayMessageNotification(
                message,
                ENotificationDurationType.Default,
                warning ? ENotificationIconType.Alert : ENotificationIconType.Default,
                warning ? Color.yellow : (Color?)null
            );
        }
        catch
        {
        }
        Logger.LogWarning("[SimLab] " + message);
    }
}
