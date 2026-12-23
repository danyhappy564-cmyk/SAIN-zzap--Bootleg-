#if SPT5
using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using SAIN.Helpers;
using SAIN.SAINComponent.Classes.Tactics;

namespace SAIN.SimLab;

/// <summary>
/// zzap SimLab: who each bot squad holds as enemy / neutral / friend and the game's own rule behind it (journal [Hostility]).
/// 2026-12-23: a run with USEC against BEAR passed every check, yet the two sides never fought and nothing told why.
/// Only in a sim raid, every 30 s, a line only when a squad's picture changed.
/// </summary>
internal static class SimLabHostilityLog
{
    private const float INTERVAL = 30f;
    private static float _next;
    private static readonly Dictionary<int, string> _last = [];
    private static bool _failed;
    private static bool _sourcesWritten;
    private static bool _buildingsWritten;

    internal static void Reset()
    {
        _next = 0f;
        _failed = false;
        _sourcesWritten = false;
        _buildingsWritten = false;
        _last.Clear();
    }

    internal static void Tick(GameWorld world, float raidSeconds)
    {
        if (_failed || raidSeconds < _next || world == null)
        {
            return;
        }
        _next = raidSeconds + INTERVAL;
        try
        {
            if (!_buildingsWritten && raidSeconds > 40f && SquadSiege.Map is SquadSiegeRooms buildings)
            {
                _buildingsWritten = true;
                foreach (string line in buildings.Census())
                {
                    RaidJournal.Line($"[SiegeMap] {line}");
                }
            }
            var seen = new HashSet<int>();
            foreach (var player in world.AllAlivePlayersList)
            {
                var group = player == null || !player.IsAI ? null : player.AIData?.BotOwner?.BotsGroup;
                if (group == null || !seen.Add(group.Id))
                {
                    continue;
                }
                if (!_sourcesWritten)
                {
                    _sourcesWritten = true;
                    WriteSources(player.AIData.BotOwner);
                }
                Write(group);
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            RaidJournal.Line($"[Hostility] not readable: {ex.GetType().Name} {ex.Message}");
        }
    }

    /// <summary>The same table as each place in the client holds it: tells whether squads get the raid's own answer from the server.</summary>
    private static void WriteSources(BotOwner bot)
    {
        RaidJournal.Line($"[Hostility] source, used by squads: {Pmcs(BotSettings.GetHostilitySettings())}");
        RaidJournal.Line($"[Hostility] source, bots controller: {Pmcs(bot.BotsController?.BotLocationModifier?.AdditionalHostilitySettings)}");
        if (!TarkovApplication.Exist(out TarkovApplication app))
        {
            return;
        }
        var raid = app._raidSettings?.SelectedLocation;
        RaidJournal.Line($"[Hostility] source, raid settings {raid?.Id}: {Pmcs(raid?.BotLocationModifier?.AdditionalHostilitySettings)}");
        var local = app._localRaidSettings?.selectedLocation;
        RaidJournal.Line($"[Hostility] source, local raid settings {local?.Id}: {Pmcs(local?.BotLocationModifier?.AdditionalHostilitySettings)}");
        var maps = app.Session?.LocationSettings?.locations;
        if (maps == null)
        {
            return;
        }
        foreach (var map in maps)
        {
            if (map.Value?.Id == raid?.Id)
            {
                RaidJournal.Line($"[Hostility] source, map list from the menu {map.Value?.Id}: {Pmcs(map.Value?.BotLocationModifier?.AdditionalHostilitySettings)}");
            }
        }
    }

    private static string Pmcs(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AdditionalHostilitySettings> all)
    {
        if (all == null)
        {
            return "none";
        }
        var text = new List<string>();
        for (int i = 0; i < all.Length; i++)
        {
            var entry = all[i];
            if (entry == null || (entry.BotRole != WildSpawnType.pmcBEAR && entry.BotRole != WildSpawnType.pmcUSEC))
            {
                continue;
            }
            var chances = new List<string>();
            for (int c = 0; entry.ChancedEnemies != null && c < entry.ChancedEnemies.Length; c++)
            {
                chances.Add($"{entry.ChancedEnemies[c].Role} {entry.ChancedEnemies[c].EnemyChance}%");
            }
            bool always = false;
            for (int e = 0; entry.AlwaysEnemies != null && e < entry.AlwaysEnemies.Length; e++)
            {
                always |= entry.AlwaysEnemies[e] == (entry.BotRole == WildSpawnType.pmcBEAR ? WildSpawnType.pmcUSEC : WildSpawnType.pmcBEAR);
            }
            text.Add($"{entry.BotRole}@{entry.Pointer:X} other side always {always}, chance {string.Join(", ", chances)}");
        }
        return $"{all.Length} roles@{all.Pointer:X} | {string.Join(" | ", text)}";
    }

    private static void Write(BotsGroup group)
    {
        var hostility = group.BotGroupHostility;
        if (hostility == null)
        {
            return;
        }
        string text = $"{group.InitialBotType} | enemy {Side(hostility.Enemies)} | neutral {Side(hostility.Neutrals)} | warn {Side(hostility.Warns)} | friend {Side(hostility.Allies)}";
        if (_last.TryGetValue(group.Id, out string before) && before == text)
        {
            return;
        }
        if (before == null)
        {
            RaidJournal.Line($"[Hostility] squad {group.Id} rules from the server: {Rules(hostility.InnerHostilityData)}");
        }
        _last[group.Id] = text;
        RaidJournal.Line($"[Hostility] squad {group.Id} {text}");
    }

    private static string Rules(BotGroupInnerHostilityData data)
    {
        if (data == null)
        {
            return "none";
        }
        var chances = new List<string>();
        foreach (var entry in data._ChancedEnemiesByBackendHostility_k__BackingField)
        {
            chances.Add($"{entry.Key} {entry.Value}%");
        }
        return $"role {data._InitialBotRole_k__BackingField} seed {data._seed} | always enemy {Roles(data._EnemiesByBackendHostility_k__BackingField)} | by chance {string.Join(", ", chances)}"
            + $" | always friend {Roles(data._AlwaysFriendsByBackendHostility_k__BackingField)} | game default enemy {Roles(data._EnemiesByDefault_k__BackingField)}";
    }

    private static string Roles(Il2CppSystem.Collections.Generic.HashSet<WildSpawnType> roles)
    {
        var names = new List<string>();
        if (roles != null)
        {
            foreach (var role in roles)
            {
                names.Add(role.ToString());
            }
        }
        names.Sort(StringComparer.Ordinal);
        return $"({names.Count}) {string.Join(" ", names)}";
    }

    private static string Side(Il2CppSystem.Collections.Generic.Dictionary<IPlayer, BotGroupEnemyInfo> people)
    {
        if (people == null || people.Count == 0)
        {
            return "-";
        }
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in people)
        {
            var info = entry.Value;
            var player = info?.Player;
            string who = player == null ? "?" : player.IsAI ? $"{player.Profile?.Info?.Settings?.Role}" : "human";
            string key = $"{who}({info?.LastHostilityRule})";
            counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
        }
        return string.Join(", ", counts.Select(c => $"{c.Key} x{c.Value}"));
    }
}
#endif
