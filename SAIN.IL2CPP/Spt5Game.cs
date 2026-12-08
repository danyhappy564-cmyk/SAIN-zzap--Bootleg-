using EFT;

/// <summary>
/// 4.1 (EFT 0.16) cause argument of BotsGroup.AddEnemy. EFT 1.3.5 has no such enum - the group's hostility moved to
/// BotsGroup.BotGroupHostility, decided by BotHostilityService rules. Kept so SAIN's calls read the same on both versions.
/// </summary>
public enum EBotEnemyCause
{
    initial,
    checkAddTODO,
}

namespace SAIN
{
    /// <summary>
    /// SPT 5.0 (EFT 1.3.5): the 4.1 BotsGroup enemy functions SAIN calls, mapped onto BotGroupHostility. Extension methods, so
    /// the shared 4.1 source compiles unchanged. Checked in game: not yet (2026-12-08).
    /// </summary>
    public static class Spt5BotsGroupExtensions
    {
        /// <summary>
        /// 4.1 IsPlayerEnemy: would the group's rules make this player an enemy. 1.3.5 keeps the last rule result per player id
        /// (BotGroupHostility.LastHostilityStatus, refreshed by UpdateHostilityStatusForAllPlayers); no result yet = not an enemy.
        /// </summary>
        public static bool IsPlayerEnemy(this BotsGroup group, IPlayer player)
        {
            var hostility = group?.BotGroupHostility;
            if (hostility == null || player == null)
            {
                return false;
            }
            if (hostility.Enemies.ContainsKey(player))
            {
                return true;
            }
            var last = hostility.LastHostilityStatus;
            return last != null && last.TryGetValue(player.Id, out BotHostilityStatus status) && status == BotHostilityStatus.Enemy;
        }

        /// <summary>4.1 AddEnemy: put the player in the group's enemies the way the game does after a rule says "enemy".</summary>
        public static bool AddEnemy(this BotsGroup group, IPlayer player, EBotEnemyCause cause)
        {
            var hostility = group?.BotGroupHostility;
            if (hostility == null || player == null)
            {
                return false;
            }
            return hostility.UpdatePlayerHostilityCollection(player, new HostilityEvaluationResult(BotHostilityStatus.Enemy, "SAIN:" + cause));
        }

        /// <summary>4.1 RemoveEnemy (SimLab spectator).</summary>
        public static void RemoveEnemy(this BotsGroup group, IPlayer player)
        {
            group?.BotGroupHostility?.RemoveEnemyAction(player);
        }
    }
}
