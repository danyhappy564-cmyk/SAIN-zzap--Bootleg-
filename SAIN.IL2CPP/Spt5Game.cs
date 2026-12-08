using Comfort.Common;
using EFT;
using Il2CppInterop.Runtime.InteropTypes;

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

    /// <summary>
    /// SPT 5.0 (EFT 1.3.5): players are found by an int raid id where 4.1 passed the profile id string (grenade owner,
    /// grenade explosion event). Lookups go through GameWorld's ever-existed table so a dead thrower still resolves.
    /// </summary>
    public static class Spt5Players
    {
        public static Player ByRaidId(int raidId)
        {
            GameWorld world = Singleton<GameWorld>.Instance;
            return world == null ? null : world.GetEverExistedPlayerByID(raidId);
        }

        public static string ProfileIdFromRaidId(int raidId) => ByRaidId(raidId)?.ProfileId;

        /// <summary>
        /// 1.3.5 BotsGroup.Member returns the IBotOwner interface (an interop proxy), 4.1 returned BotOwner itself.
        /// </summary>
        public static BotOwner AsBotOwner(this IBotOwner owner)
        {
            return owner switch
            {
                null => null,
                BotOwner botOwner => botOwner,
                Il2CppObjectBase native => native.TryCast<BotOwner>(),
                _ => null,
            };
        }

        /// <summary>Game clocks return Il2CppSystem.DateTime in 1.3.5; SAIN's math keeps System.DateTime.</summary>
        public static System.DateTime ToManaged(this Il2CppSystem.DateTime value) =>
            new System.DateTime(value.Ticks, (System.DateTimeKind)(int)value.Kind);

        extension(Grenade grenade)
        {
            /// <summary>4.1 Grenade.ProfileId - 1.3.5 keeps only the thrower's raid id.</summary>
            public string ProfileId => ProfileIdFromRaidId(grenade.PlayerRaidId);
        }
    }
}
