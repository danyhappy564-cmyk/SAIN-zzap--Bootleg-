using SAIN.Helpers;
using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.EnvironmentEffect;
using SAIN.BotController.Classes;
using SAIN.Components.BotController;
using SAIN.Components.BotControllerSpace.Classes;
using UnityEngine;

namespace SAIN.Components;

public class BotManagerComponent : MonoBehaviour
{
#if SPT5
    public BotManagerComponent(System.IntPtr pointer)
        : base(pointer) { }
#endif

    public static BotManagerComponent Instance { get; private set; }

    public Dictionary<string, BotComponent> Bots
    {
        get { return BotSpawnController.Bots; }
    }

    public GameWorld GameWorld
    {
        get { return SAINGameWorld.GameWorld; }
    }

    public IBotGame BotGame
    {
        get { return Singleton<IBotGame>.Instance; }
    }

    public GlobalEventDispatcher BotEventHandler
    {
        get
        {
            if (_eventHandler == null)
            {
                _eventHandler = Singleton<GlobalEventDispatcher>.Instance;
                if (_eventHandler != null)
                {
                    GrenadeController.Subscribe(_eventHandler);
                }
            }
            return _eventHandler;
        }
    }

    private GlobalEventDispatcher _eventHandler;

    public GameWorldComponent SAINGameWorld { get; private set; }
    public BotsController DefaultController { get; set; }

    public BotSpawner BotSpawner
    {
        get { return _spawner; }
        set
        {
            BotSpawnController.Subscribe(value);
            _spawner = value;
        }
    }

    private BotSpawner _spawner;
    public GrenadeController GrenadeController { get; private set; }
    public BotJobsClass BotJobs { get; private set; }
    public BotExtractManager BotExtractManager { get; private set; }
    public TimeClass TimeVision { get; private set; }
    public SAINWeatherClass WeatherVision { get; private set; }
    public BotSpawnController BotSpawnController { get; private set; }
    public BotSquads BotSquads { get; private set; }
    public BotHearingClass BotHearing { get; private set; }
    public PlayerStyleRecorder PlayerStyle { get; private set; }

    public void PlayerEnviromentChanged(string profileID, IndoorTrigger trigger)
    {
        SAINGameWorld.PlayerTracker.GetPlayerComponent(profileID)?.AIData.PlayerLocation.UpdateEnvironment(trigger);
    }

    public void Activate(GameWorldComponent gameWorldComp)
    {
        Instance = this;
        SAINGameWorld = gameWorldComp;
        BotSpawnController = new BotSpawnController(this);
        BotExtractManager = new BotExtractManager(this);
        TimeVision = new TimeClass(this);
        WeatherVision = new SAINWeatherClass(this);
        BotSquads = new BotSquads(this);
        BotHearing = new BotHearingClass(this);
        SAIN.SAINComponent.Classes.Tactics.SoundWatch.Attach(BotHearing);
        SAIN.SAINComponent.Classes.Tactics.SquadGrenade.Clear();
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.Clear();
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.RoleOf = enemy =>
        {
            var settings = enemy?.EnemyPlayer?.Profile?.Info?.Settings;
            if (settings == null)
            {
                return (null, null);
            }
            SAIN.Preset.BotTypeDefinitions.BotTypes.TryGetValue(settings.Role, out var type);
            return (settings.Role.ToString(), type?.Section);
        };
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.RaidProgress = () =>
        {
            var timer = Comfort.Common.Singleton<EFT.AbstractGame>.Instance?.GameTimer;
#if SPT5
            // 1.3.5: Il2CppSystem.Nullable<Il2CppSystem.TimeSpan> - no pattern matching on it.
            var sessionTime = timer?.SessionTime;
            if (sessionTime == null || !sessionTime.HasValue || sessionTime.Value.TotalSeconds <= 0)
            {
                return null;
            }
            var duration = System.TimeSpan.FromTicks(sessionTime.Value.Ticks);
            if (duration.TotalSeconds <= 0)
#else
            if (timer?.SessionTime is not System.TimeSpan duration || duration.TotalSeconds <= 0)
#endif
            {
                return null;
            }
            return (float)(timer.PastTime.TotalSeconds / duration.TotalSeconds);
        };
        SAIN.SAINComponent.Classes.Tactics.RepeatedPeek.Clear();
        SAIN.SAINComponent.Classes.Tactics.SquadSiege.Clear();
        SAIN.SAINComponent.Classes.Tactics.SquadSiege.Map = new SAIN.SAINComponent.Classes.Tactics.SquadSiegeRooms();
        SAIN.SAINComponent.Classes.Tactics.MagazineRecovery.Clear();
        SAIN.SAINComponent.Classes.Tactics.MagazineRecovery.Picker = new SAIN.Patches.Shoot.MagazineLootPicker();
        BotJobs = new BotJobsClass(this);
        GrenadeController = new GrenadeController(this);
        PlayerStyle = new PlayerStyleRecorder(this);
#if SPT5
        NativeEvents.Add<Il2CppSystem.Action>(null, "OnDispose", GameWorld.add_OnDispose, Dispose);
#else
        GameWorld.OnDispose += Dispose;
#endif
    }

