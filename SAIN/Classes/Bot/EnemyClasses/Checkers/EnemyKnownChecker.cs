using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.Components.BotComponentSpace.Classes.EnemyClasses;

public class EnemyKnownChecker(EnemyData enemyData)
{
    private readonly Enemy Enemy = enemyData.Enemy;

    public void Init(BotComponent bot)
    {
        bot.BotActivation.BotActiveToggle.OnToggle += BotStateChanged;
    }

    public void TickEnemy(float currentTime, float forgetEnemyTime, bool botSearching)
    {
        _knownLastTick = ShallKnowEnemy(currentTime, forgetEnemyTime, botSearching);
        SetEnemyKnown(_knownLastTick, currentTime);
    }

    public void Dispose(BotComponent bot)
    {
        bot.BotActivation.BotActiveToggle.OnToggle -= BotStateChanged;
    }

    private void BotStateChanged(bool botActive)
    {
        if (!botActive)
        {
            _knownLastTick = false;
            SetEnemyKnown(false, Time.time);
        }
    }

    public void SetEnemyKnown(bool enemyKnown, float currentTime)
    {
        Enemy.Events.OnEnemyKnownChanged.CheckToggle(enemyKnown, currentTime);
    }

    private bool ShallKnowEnemy(float currentTime, float forgetEnemyTime, bool searching)
    {
        if (!Enemy.IsEnemyActive(Enemy))
        {
            return false;
        }

        var places = Enemy.KnownPlaces;
        if (places.LastKnownPlace == null)
        {
            //if (Enemy.EnemyKnown)
            //    Logger.LogDebug("enemy null lastknown");
            return false;
        }

        float timeSinceUpdate = currentTime - places.TimeLastKnownUpdated;

        //if (Enemy.EnemyKnown && Enemy.EnemyPlayer.IsYourPlayer)
        //    Logger.LogDebug($"timesince update [{timeSinceUpdate}]");

        if (timeSinceUpdate > LAST_KNOWN_TIME_UPDATE_UPPER_LIMIT)
        {
            //if (Enemy.EnemyKnown)
            //    Logger.LogDebug("enemy forgotten becuz update too long");

            return false;
        }

        // zzap (user 2026-10-20, 2nd sim 224327 mark #5: "it killed its enemy and just stands there"): Furiously99 searched
        // to the other enemy's last known spot, found nothing, and then had nothing left to do - push "nowhere to go",
        // search "already searched" - so it stood in place 19 s+ until the forget time (about a minute) ran out; the 1st
        // stage counted the same 826 times. A spot already searched and 20 s without news: he is gone, the fight is over
        // and the normal after-fight flow takes the bot. Seeing or hearing him again brings him straight back.
        if (timeSinceUpdate >= SEARCHED_GONE_AFTER && !Enemy.IsVisible
            && (places.LastKnownPlace.HasArrivedPersonal || places.LastKnownPlace.HasArrivedSquad))
        {
            if (Enemy.EnemyKnown) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("enemy.forgotSearched");
            return false;
        }

        // zzap (2026-11-29, from COMET by Chazut, MIT): a PMC idle in SeekCover on a contact it cannot reach, with no news for
        // Cover.ForgetUnreachableInCover seconds (45), lets him go (UnreachableContactWatch).
        if (_unreachable.Observe(currentTime, places.TimeLastKnownUpdated, Enemy.Bot.Position, IdleOnUnreachable(),
            SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.Cover?.ForgetUnreachableInCover ?? 0f))
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("enemy.forgotUnreachableInCover");
            return false;
        }

