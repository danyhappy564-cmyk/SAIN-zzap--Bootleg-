using SAIN.Helpers;
using System;
using System.Collections.Generic;
using EFT;
using Newtonsoft.Json;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Extensions;
using SAIN.Preset.Server;
using SAIN.Preset.Shared.Enums;
using UnityEngine;

namespace SAIN.Components.BotController;

public class BotSpawnController : BotManagerBase
{
    public event Action<BotComponent> OnBotAdded;

    public event Action<BotComponent> OnBotRemoved;

    public BotSpawnController(BotManagerComponent botController)
        : base(botController)
    {
        Instance = this;
        GameWorldComponent.Instance.PlayerTracker.OnPlayerRemoved += PlayerRemoved;
    }

    private void PlayerRemoved(string id, PlayerComponent player)
    {
        if (player.BotOwner != null)
        {
            RemoveBot(player.BotOwner);
        }
    }

    public static BotSpawnController Instance { get; private set; }

    /// <summary>zzap (2026-11-02): BotManagerComponent.OnDestroy - the static kept the old manager (and its GameWorld) in the menu.</summary>
    public static void ReleaseFor(BotManagerComponent owner)
    {
        if (Instance != null && Instance.BotController == owner)
        {
            Instance = null;
        }
    }

    public Dictionary<string, BotComponent> BotDictionary { get; } = [];
    private static IReadOnlyList<WildSpawnType> StrictExclusionList { get; set; } = [];

    /// <summary>
    /// zzap: types that never get SAIN even when the server list can't be fetched (same as the server's
    /// DefaultBotTypes.StrictExclusionList). User 2026-10-11: with SAIN on, Zryachiy and his guards lost long-range
    /// accuracy/recognition and Lighthouse island got easy - they must stay vanilla EFT. Without this fallback a failed
    /// fetch (logged below) silently put them on SAIN.
    /// </summary>
    private static readonly ESainWildSpawnType[] AlwaysExcluded =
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

