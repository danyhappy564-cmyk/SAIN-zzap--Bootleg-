using System.Collections.Generic;
using EFT;
using SAIN.Components;
using SAIN.Models.Structs;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Helpers;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class SAINEnemyController : BotComponentClassBase
{
    public override void Init()
    {
        Events.OnEnemyAdded += EnemyAdded;
        Events.OnEnemyRemoved += EnemyRemoved;
        _listController.Init();
        base.Init();
    }

    public Dictionary<string, Enemy> Enemies
    {
        get { return _listController.Enemies; }
    }

    public HashSet<Enemy> EnemiesArray
    {
        get { return _listController.EnemiesArray; }
    }

    public EnemyList KnownEnemies { get; private set; } = new("Known Enemies");
    public EnemyList EnemiesInLineOfSight { get; private set; } = new("Enemies In LoS");
    public EnemyList VisibleEnemies { get; private set; } = new("Visible Enemies");

    public EnemyControllerEvents Events { get; }

    public bool AtPeace
    {
        get { return Events.OnPeaceChanged.Value && Events.OnPeaceChanged.TimeSinceTrue > 1f; }
    }

    public bool ActiveHumanEnemy
    {
        get { return Events.ActiveHumanEnemyEvent.Value; }
    }

    public bool HumanEnemyInLineofSight
    {
        get { return Events.HumanInLineOfSightEvent.Value; }
    }

    private const float CHANGE_ENEMY_DIST_RATIO_MELEE = 0.9f;

    public SAINEnemyController(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyBotActive;
        _listController = new EnemyListController(this);
        Events = new EnemyControllerEvents(this);
    }

    public override void ManualUpdate()
    {
        float currentTime = UnityEngine.Time.time;
        UpdateEnemies(Bot, currentTime);
        CloseSense(currentTime);
        _listController.ManualUpdate();
        checkDiscrepency();
        base.ManualUpdate();
    }

    public override void Dispose()
    {
        _listController.Dispose();
        Events.OnEnemyAdded -= EnemyAdded;
        Events.OnEnemyRemoved -= EnemyRemoved;
        KnownEnemies.Clear();
        EnemiesInLineOfSight.Clear();
        VisibleEnemies.Clear();
        base.Dispose();
    }

    public Enemy GetEnemy(string profileID, bool mustBeActive)
    {
        return _listController.GetEnemy(profileID, mustBeActive);
    }

    // zzap (2026-10-14, 23:30 sim Factory "enemy within 4m unnoticed" x11): a hostile bot 2-3 m away with nothing in between,
    // that one knew about this one but this one didn't - EFT's vision only covers the front, and a bot standing still or
    // looting behind makes no footstep. Anyone notices a body that close: a hostile BOT (never the human player - sneaking
    // up stays possible) within 3 m with a clear chest-to-chest line becomes a "heard" enemy at its position.
    // Once per second per bot; one pass over the alive-players list.
    private const float CLOSE_SENSE_RANGE = 3f;
    private float _nextCloseSense;

    private void CloseSense(float time)
    {
        if (time < _nextCloseSense)
        {
            return;
        }
        _nextCloseSense = time + 1f;
        var world = Comfort.Common.Singleton<GameWorld>.Instance;
        var group = BotOwner?.BotsGroup;
        Player me = Bot.Player;
        if (world?.AllAlivePlayersList == null || group == null || me == null)
        {
            return;
        }
        UnityEngine.Vector3 myPos = me.Position;
        var players = world.AllAlivePlayersList;
        for (int i = 0; i < players.Count; i++)
        {
            Player other = players[i];
            if (other == null || other == me || !other.IsAI || other.HealthController?.IsAlive != true)
            {
                continue;
            }
            if ((other.Position - myPos).sqrMagnitude > CLOSE_SENSE_RANGE * CLOSE_SENSE_RANGE)
            {
                continue;
            }
            Enemy known = GetEnemy(other.ProfileId, false);
            if (known != null && known.EnemyKnown)
            {
                continue;
            }
            if (group.IsAlly(other) || other.AIData?.BotOwner?.BotsGroup == group || !group.IsPlayerEnemy(other))
            {
                continue;
            }
            UnityEngine.Vector3 from = myPos + UnityEngine.Vector3.up * 1.3f;
            UnityEngine.Vector3 to = other.Position + UnityEngine.Vector3.up * 1.3f;
            if (UnityEngine.Physics.Linecast(from, to, LayersMaskController.HighPolyWithTerrainMask))
            {
                continue; // a wall or floor between - not "right next to me"
            }
            Enemy enemy = known ?? CheckAddEnemy(other);
            if (enemy == null && !group.Enemies.ContainsKey(other))
            {
                group.AddEnemy(other, EBotEnemyCause.checkAddTODO);
                enemy = CheckAddEnemy(other);
            }
            if (enemy == null)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("closeSense.noEnemyInfo");
                continue;
            }
            enemy.Hearing.SetHeard(new SAINHearingReport
            {
                position = other.Position,
                soundType = SAINSoundType.FootStep,
                placeType = EEnemyPlaceType.Hearing,
                isDanger = true,
                shallReportToSquad = true,
            }, time);
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("closeSense.noticed");
        }
    }

    public Enemy CheckAddEnemy(IPlayer IPlayer)
    {
        return _listController.CheckAddEnemy(IPlayer);
    }

    public void RemoveEnemy(string profileID)
    {
        _listController.RemoveEnemy(profileID);
    }

    public bool IsPlayerAnEnemy(string profileID)
    {
        return _listController.IsPlayerAnEnemy(profileID);
    }

    private void EnemyAdded(Enemy enemy)
    {
        EnemyEvents events = enemy.Events;
        KnownEnemies.Subscribe(ref events.OnEnemyKnownChanged.OnToggle);
        VisibleEnemies.Subscribe(ref events.OnVisionChange.OnToggle);
        EnemiesInLineOfSight.Subscribe(ref events.OnEnemyLineOfSightChanged.OnToggle);
    }

    private void EnemyRemoved(string profileID, Enemy enemy)
    {
        EnemyEvents events = enemy.Events;
        KnownEnemies.Unsubscribe(ref events.OnEnemyKnownChanged.OnToggle, enemy);
        VisibleEnemies.Unsubscribe(ref events.OnVisionChange.OnToggle, enemy);
        EnemiesInLineOfSight.Unsubscribe(ref events.OnEnemyLineOfSightChanged.OnToggle, enemy);
        if (GoalEnemy != null && GoalEnemy == enemy)
        {
            GoalEnemy = null;
        }
        if (LastGoalEnemy != null && LastGoalEnemy == enemy)
        {
            LastGoalEnemy = null;
        }
    }

    public void UpdateEnemies(BotComponent bot, float currentTime)
    {
        var Allies = bot.BotOwner?.BotsGroup?.Allies; // 1.3.5: an IPlayer-keyed dictionary (4.1: List<IPlayer>)
        if (Allies == null)
        {
#if DEBUG
            Logger.LogError($"[{bot.name}] No Allies List!");
#endif
            return;
        }
        bool searching = bot.Decision.CurrentCombatDecision == ECombatDecision.Search;
        float forgetEnemyTime = bot.Info.ForgetEnemyTime;
        foreach (Enemy Enemy in EnemiesArray)
        {
            if (!Enemy.CheckValid())
            {
                _invalidIdsToRemove.Add(Enemy.EnemyProfileId);
                continue;
            }
#if SPT5
            if (Allies.ContainsKey(Enemy.EnemyPlayer))
#else
            if (Allies.Contains(Enemy.EnemyPlayer))
#endif
            {
#if DEBUG
                if (SAINPlugin.DebugMode)
                {
                    Logger.LogWarning(
                        $"{Enemy.EnemyPlayer.name} is an ally of {Bot.Player.name} and will be removed from its enemies collection"
                    );
                }
#endif

                _allyIdsToRemove.Add(Enemy.EnemyProfileId);
                continue;
            }
            Enemy.TickEnemy(currentTime, forgetEnemyTime, searching);
        }

        if (_invalidIdsToRemove.Count > 0)
        {
            foreach (var id in _invalidIdsToRemove)
            {
                RemoveEnemy(id);
            }
#if DEBUG
            Logger.LogWarning($"Removed {_invalidIdsToRemove.Count} Invalid Enemies");
#endif
            _invalidIdsToRemove.Clear();
        }

        if (_allyIdsToRemove.Count > 0)
        {
            foreach (var id in _allyIdsToRemove)
            {
                RemoveEnemy(id);
            }
#if DEBUG
            if (SAINPlugin.DebugMode)
            {
                Logger.LogWarning($"Removed {_allyIdsToRemove.Count} allies");
            }
#endif
            _allyIdsToRemove.Clear();
        }
    }

    public Enemy GoalEnemy
    {
        get { return _goalEnemy; }
        private set
        {
            if (value == _goalEnemy)
            {
                return;
            }
            if (value != null)
            {
                if (value.LastKnownPosition == null)
                {
                    //Logger.LogError($"Bot: [{Bot.name}] cant set enemy [{value.EnemyName}] with null last known![Timesinceseen {value.TimeSinceSeen}: timesinceheard{value.TimeSinceHeard}] [IsAlive:{value.EnemyPlayer?.HealthController.IsAlive} : IsSainBot:[{value.EnemyPlayerComponent?.IsSAINBot}]]");
                    return;
                }
            }

            LastGoalEnemy = _goalEnemy;
            _goalEnemy = value;
            Events.EnemyChanged(value, LastGoalEnemy);
        }
    }

    public Enemy LastGoalEnemy { get; private set; }

    public Enemy ChooseEnemy()
    {
        if (KnownEnemies.Count == 0)
        {
            ClearEnemy();
        }
        else
        {
            GoalEnemy = SelectEnemy();
            setGoalEnemy(GoalEnemy?.EnemyInfo);
        }
        return GoalEnemy;
    }

    public void ClearEnemy()
    {
        GoalEnemy = null;
        setGoalEnemy(null);
    }

    private readonly List<Enemy> _preAllocList = [];

    private const float ZOMBIE_THREAT_DISTANCE = 10f;
    private const float ZOMBIE_STRIKE_DISTANCE = 4f;
    private const float ZOMBIE_HEARD_TIME = 1f;
    private const float ZOMBIE_SWITCH_MARGIN = 1.5f;

    // zzap Rebuild (SAIN rc2 f521909e)
    // A zombie this close reaches the bot in a second or two, so it beats any target further away
    private Enemy FindCloseZombie()
    {
        Enemy closest = null;
        float closestDistance = float.MaxValue;
        foreach (Enemy enemy in KnownEnemies)
        {
            if (!enemy.IsZombie || enemy.LastKnownPosition == null)
            {
                continue;
            }

            float distance = enemy.KnownDistance;
            bool threat = enemy.IsVisible
                ? distance < ZOMBIE_THREAT_DISTANCE
                : distance < ZOMBIE_STRIKE_DISTANCE && enemy.TimeSinceLastKnownUpdated < ZOMBIE_HEARD_TIME;
            // The current target keeps a margin so two zombies at about the same range don't swap every tick
            float ranked = enemy == _goalEnemy ? distance - ZOMBIE_SWITCH_MARGIN : distance;
            if (threat && ranked < closestDistance)
            {
                closest = enemy;
                closestDistance = ranked;
            }
        }

        return closest;
    }

    private Enemy SelectEnemy()
    {
        Enemy closeZombie = FindCloseZombie();
        if (Bot.Decision.DogFightDecision.CheckShallDogFight(KnownEnemies, out Enemy dogFightEnemy))
        {
            return closeZombie != null && closeZombie.KnownDistance < dogFightEnemy.KnownDistance ? closeZombie : dogFightEnemy;
        }
        // zzap: whoever is hurting the bot right now (even unseen, from behind) can take the target - SAIN only weighed
        // visible enemies while any was visible, and kept a hidden target through being shot by someone else.
        Enemy threat = SAIN.SAINComponent.Classes.Tactics.ThreatPicker.Pick(Bot, KnownEnemies, _goalEnemy);
        // Someone shooting at us from closer than the zombie still comes first
        if (closeZombie != null && (threat == null || closeZombie.KnownDistance < threat.KnownDistance))
        {
            return closeZombie;
        }
        if (threat != null)
        {
            return threat;
        }
        const float CHANGE_ENEMY_DIST_RATIO_SHOOTER = 0.75f;
        const float CHANGE_ENEMY_DIST_RATIO_NON_SHOOTER = 0.33f;
        const float CHANGE_ENEMY_KNOWN_KNOWN_DIST_RATIO = 0.5f;
        const float CHANGE_ENEMY_KNOWN_SHOT_AT_ME_DIST_RATIO = 0.5f;
        const float MAX_DISTANCE_NON_ENGAGED_PRIORITIZE_DIST = 50f;

        if (
            _goalEnemy != null
            && (
                !_goalEnemy.CheckValid()
                || !Enemy.IsEnemyActive(_goalEnemy)
                || !_goalEnemy.EnemyKnown
                || _goalEnemy.LastKnownPosition == null
            )
        )
        {
            LastGoalEnemy = _goalEnemy;
            _goalEnemy = null;
        }

        if (VisibleEnemies.Count > 0)
        {
            if (PrefersMelee())
            {
                return SelectMeleeEnemy();
            }

            return SelectVisibleEnemy(CHANGE_ENEMY_DIST_RATIO_SHOOTER, CHANGE_ENEMY_DIST_RATIO_NON_SHOOTER);
        }

        if (Bot.Medical.TimeSinceShot < 2f)
        {
            Enemy enemy = Bot.Medical.HitByEnemy.EnemyWhoLastShotMe;
            if (enemy != null && enemy.LastKnownPosition != null && KnownEnemies.Contains(enemy))
            {
                return enemy;
            }
        }
        //
        //if (BotOwner.Memory.IsUnderFire)
        //{
        //    Enemy enemy = Bot.Memory.LastUnderFireEnemy;
        //    if (enemy != null && KnownEnemies.Contains(enemy))
        //    {
        //        return enemy;
        //    }
        //}

        if (_goalEnemy != null)
        {
            if (_goalEnemy.Events.OnSearch.Value)
            {
                return _goalEnemy;
            }
            var decision = Bot.Decision.CurrentCombatDecision;
            switch (decision)
            {
                case ECombatDecision.SeekCover:
                case ECombatDecision.Retreat:
                case ECombatDecision.RunAway:
                case ECombatDecision.ShiftCover:
                case ECombatDecision.FightZombies:
                case ECombatDecision.None:
                    break;

                default:
                    return _goalEnemy;
            }
        }

        List<Enemy> seenEnemies = _preAllocList;
        KnownEnemies.FilterByPredicateNonAlloc(seenEnemies, x => x.Seen);
        if (seenEnemies.Count > 0)
        {
            seenEnemies.Sort((x, y) => x.TimeSinceSeen.CompareTo(y.TimeSinceSeen));
            foreach (Enemy seenEnemy in seenEnemies)
            {
                if (seenEnemy.IsShooter() && (seenEnemy.Status.ShotAtMe || seenEnemy.Status.ShotMe))
                {
                    return seenEnemy;
                }
            }
            return seenEnemies[0];
        }

        KnownEnemies.SortBy(EnemyList.EBotListSortType.ByLastKnownDistance);
        Enemy closestKnownEnemy = KnownEnemies[0];
        if (_goalEnemy == null)
        {
            return closestKnownEnemy;
        }

        if (_goalEnemy == closestKnownEnemy)
        {
            return closestKnownEnemy;
        }

        for (int i = 0; i < KnownEnemies.Count; i++)
        {
            Enemy knownEnemy = KnownEnemies[i];
            if (knownEnemy.KnownPlaces.BotDistanceFromLastKnown <= MAX_DISTANCE_NON_ENGAGED_PRIORITIZE_DIST)
            {
                return knownEnemy;
            }

            if (knownEnemy.KnownPlaces.EnemyDistanceFromLastKnown < CHANGE_ENEMY_KNOWN_KNOWN_DIST_RATIO * _goalEnemy.RealDistance)
            {
                return closestKnownEnemy;
            }
        }

        List<Enemy> enemiesWhoEngagedMe = _preAllocList;
        KnownEnemies.FilterByPredicateNonAlloc(enemiesWhoEngagedMe, x => x.Status.ShotAtMe || x.Status.ShotMe);
        if (enemiesWhoEngagedMe.Count > 0)
        {
            Enemy lastEngagedEnemy = enemiesWhoEngagedMe[0];
            if (_goalEnemy == null)
            {
                return lastEngagedEnemy;
            }

            if (_goalEnemy == lastEngagedEnemy)
            {
                return lastEngagedEnemy;
            }

            for (int i = 0; i < enemiesWhoEngagedMe.Count; i++)
            {
                Enemy engagedEnemy = enemiesWhoEngagedMe[i];
                if (
                    engagedEnemy.KnownPlaces.EnemyDistanceFromLastKnown
                    < CHANGE_ENEMY_KNOWN_SHOT_AT_ME_DIST_RATIO * _goalEnemy.RealDistance
                )
                {
                    return engagedEnemy;
                }
            }
        }
        return closestKnownEnemy;
    }

    private bool PrefersMelee()
    {
        return BotOwner.WeaponManager?.IsMelee == true
            || Bot.Info.Profile.WildSpawnType is WildSpawnType.bossTagilla or WildSpawnType.bossTagillaAgro or WildSpawnType.infectedTagilla;
    }

    private Enemy SelectMeleeEnemy()
    {
        if (VisibleEnemies.Count > 1)
        {
            VisibleEnemies.SortBy(EnemyList.EBotListSortType.ByRealDistance);
        }

        Enemy closestVisibleEnemy = VisibleEnemies[0];

        if (_goalEnemy == null || _goalEnemy == closestVisibleEnemy || !VisibleEnemies.Contains(_goalEnemy))
        {
            return closestVisibleEnemy;
        }

        if (closestVisibleEnemy.RealDistance < CHANGE_ENEMY_DIST_RATIO_MELEE * _goalEnemy.RealDistance)
        {
            return closestVisibleEnemy;
        }
        return _goalEnemy;
    }

    private Enemy SelectVisibleEnemy(float CHANGE_ENEMY_DIST_RATIO_SHOOTER, float CHANGE_ENEMY_DIST_RATIO_NON_SHOOTER)
    {
        if (VisibleEnemies.Count > 1)
        {
            VisibleEnemies.SortBy(EnemyList.EBotListSortType.ByRealDistance);
        }

        Enemy closestVisibleEnemy = VisibleEnemies[0];

        if (_goalEnemy == null)
        {
            return closestVisibleEnemy;
        }

        List<Enemy> visibleShooters = _preAllocList;
        VisibleEnemies.FilterByPredicateNonAlloc(visibleShooters, x => x.IsShooter());
        if (visibleShooters.Count > 0)
        {
            // Zombies close enough to matter were taken before this point
            if (_goalEnemy.IsZombie || closestVisibleEnemy.IsZombie)
            {
                foreach (Enemy shooter in visibleShooters)
                {
                    if (shooter.Status.ShotMeRecently || shooter.Status.ShotAtMeRecently)
                    {
                        return shooter;
                    }
                }
            }

            Enemy visibleShooter = visibleShooters[0];
            if (
                closestVisibleEnemy != visibleShooter
                && closestVisibleEnemy.RealDistance < CHANGE_ENEMY_DIST_RATIO_NON_SHOOTER * visibleShooter.RealDistance
            )
            {
                return closestVisibleEnemy;
            }

            if (visibleShooter == _goalEnemy)
            {
                return _goalEnemy;
            }
            else if (visibleShooter.RealDistance < CHANGE_ENEMY_DIST_RATIO_SHOOTER * _goalEnemy.RealDistance)
            {
                return visibleShooter;
            }
        }

        for (int i = 0; i < VisibleEnemies.Count; i++)
        {
            Enemy visibleEnemy = VisibleEnemies[i];
            if (visibleEnemy == _goalEnemy)
            {
                return _goalEnemy;
            }
            else if (visibleEnemy.RealDistance < CHANGE_ENEMY_DIST_RATIO_SHOOTER * _goalEnemy.RealDistance)
            {
                return visibleEnemy;
            }
        }
        return closestVisibleEnemy;
    }

    private void setGoalEnemy(EnemyInfo enemyInfo)
    {
        if (enemyInfo != null)
        {
            BotOwner.Memory.IsPeace = false;
        }

        if (BotOwner.Memory.GoalEnemy != enemyInfo)
        {
            try
            {
                BotOwner.Memory.GoalEnemy = enemyInfo;
            }
            catch
            {
                // Sometimes bsg code throws an error here :D
            }
        }
    }

    private void checkDiscrepency()
    {
        EnemyInfo goalEnemy = BotOwner.Memory.GoalEnemy;
        if (goalEnemy != null && GoalEnemy == null)
        {
            //if (_nextLogTime < Time.time)
            //{
            //_nextLogTime = Time.time + 1f;

            //Logger.LogError("Bot's Goal Enemy is not null, but SAIN enemy is null.");
            if (goalEnemy.Person == null)
            {
                //Logger.LogError("Bot's Goal Enemy Person is null");
                return;
            }
            if (goalEnemy.ProfileId == Bot.ProfileId)
            {
                //Logger.LogError("goalEnemy.ProfileId == SAINBot.ProfileId");
                return;
            }
            if (goalEnemy.ProfileId == Bot.Player.ProfileId)
            {
                //Logger.LogError("goalEnemy.ProfileId == SAINBot.Player.ProfileId");
                return;
            }
            if (goalEnemy.ProfileId == Bot.BotOwner.ProfileId)
            {
                //Logger.LogError("goalEnemy.ProfileId == SAINBot.Player.ProfileId");
                return;
            }
            Bot.EnemyController.CheckAddEnemy(goalEnemy.Person);
            //}
        }
    }

    private Enemy _goalEnemy;

    private readonly List<string> _allyIdsToRemove = [];
    private readonly List<string> _invalidIdsToRemove = [];

    private readonly EnemyListController _listController;
}
