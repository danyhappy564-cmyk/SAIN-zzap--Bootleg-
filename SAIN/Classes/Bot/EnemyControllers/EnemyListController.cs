using System.Collections.Generic;
using EFT;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyListController : BotSubClass<SAINEnemyController>, IBotClass
{
    public Dictionary<string, Enemy> Enemies { get; } = [];
    public HashSet<Enemy> EnemiesArray { get; } = [];

    public EnemyListController(SAINEnemyController controller)
        : base(controller)
    {
        //TickInterval = 1.0f;
    }

    public override void Init()
    {
        GameWorldComponent.Instance.PlayerTracker.OnPlayerRemoved += RemoveEnemy;
#if SPT5
        // EFT 1.3.5 (SPT 5.0): BotMemory.OnAddEnemy(IPlayer, EBotEnemyCause) -> OnAddEnemyInfo(IPlayer), and the group's
        // enemy events moved to BotsGroup.BotGroupHostility. The interop "event" (+= / -=) converts the managed delegate to a
        // new Il2CppSystem.Action on every call, so -= never finds what += added. Convert once, keep it, and call the native
        // add_/remove_ methods with that same object.
        _onAddEnemyIl2Cpp = (System.Action<IPlayer>)enemyAdded;
        _onRemoveEnemyIl2Cpp = (System.Action<IPlayer>)RemoveEnemy;
        BotOwner.Memory.add_OnAddEnemyInfo(_onAddEnemyIl2Cpp);
        var hostility = BotOwner.BotsGroup?.BotGroupHostility;
        if (hostility != null)
        {
            hostility.add_OnEnemyAdd(_onAddEnemyIl2Cpp);
            hostility.add_OnEnemyRemove(_onRemoveEnemyIl2Cpp);
        }
#else
        BotOwner.Memory.OnAddEnemy += enemyAdded;
        if (BotOwner.BotsGroup is BotsGroup botsGroup)
        {
            botsGroup.OnEnemyAdd += enemyAdded;
            botsGroup.OnEnemyRemove += RemoveEnemy;
        }
#endif
        compareEnemyLists();
        base.Init();
    }

    private void RemoveEnemy(IPlayer player)
    {
        if (player != null)
        {
            RemoveEnemy(player.ProfileId);
        }
    }

    public override void ManualUpdate()
    {
        compareEnemyLists();
#if DEBUG
        if (SAINPlugin.DebugMode)
        {
            foreach (Enemy enemy in Bot.EnemyController.VisibleEnemies)
            {
                if (enemy.Path.PathCornerCount > 0)
                {
                    GameObject pathObject = DebugGizmos.DrawLine(Vector3.zero, Vector3.forward, Color.red, 0.1f, 0.02f);
                    DebugGizmos.SetLinePositions(pathObject, enemy.Path.PathCorners, enemy.Path.PathCornerCount);
                }
                //DebugGizmos.DrawLine(Bot.Transform.EyePosition, enemy.EnemyPosition, Color.red, 0.025f, 0.02f);
                //if (enemy.LastKnownPosition != null)
                //    DebugGizmos.DrawLine(enemy.LastKnownPosition.Value, enemy.EnemyPosition, Color.red, 0.025f, 0.02f);
            }
            foreach (Enemy enemy in Bot.EnemyController.EnemiesInLineOfSight)
            {
                if (enemy.Path.PathCornerCount > 0)
                {
                    GameObject pathObject = DebugGizmos.DrawLine(Vector3.zero, Vector3.forward, Color.yellow, 0.1f, 0.02f);
                    DebugGizmos.SetLinePositions(pathObject, enemy.Path.PathCorners, enemy.Path.PathCornerCount);
                }
                //DebugGizmos.DrawLine(Bot.Transform.EyePosition, enemy.EnemyPosition, Color.yellow, 0.025f, 0.02f);
                //if (enemy.LastKnownPosition != null)
                //    DebugGizmos.DrawLine(enemy.LastKnownPosition.Value, enemy.EnemyPosition, Color.yellow, 0.025f, 0.02f);
            }
            foreach (Enemy enemy in Bot.EnemyController.KnownEnemies)
            {
                if (enemy.Path.PathCornerCount > 0)
                {
                    GameObject pathObject = DebugGizmos.DrawLine(Vector3.zero, Vector3.forward, Color.blue, 0.1f, 0.02f);
                    DebugGizmos.SetLinePositions(pathObject, enemy.Path.PathCorners, enemy.Path.PathCornerCount);
                }
                //DebugGizmos.DrawLine(Bot.Transform.EyePosition, enemy.EnemyPosition, Color.blue, 0.025f, 0.02f);
                //if (enemy.LastKnownPosition != null)
                //    DebugGizmos.DrawLine(enemy.LastKnownPosition.Value, enemy.EnemyPosition, Color.blue, 0.025f, 0.02f);
            }
        }
#endif

        base.ManualUpdate();
    }

    public override void Dispose()
    {
        // zzap: at raid end the GameWorldComponent can be gone already - the NRE here skipped the rest of the cleanup.
        var tracker = GameWorldComponent.Instance?.PlayerTracker;
        if (tracker != null)
        {
            tracker.OnPlayerRemoved -= RemoveEnemy;
        }
#if SPT5
        if (_onAddEnemyIl2Cpp != null)
        {
            BotMemory memory = BotOwner?.Memory;
            if (memory != null)
            {
                memory.remove_OnAddEnemyInfo(_onAddEnemyIl2Cpp);
            }
            var hostility = BotOwner?.BotsGroup?.BotGroupHostility;
            if (hostility != null)
            {
                hostility.remove_OnEnemyAdd(_onAddEnemyIl2Cpp);
                hostility.remove_OnEnemyRemove(_onRemoveEnemyIl2Cpp);
            }
            _onAddEnemyIl2Cpp = null;
            _onRemoveEnemyIl2Cpp = null;
        }
#else
        BotMemory memory = BotOwner?.Memory;
        if (memory != null)
        {
            memory.OnAddEnemy -= enemyAdded;
        }
        if (BotOwner?.BotsGroup is BotsGroup botsGroup)
        {
            botsGroup.OnEnemyAdd -= enemyAdded;
            botsGroup.OnEnemyRemove -= RemoveEnemy;
        }
#endif

        foreach (var enemy in EnemiesArray)
        {
            destroyEnemy(enemy);
        }
        EnemiesArray.Clear();
        Enemies.Clear();
        base.Dispose();
    }

    public Enemy GetEnemy(string profileID, bool mustBeActive)
    {
        if (!Enemies.TryGetValue(profileID, out Enemy enemy))
        {
            return null;
        }
        if (enemy == null || !enemy.CheckValid())
        {
            destroyEnemy(enemy);
            Enemies.Remove(profileID);
            EnemiesArray.Remove(enemy);
            //if (enemy.EnemyPlayer.IsYourPlayer)
            //{
            //    Logger.LogDebug($"Removed Player Enemy for [{Bot.name}]");
            //}
            return null;
        }
        if (mustBeActive && !Enemy.IsEnemyActive(enemy))
        {
            return null;
        }
        return enemy;
    }

    public void RemoveEnemy(string id, PlayerComponent playerComp)
    {
        RemoveEnemy(id);
    }

    public void RemoveEnemy(string profileId)
    {
        if (Enemies.TryGetValue(profileId, out Enemy enemy))
        {
            destroyEnemy(enemy);
            Enemies.Remove(profileId);
            EnemiesArray.Remove(enemy);

            //if (enemy.EnemyPlayer.IsYourPlayer)
            //{
            //    Logger.LogDebug($"Removed Player Enemy for [{Bot.name}]");
            //}
        }
    }

    private void destroyEnemy(Enemy enemy)
    {
        if (enemy == null)
        {
            return;
        }

        BaseClass.Events.EnemyRemoved(enemy.EnemyProfileId, enemy);
        enemy.Dispose();
        removeEnemyInfo(enemy);
    }

    public Enemy CheckAddEnemy(IPlayer IPlayer)
    {
        return tryAddEnemy(IPlayer);
    }

    private void enemyAdded(IPlayer player)
    {
        tryAddEnemy(player);
    }

#if SPT5
    private Il2CppSystem.Action<IPlayer> _onAddEnemyIl2Cpp;
    private Il2CppSystem.Action<IPlayer> _onRemoveEnemyIl2Cpp;
#else
    private void enemyAdded(IPlayer player, EBotEnemyCause cause)
    {
        tryAddEnemy(player);
    }
#endif

    public bool IsBotInBotsGroup(BotOwner botOwner)
    {
        int count = BotOwner.BotsGroup.MembersCount;
        for (int i = 0; i < count; i++)
        {
#if SPT5
            var member = BotOwner.BotsGroup.Member(i).AsBotOwner(); // 1.3.5 returns IBotOwner
#else
            var member = BotOwner.BotsGroup.Member(i);
#endif
            if (member == null)
            {
                continue;
            }

            if (member.ProfileId == botOwner.ProfileId)
            {
                return true;
            }
        }
        return false;
    }

    private Enemy tryAddEnemy(IPlayer enemyPlayer)
    {
        if (enemyPlayer == null)
        {
            //Logger.LogDebug("Cannot add null player as an enemy.");
            return null;
        }
        if (!enemyPlayer.HealthController.IsAlive)
        {
            //Logger.LogDebug("Cannot add dead player as an enemy.");
            return null;
        }
        if (SAIN.SimLab.SimLab.SpectatorActive && SAIN.SimLab.SimLab.IsSpectatorPlayer(enemyPlayer))
        {
            // zzap SimLab spectator: the watching player is never an enemy
            return null;
        }
        if (enemyPlayer.ProfileId == Bot.ProfileId)
        {
            //string debugString = $"Cannot add enemy that matches this bot: ";
            //debugString = findSourceDebug(debugString);
            //Logger.LogDebug(debugString);
            return null;
        }

        if (enemyPlayer.IsAI)
        {
            BotOwner botOwner = enemyPlayer.AIData?.BotOwner;
            if (botOwner == null)
            {
                //Logger.LogDebug("Cannot add ai as enemy with null Botowner");
                return null;
            }
            if (IsBotInBotsGroup(botOwner))
            {
                //Logger.LogDebug("Cannot add ai that is in my group");
                return null;
            }
        }

        PlayerComponent enemyPlayerComponent = getEnemyPlayerComponent(enemyPlayer);
        if (enemyPlayerComponent == null)
        {
            //Logger.LogWarning("Cannot add enemy with null Player Component.");
            return null;
        }

        if (Enemies.TryGetValue(enemyPlayer.ProfileId, out Enemy sainEnemy))
        {
            return sainEnemy;
        }

        EnemyInfo enemyInfo = getEnemyInfo(enemyPlayer);
        if (enemyInfo == null)
        {
            //Logger.LogWarning("Cannot add enemy that doesn't have an enemyInfo");
            return null;
        }

        return createEnemy(enemyPlayerComponent, enemyInfo);
    }

    private PlayerComponent getEnemyPlayerComponent(IPlayer enemyPlayer)
    {
        var playerTracker = GameWorldComponent.Instance.PlayerTracker;
        PlayerComponent enemyPlayerComponent = playerTracker.GetPlayerComponent(enemyPlayer.ProfileId);
        if (enemyPlayerComponent == null)
        {
            //Logger.LogDebug("Cannot add enemy with null Player Component");
            if (Enemies.TryGetValue(enemyPlayer.ProfileId, out Enemy oldEnemy))
            {
                destroyEnemy(oldEnemy);
                Enemies.Remove(enemyPlayer.ProfileId);
                //Logger.LogDebug($"Removed Old Enemy.");
            }
            enemyPlayerComponent = playerTracker.AddPlayerManual(enemyPlayer);
            if (enemyPlayerComponent == null)
            {
                //Logger.LogError("Failed to recreate component!");
            }
        }
        return enemyPlayerComponent;
    }

    private EnemyInfo getEnemyInfo(IPlayer enemyPlayer)
    {
        if (
            !BotOwner.EnemiesController.EnemyInfos.TryGetValue(enemyPlayer, out EnemyInfo enemyInfo)
            && BotOwner.BotsGroup.Enemies.TryGetValue(enemyPlayer, out BotGroupEnemyInfo value)
        )
        {
            //Logger.LogDebug($"Got EnemyInfo from Bot's Group Enemies.");
            enemyInfo = BotOwner.EnemiesController.AddNew(BotOwner.BotsGroup, enemyPlayer, value);
            BotEnemiesController controller = BotOwner.EnemiesController;
            if (enemyInfo != null && controller._countEnemies < controller.SortedInfos.Length)
            {
                controller.SetInfo(enemyPlayer, enemyInfo);
            }
        }
        return enemyInfo;
    }

    private Enemy createEnemy(PlayerComponent enemyPlayerComponent, EnemyInfo enemyInfo)
    {
        if (Bot.PlayerComponent.OtherPlayersData.GetOrAddData(enemyPlayerComponent) == null)
        {
            return null;
        }

        Enemy enemy = new(Bot, enemyPlayerComponent, enemyInfo);
        enemy.Init();
        Enemies.Add(enemy.EnemyProfileId, enemy);
        EnemiesArray.Add(enemy);
        BaseClass.Events.EnemyAdded(enemy);
        //if (enemyPlayerComponent.Player.IsYourPlayer)
        //{
        //    Logger.LogDebug($"Created Player Enemy for [{Bot.name}]");
        //}
        return enemy;
    }

    public bool IsPlayerAnEnemy(string profileID)
    {
        return !profileID.IsNullOrEmpty() && Enemies.ContainsKey(profileID);
    }

    private void removeEnemyInfo(Enemy enemy)
    {
        if (enemy == null)
        {
            return;
        }

        if (enemy.EnemyPlayer != null && BotOwner.EnemiesController.EnemyInfos.ContainsKey(enemy.EnemyPlayer))
        {
            BotOwner.EnemiesController.Remove(enemy.EnemyPlayer);
            return;
        }

        EnemyInfo badInfo = null;
        foreach (var enemyInfo in BotOwner.EnemiesController.EnemyInfos.Values)
        {
            if (enemyInfo?.Person != null && enemyInfo.ProfileId == enemy.EnemyProfileId)
            {
                badInfo = enemyInfo;
                break;
            }
        }

        if (badInfo?.Person != null)
        {
            BotOwner.EnemiesController.Remove(badInfo.Person);
        }
    }

    private void compareEnemyLists()
    {
        if (_nextCompareListsTime < Time.time)
        {
            _nextCompareListsTime = Time.time + COMPARE_ENEMY_LIST_FREQ;

            int enemyCount = Enemies.Count;
            int failedGroupAdds = 0;
            var groupEnemies = BotOwner.BotsGroup.Enemies;
            foreach (var person in groupEnemies.Keys)
            {
                // IPlayer could be a BotOwner instead of Player and sometimes the BotOwner persists even if its Player component is destroyed
                if (validateComponents(person))
                {
                    continue;
                }

                Enemy enemy = tryAddEnemy(person);
                if (enemy == null)
                {
                    failedGroupAdds++;
                }
            }

            int failedMyAdds = 0;
            var myEnemies = BotOwner.EnemiesController.EnemyInfos;
            foreach (var person in myEnemies.Keys)
            {
                if (validateComponents(person))
                {
                    continue;
                }

                Enemy enemy = tryAddEnemy(person);
                if (enemy == null)
                {
                    failedMyAdds++;
                }
            }

            if (failedMyAdds > 0 || failedGroupAdds > 0)
            {
                //Logger.LogDebug($"Failed to add [{failedGroupAdds}] enemies from botsgroup and [{failedMyAdds}] enemies from enemyInfos");
            }
        }
    }

    private static bool validateComponents(IPlayer person)
    {
        return person != null && person.IsAI && person.AIData.BotOwner.GetPlayer == null;
    }

    private float _nextCompareListsTime;
    private const float COMPARE_ENEMY_LIST_FREQ = 1;
}