    public void ManualUpdate(float currentTime, float deltaTime)
    {
        BotSpawnController.ManualUpdate(currentTime, deltaTime);
        BotExtractManager.Update(currentTime, deltaTime);
        TimeVision.Update(currentTime, deltaTime);
        WeatherVision.Update(currentTime, deltaTime);
        BotSquads.Update(currentTime, deltaTime);
        PlayerStyle?.Update();
        SAIN.SAINComponent.Classes.Tactics.CorpseDecalRelease.Tick();
        SAIN.Patches.Generic.UnprocessedDeathRescue.Tick();

        HashSet<BotComponent> BotsArray = BotSpawnController.SAINBots;
        foreach (BotComponent BotComponent in BotsArray)
        {
            if (BotComponent == null)
            {
                continue;
            }

            // Guard per bot, not per loop. An unguarded foreach means one bot that throws
            // takes the tick away from every bot after it in the set - and a HashSet's
            // order is stable enough that it is the same bots starved every frame, for the
            // rest of the raid. The 2026-09-15 log had one fault repeating 2085 times in
            // seven minutes, so whatever sat behind it in this set was effectively never
            // ticked at all.
            try
            {
                BotComponent.ManualUpdate(currentTime, deltaTime);
            }
            catch (Exception error)
            {
                if (_reportedBotFaults.Add(BotComponent.GetInstanceID()))
                {
                    Logger.LogError(
                        $"SAIN bot '{BotComponent.name}' threw out of its tick - skipped for "
                        + $"this frame so the other bots still update. Reported once per bot. "
                        + $"{error}");
                }
            }
        }
    }

    private void Update()
    {
        // zzap: key recording needs every frame; the world tick path above is per frame too, but Unity's Update is the
        // one input is guaranteed to be current in.
        PlayerStyle?.PollKeys();
    }