    public static void LoadExclusionList()
    {
        var list = new List<WildSpawnType>();
        foreach (var type in AlwaysExcluded)
        {
            list.Add(type.ToEft());
        }
        try
        {
            string json = ServerDataClient.GetBotTypeExclusions();
            var shared = JsonConvert.DeserializeObject<List<ESainWildSpawnType>>(json);
            if (shared != null)
            {
                foreach (var type in shared)
                {
                    WildSpawnType eft = type.ToEft();
                    if (!list.Contains(eft))
                    {
                        list.Add(eft);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"[SAIN] Failed to fetch bot exclusion list from the server: {ex.Message}");
        }
        StrictExclusionList = list.AsReadOnly();
        Logger.LogInfo($"[SAIN] Bot types kept vanilla (no SAIN): {string.Join(", ", list)}");
    }

    public static bool IsExcluded(WildSpawnType type)
    {
        for (int i = 0; i < StrictExclusionList.Count; i++)
        {
            if (StrictExclusionList[i] == type)
            {
                return true;
            }
        }
        return false;
    }

    public void ManualUpdate(float currentTime, float deltaTime)
    {
        if (Subscribed && GameEnding)
        {
            UnSubscribe();
        }
    }

    public bool GameEnding
    {
        get
        {
            var status = GameStatus;
            return status == GameStatus.Stopping || status == GameStatus.Stopped || status == GameStatus.SoftStopping;
        }
    }

    private GameStatus GameStatus
    {
        get
        {
            var botGame = BotController?.BotGame;
            if (botGame != null)
            {
                return botGame.Status;
            }
            return GameStatus.Starting;
        }
    }

    public void AddBot(BotOwner botOwner)
    {
        //Logger.LogDebug($"Checking {botOwner.name} for adding sain");
        PlayerComponent playerComponent = null;
        BotComponent botComponent = null;
        try
        {
            CheckExisting(botOwner);
            //Logger.LogDebug($"Checking {botOwner.name}...");
            playerComponent = botOwner.gameObject.GetComponent<PlayerComponent>();
            playerComponent.InitializeBotOwner(botOwner);

            //Logger.LogDebug($"Checking if {botOwner.name} excluded...");
            if (SAINEnableClass.IsSAINDisabledForBot(botOwner))
            {
                return;
            }

            //Logger.LogDebug($"Adding SAIN to {botOwner.name}...");
            botComponent = botOwner.gameObject.AddComponent<BotComponent>();
        }
        catch (Exception e)
        {
            Logger.LogError(e);
            return;
        }

        if (botComponent == null)
        {
#if DEBUG
            Logger.LogError($"Bot Component Null!");
#endif
            return;
        }
        if (playerComponent == null)
        {
            botComponent.Dispose();
#if DEBUG
            Logger.LogError($"Player Component Null!");
#endif
            return;
        }
        // When this botowner gets set to active is when we should initialize sain.
        botComponent.OnBotActivated += OnBotActivated;
        botComponent.ActivateIfBotActive(botOwner);
    }

    private void OnBotActivated(BotComponent bot)
    {
        bot.OnBotActivated -= OnBotActivated;

#if SPT5
        // EFT's own hearing off for a SAIN bot (see HearingSensorPatch).
        bot.BotOwner.HearingSensor?.Dispose();
#endif

        SAINBots.Add(bot);
        if (BotGroup1.Count < BotGroup2.Count)
        {
            BotGroup1.Add(bot);
        }
        else if (BotGroup1.Count > BotGroup2.Count)
        {
            BotGroup2.Add(bot);
        }
        else
        {
            BotGroup1.Add(bot);
        }

        BotDictionary.Add(bot.ProfileId, bot);
        bot.PlayerComponent.InitializeBotComponent(bot);
        bot.BotOwner.LeaveData.OnLeave += RemoveBot;
        OnBotAdded?.Invoke(bot);
    }

    public HashSet<BotComponent> BotGroup1 { get; } = [];
    public HashSet<BotComponent> BotGroup2 { get; } = [];

    public HashSet<BotOwner> VanillaBots { get; } = [];
    public HashSet<BotComponent> SAINBots { get; } = [];

    public void Subscribe(BotSpawner botSpawner)
    {
        if (!Subscribed)
        {
#if SPT5
            NativeEvents.Add<Il2CppSystem.Action<EFT.BotOwner>>(botSpawner, "OnBotRemoved", botSpawner.add_OnBotRemoved, RemoveBot);
#else
            botSpawner.OnBotRemoved += RemoveBot;
#endif
            Subscribed = true;
        }
    }

    public void UnSubscribe()
    {
        if (Subscribed && BotController?.BotSpawner != null)
        {
#if SPT5
            NativeEvents.Remove<Il2CppSystem.Action<EFT.BotOwner>>(BotController.BotSpawner, "OnBotRemoved", BotController.BotSpawner.remove_OnBotRemoved, RemoveBot);
#else
            BotController.BotSpawner.OnBotRemoved -= RemoveBot;
#endif
            Subscribed = false;
        }
    }

    /// <summary>
    /// zzap (2026-10-23, RAM cleaner leak scan): raid end. Only the dictionary was cleared before; the sets kept every bot still
    /// alive at the end (BotComponent -> BotOwner / Player) reachable through the static Instance until the next raid.
    /// </summary>
    public void ClearRaidLists()
    {
        BotDictionary.Clear();
        SAINBots.Clear();
        BotGroup1.Clear();
        BotGroup2.Clear();
        VanillaBots.Clear();
    }

    private bool Subscribed = false;

    public BotComponent GetSAIN(BotOwner botOwner)
    {
        return GetSAIN(botOwner?.ProfileId);
    }

    public BotComponent GetSAIN(string profileId)
    {
        if (!profileId.IsNullOrEmpty() && BotDictionary.TryGetValue(profileId, out BotComponent component))
        {
            return component;
        }
        return null;
    }

    private void CheckExisting(BotOwner botOwner)
    {
        string ProfileId = botOwner.ProfileId;
        if (BotDictionary.ContainsKey(ProfileId))
        {
#if DEBUG
            Logger.LogDebug($"{ProfileId} was already present in Bot Dictionary. Removing...");
#endif
            BotDictionary.Remove(ProfileId);
        }

        GameObject gameObject = botOwner.gameObject;
        // If somehow this bot already has components attached, destroy it.
        if (gameObject.TryGetComponent(out BotComponent botComponent))
        {
#if DEBUG
            Logger.LogDebug($"{ProfileId} already had a BotComponent attached. Destroying...");
#endif
            botComponent.Dispose();
        }
    }

    public void RemoveBot(BotOwner botOwner)
    {
        try
        {
            if (botOwner != null)
            {
                if (BotDictionary.TryGetValue(botOwner.ProfileId, out BotComponent botComponent))
                {
                    OnBotRemoved?.Invoke(botComponent);
                    SAINBots.Remove(botComponent);
                    BotGroup1.Remove(botComponent);
                    BotGroup2.Remove(botComponent);
                    botComponent.Dispose();
                }
                BotDictionary.Remove(botOwner.ProfileId);
                if (botOwner.TryGetComponent(out BotComponent component) && botComponent != null)
                {
                    OnBotRemoved?.Invoke(botComponent);
                    SAINBots.Remove(botComponent);
                    BotGroup1.Remove(botComponent);
                    BotGroup2.Remove(botComponent);

                    component.Dispose();
                }
            }
            else
            {
#if DEBUG
                Logger.LogError("Bot is null, cannot dispose!");
#endif
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"Dispose Component Error: {ex}");
        }
    }
}
