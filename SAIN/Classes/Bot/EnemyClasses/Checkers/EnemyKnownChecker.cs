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
        bool enemyKnown = ShallKnowEnemy(currentTime, forgetEnemyTime, botSearching);
        SetEnemyKnown(enemyKnown, currentTime);
    }

    public void Dispose(BotComponent bot)
    {
        bot.BotActivation.BotActiveToggle.OnToggle -= BotStateChanged;
    }

    private void BotStateChanged(bool botActive)
    {
        if (!botActive)
        {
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