    private void OnDestroy()
    {
        // zzap: last-chance save of the player style record if neither dispose path ran.
        PlayerStyle?.Dispose();
        SAIN.SAINComponent.Classes.Tactics.OwnGrenadeTracker.Clear();
        SAIN.SAINComponent.Classes.Mover.ReversedLeafUnjam.Clear();
        SAIN.SAINComponent.Classes.Mover.OpenLeafCarver.Clear();
        SAIN.SAINComponent.Classes.Tactics.AllocMeter.Clear();
        SAIN.SAINComponent.SubComponents.CoverFinder.SainBotCoverData.ClearDoorParts();
        SAIN.SAINComponent.Classes.Tactics.FireLaneGuard.Clear();
        SAIN.SAINComponent.Classes.Tactics.SquadStorm.Clear();
        SAIN.SAINComponent.Classes.Tactics.SquadSiege.Clear();
        SAIN.SAINComponent.Classes.Tactics.SquadSiege.Map = null;
        SAIN.SAINComponent.Classes.Tactics.RepeatedPeek.Clear();
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.Clear();
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.RoleOf = null;
        SAIN.SAINComponent.Classes.Tactics.EnemyRoles.RaidProgress = null;
        SAIN.SAINComponent.Classes.Tactics.SquadGrenade.Clear();
        SAIN.SAINComponent.Classes.Tactics.MagazineRecovery.Clear();
        SAIN.SAINComponent.Classes.Tactics.MagazineRecovery.Picker = null;
        SAIN.SAINComponent.Classes.Tactics.SquadCombatClass.ClearStatic();
        SAIN.SAINComponent.Classes.Tactics.LayerHandoff.Clear();
        SAIN.SAINComponent.Classes.Tactics.RetreatWeave.Clear();
        SAIN.SAINComponent.Classes.Tactics.HiddenEnemyUtility.Clear();
        SAIN.SAINComponent.Classes.Tactics.VisibleEnemyUtility.Clear();
        SAIN.SAINComponent.Classes.Tactics.ReloadUtility.Clear();
        SAIN.SAINComponent.Classes.Mover.DiamondStepper.ClearAll();
        SAIN.SAINComponent.Classes.Tactics.HealUtility.Clear();
        SAIN.SAINComponent.Classes.Tactics.LoadoutProfile.Clear();
        SAIN.SAINComponent.Classes.Tactics.FearModel.Clear();
        SAIN.SAINComponent.Classes.Tactics.BattleStats.Clear();
        SAIN.SAINComponent.Classes.Tactics.CorpseDecalRelease.Clear();
        SAIN.Patches.Generic.UnprocessedDeathRescue.Clear();
        SAIN.SAINComponent.Classes.Tactics.ThreatPicker.Clear();
        SAIN.SAINComponent.Classes.Tactics.SoundWatch.Detach(BotHearing);
        SAIN.SAINComponent.Classes.Tactics.RaidJournal.End("botManagerDestroyed");
        SAIN.Components.BotController.BotSpawnController.ReleaseFor(this);
        SAIN.Components.BotController.SAINWeatherClass.ReleaseFor(this);
        // zzap (2026-11-02): the static kept the last raid's manager -> SAINGameWorld -> GameWorld alive in the menu
        // until the next raid (RAM cleaner leak report). Only this instance clears it, so a newer raid's manager stays.
        if (Instance == this)
        {
            Instance = null;
        }
    }

    // Instance ids, so a bot is named once rather than once a frame.
    private readonly HashSet<int> _reportedBotFaults = [];

    public void Dispose()
    {
        try
        {
#if SPT5
            NativeEvents.Remove<Il2CppSystem.Action>(null, "OnDispose", GameWorld.remove_OnDispose, Dispose);
#else
            GameWorld.OnDispose -= Dispose;
#endif
            PlayerStyle?.Dispose();
            StopAllCoroutines();
            BotJobs.Dispose();
            BotSpawnController.UnSubscribe();

            if (BotEventHandler != null)
            {
                GrenadeController.UnSubscribe(BotEventHandler);
            }

            if (Bots != null && Bots.Count > 0)
            {
                foreach (var bot in Bots.Values)
                {
                    bot?.Dispose();
                }
            }

            Bots?.Clear();
            BotSquads?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.LogError($"Dispose SAIN BotController Error: {ex}");
        }

        // zzap (2026-10-23): apart from the block above, so one throwing bot dispose doesn't leave the raid's bots referenced.
        try
        {
            BotSpawnController?.ClearRaidLists();
        }
        catch (Exception ex)
        {
            Logger.LogError($"Dispose SAIN BotController lists Error: {ex}");
        }

        // zzap (2026-10-23, bot type settings redesign): this raid's spawned difficulties, saved in the background.
        try
        {
            SpawnDifficultyRecorder.FlushRaid(GameWorld?.LocationId);
        }
        catch (Exception ex)
        {
            Logger.LogError($"Dispose SAIN spawn difficulty record Error: {ex}");
        }

        Destroy(this);
    }

    public bool GetSAIN(BotOwner botOwner, out BotComponent bot)
    {
        bot = BotSpawnController.GetSAIN(botOwner);
        return bot != null;
    }
}