        // zzap 8.2 (from COMET 1.3.0 P09 by Chazut, MIT): on Reserve a PMC spent over five minutes in Search on an unvisited
        // contact 29 m away with a complete path and no search movement at all. Cover.ForgetUnstartedSearch seconds (45) of that
        // with the same evidence, spot and destination lets the contact go; seeing or hearing him again brings him back.
        bool neverStarted = SearchNeverStarted(places.LastKnownPlace);
        if (neverStarted && !_wasNeverStarted)
        {
            // Diagnostic only: how often the idle-search state begins, so a run without any forgetting still shows it was seen.
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("enemy.unstartedSearch.seen");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                    $"[UnstartedSearch] [{Enemy.Bot.name}] idle in Search on [{Enemy.EnemyName}] {Enemy.KnownPlaces.LastKnownPlace?.DistanceToBot:0}m (path complete, no search move)");
            }
        }
        _wasNeverStarted = neverStarted;
        if (_unstartedSearch.Observe(currentTime, places.TimeLastKnownUpdated, Enemy.Bot.Position, places.LastKnownPlace.Position,
            neverStarted,
            SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.Cover?.ForgetUnstartedSearch ?? 0f))
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("enemy.forgotUnstartedSearch");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat($"[UnstartedSearch] [{Enemy.Bot.name}] forgets [{Enemy.EnemyName}] - search never started");
            }
            return false;
        }

        // zzap 8.2 (from COMET 1.3.0 A14): a withdrawal that reached its cover, or an avoided contact, leaves an enemy out of sight
        // with no news for 1.5 s (ContactAvoidance.LetsGo).
        if (Enemy.Bot.Decision.Avoidance.LetsGo(Enemy.Bot, Enemy))
        {
            return false;
        }

        // zzap (SAIN 5.0.0-rc4, own fix by Fums): three scavs held cover for 4-6 minutes against a PMC 150 m off who never came closer,
        // because every glimpse of him started the forget time again.
        if (searching)
        {
            FarGivenUp = false;
        }
        else if (FarAndNotClosing(currentTime))
        {
            if (Enemy.EnemyKnown) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("enemy.forgotFar");
            return false;
        }

        if (timeSinceUpdate <= forgetEnemyTime)
        {
            return true;
        }

        if (searching && BotIsSearchingForMe())
        {
            return true;
        }

        //if (Enemy.EnemyKnown)
        //    Logger.LogDebug($"enemy forgotten. timesinceupdate: {timeSinceUpdate} forgetenemytime: {Bot.Info.ForgetEnemyTime}");

        return false;
    }

    private const float FAR_ENEMY_DISTANCE = 100f;
    private FarEnemyGiveUp _farGiveUp;
    private bool _knownLastTick;

    /// <summary>While set, new information about the enemy must not make him known: the next tick would only drop him again.</summary>
    internal bool FarGivenUp { get; private set; }

    /// <summary>For Cover.ForgetFarEnemy seconds in a row: over 100 m away, out of sight and not shooting at this bot.</summary>
    private bool FarAndNotClosing(float currentTime)
    {
        float giveUp = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.Cover?.ForgetFarEnemy ?? 0f;
        bool near = giveUp <= 0f || Enemy.RealDistance <= FAR_ENEMY_DISTANCE || Enemy.IsVisible || Enemy.Status.ShotAtMeRecently || Enemy.Status.ShotMeRecently;
        return FarGivenUp = _farGiveUp.ShallGiveUp(currentTime, _knownLastTick, Enemy.KnownPlaces.TimeLastKnownUpdated, near, giveUp);
    }

    private readonly UnreachableContactWatch _unreachable = new();

    /// <summary>COMET's idle test, without its own decision layer: the bot's goal enemy, a PMC, hidden, SeekCover with no self or
    /// squad action, standing with no path running, no complete path to him, not searching, aiming, shooting, suppressed or
    /// under fire.</summary>
    private bool IdleOnUnreachable()
    {
        var bot = Enemy.Bot;
        if (bot == null || !ReferenceEquals(bot.GoalEnemy, Enemy) || Enemy.IsVisible || !bot.Info.Profile.IsPMC)
        {
            return false;
        }
        var decision = bot.Decision;
        return decision.CurrentCombatDecision == SAIN.Preset.Shared.Enums.ECombatDecision.SeekCover
            && decision.CurrentSelfDecision == SAIN.Preset.Shared.Enums.ESelfActionType.None
            && decision.CurrentSquadDecision == SAIN.Preset.Shared.Enums.ESquadDecision.None
            && !bot.Mover.Moving && bot.Mover.ActivePath == null
            && Enemy.Path.PathToEnemyStatus != UnityEngine.AI.NavMeshPathStatus.PathComplete
            && !Enemy.Events.OnSearch.Value
            && bot.Aim.AimStatus == global::AimStatus.NoTarget
            && !bot.Suppression.IsSuppressed
            && bot.BotOwner.ShootData?.Shooting != true
            && bot.BotOwner.Memory?.IsUnderFire != true;
    }

    private readonly UnreachableContactWatch _unstartedSearch = new();
    private bool _wasNeverStarted;

    /// <summary>COMET 1.3.0 P09's test: the bot's goal enemy, a PMC, hidden, spot not yet visited, Search with no self or squad
    /// action, SAIN's search on this enemy and this spot but in no search move, a complete path to him, no path running, and not
    /// aiming, shooting, suppressed or under fire.</summary>
    private bool SearchNeverStarted(SAIN.SAINComponent.Classes.EnemyClasses.EnemyPlace place)
    {
        var bot = Enemy.Bot;
        if (bot == null || !ReferenceEquals(bot.GoalEnemy, Enemy) || Enemy.IsVisible || !bot.Info.Profile.IsPMC
            || place.HasArrivedPersonal || place.HasArrivedSquad)
        {
            return false;
        }
        var decision = bot.Decision;
        var search = bot.Search;
        return decision.CurrentCombatDecision == SAIN.Preset.Shared.Enums.ECombatDecision.Search
            && decision.CurrentSelfDecision == SAIN.Preset.Shared.Enums.ESelfActionType.None
            && decision.CurrentSquadDecision == SAIN.Preset.Shared.Enums.ESquadDecision.None
            && search != null && search.SearchActive && search.CurrentState == SAIN.Models.Enums.ESearchMove.None
            && ReferenceEquals(search.SearchTarget, Enemy) && ReferenceEquals(search.PathFinder?.TargetPlace, place)
            && bot.CurrentAction is SAIN.Layers.Combat.Solo.SearchAction
            && !bot.Mover.Moving && bot.Mover.ActivePath == null
            && Enemy.Path.PathToEnemyStatus == UnityEngine.AI.NavMeshPathStatus.PathComplete
            && bot.Aim.AimStatus == global::AimStatus.NoTarget
            && !bot.Suppression.IsSuppressed
            && bot.BotOwner.ShootData?.Shooting != true
            && bot.BotOwner.Memory?.IsUnderFire != true;
    }

    private const float LAST_KNOWN_TIME_UPDATE_UPPER_LIMIT = 400f;
    private const float SEARCHED_GONE_AFTER = 20f;

    public bool BotIsSearchingForMe()
    {
        if (Enemy.Events.OnSearch.Value)
        {
            return !Enemy.KnownPlaces.SearchedAllKnownLocations;
        }
        return false;
    }
}
