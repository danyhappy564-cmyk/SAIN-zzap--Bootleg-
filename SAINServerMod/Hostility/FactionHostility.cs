using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SAINServerMod.Hostility;

// The same file is in Gravity (Gravity.Spawn) and SAIN zzap (SAINServerMod.Hostility); only the namespace differs.
// Change both together: SPT5/도구/hostility_sync.py compares them.

/// <summary>A side the user can set relations for. Every role belongs to one side at most.</summary>
public sealed record HostilitySide(string Id, string Ko, string En, string[] Roles);

/// <summary>What one side thinks of another. Kind: enemy, neutral, friend or chance (Enemy % and Friend %, the rest neutral).</summary>
public sealed record HostilityRule(string Kind, int Enemy = 0, int Friend = 0);

/// <summary>Mode: "spt" = Tushonka's values with the gaps filled (default), "custom" = the same plus the user's pairs, "off" = untouched.</summary>
public sealed record HostilityPlan(string Mode, IReadOnlyDictionary<string, HostilityRule> Pairs)
{
    public const string Spt = "spt", Custom = "custom", Off = "off";
    public static readonly HostilityPlan Default = new(Spt, new Dictionary<string, HostilityRule>());

    /// <summary>Reads {mode, pairs:{"usec>scav":{k,e,f}}}. Anything unknown is left out instead of failing.</summary>
    public static HostilityPlan Read(JsonNode? node)
    {
        if (node is not JsonObject root) return Default;
        var mode = Text(root["mode"]) is Custom or Off ? Text(root["mode"])! : Spt;
        var pairs = new Dictionary<string, HostilityRule>(StringComparer.Ordinal);
        if (root["pairs"] is JsonObject o)
            foreach (var (key, value) in o)
                if (FactionHostility.TryPair(key, out _, out _) && Rule(value) is { } rule) pairs[key] = rule;
        return new HostilityPlan(mode, pairs);
    }

    /// <summary>The form Read understands, for the settings file.</summary>
    public JsonObject Write()
    {
        var pairs = new JsonObject();
        foreach (var (key, r) in Pairs.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var o = new JsonObject { ["k"] = r.Kind };
            if (r.Kind == "chance") (o["e"], o["f"]) = (r.Enemy, r.Friend);
            pairs[key] = o;
        }
        return new JsonObject { ["mode"] = Mode, ["pairs"] = pairs };
    }

    public static HostilityRule? Rule(JsonNode? value)
    {
        if (value is not JsonObject o) return null;
        switch (Text(o["k"]))
        {
            case "enemy": return new HostilityRule("enemy");
            case "neutral": return new HostilityRule("neutral");
            case "friend": return new HostilityRule("friend");
            case "chance":
                var enemy = Percent(o["e"]);
                return new HostilityRule("chance", enemy, Math.Min(Percent(o["f"]), 100 - enemy));
            default: return null;
        }
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static int Percent(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && !double.IsNaN(d) ? (int)Math.Round(Math.Clamp(d, 0, 100)) : 0;
}

public static class FactionHostility
{
    /// <summary>
    /// Put into the Neutral list of every entry the user decided something in. The game never reads that list; the client half of the
    /// mod looks for it and then lets "neutral" (and a failed chance) win over the bot's built-in enemy list. No bot has this role.
    /// </summary>
    public const string Marker = "test";

    public static readonly HostilitySide[] Sides =
    [
        new("usec", "USEC", "USEC", ["pmcUSEC"]),
        new("bear", "BEAR", "BEAR", ["pmcBEAR"]),
        new("scav", "스캐브", "Scavs", ["assault", "assaultGroup", "cursedAssault", "crazyAssaultEvent"]),
        new("sniper", "저격 스캐브", "Sniper scavs", ["marksman"]),
        new("raider", "레이더", "Raiders", ["pmcBot"]),
        new("rogue", "로그", "Rogues", ["exUsec", "exUsecFree"]),
        new("boss", "보스와 부하", "Bosses and guards",
        [
            "bossBully", "followerBully", "bossKilla", "bossKojaniy", "followerKojaniy", "bossGluhar", "followerGluharAssault", "followerGluharSecurity",
            "followerGluharScout", "followerGluharSnipe", "bossSanitar", "followerSanitar", "bossTagilla", "followerTagilla", "bossZryachiy", "followerZryachiy",
            "bossBoar", "followerBoar", "bossBoarSniper", "followerBoarClose1", "followerBoarClose2", "bossKolontay", "followerKolontayAssault",
            "followerKolontaySecurity", "bossPartisan", "bossTagillaAgro", "bossKillaAgro", "tagillaHelperAgro",
        ]),
        new("goons", "군즈(나이트·빅 파이프·버드아이)", "Goons (Knight, Big Pipe, Birdeye)", ["bossKnight", "followerBigPipe", "followerBirdEye"]),
        new("cultist", "컬티스트", "Cultists", ["sectantPriest", "sectantWarrior", "sectantPredvestnik", "sectantPrizrak", "sectantOni"]),
        new("blackdiv", "블랙 디비전·웨지", "Black Division and Wedge",
            ["blackDivision", "pmcBotBlackDiv", "pmcBotBlackDivSeason", "bossBullyBlackDiv", "followerBullyBlackDiv", "bossWedge", "bossWedgeLab", "followerWedgeLab"]),
        new("russian", "러시아군", "Russian soldiers", ["vsRF", "vsRFSniper", "vsRFFight"]),
        new("un", "평화유지군", "Peacekeepers", ["peacemaker"]),
        new("scourge", "스커지", "Scourge", ["bossScourgeEventLab", "followerScourgeEventLab"]),
        new("infected", "감염자", "Infected", ["infectedAssault", "infectedPmc", "infectedCivil", "infectedLaborant", "infectedTagilla", "infectedScreamer"]),
    ];

    /// <summary>
    /// The three roles SPTushonka Season Backport adds. Called only when that mod is installed: the game cannot read a role name it does not know,
    /// so these must never reach a raid without it.
    /// </summary>
    public static void AddSeasonBosses()
    {
        var at = Array.FindIndex(Sides, x => x.Id == "boss");
        string[] season = ["bossPovadyr", "followerPovadyr", "followerPovadyrPhantom"];
        Sides[at] = Sides[at] with { Roles = [.. Sides[at].Roles.Union(season)] };
    }

    /// <summary>Inside a side only USEC and BEAR can be set against themselves: a boss must not turn on his own guards.</summary>
    public static bool SelfAllowed(string id) => id is "usec" or "bear";

    public static HostilitySide? Side(string id) => Array.Find(Sides, x => x.Id == id);

    public static bool TryPair(string key, out HostilitySide from, out HostilitySide to)
    {
        from = to = null!;
        var at = key.IndexOf('>');
        if (at <= 0 || Side(key[..at]) is not { } a || Side(key[(at + 1)..]) is not { } b || (a == b && !SelfAllowed(a.Id))) return false;
        (from, to) = (a, b);
        return true;
    }

    // ---- Tushonka's values: what is missing ----

    /// <summary>
    /// Sides that shoot each other wherever the game's own data puts them on one map (Lab, Icebreaker, the season maps), but are not mentioned on the
    /// other maps, so they walked past each other there. One pair, the Russians against Wedge, is written down on one side only.
    /// </summary>
    private static readonly (string A, string B)[] Gaps =
        [("usec", "blackdiv"), ("bear", "blackdiv"), ("usec", "russian"), ("bear", "russian"), ("russian", "blackdiv")];

    /// <summary>Fills those gaps. Only where the entry says nothing at all about the other role. Returns the sides that got something ("usec>blackdiv").</summary>
    public static IReadOnlyList<string> FillGaps(LocationBase? location)
    {
        if (location?.BotLocationModifier is not { } target) return [];
        List<string> filled = [];
        var table = Table.Of(target);
        foreach (var (a, b) in Gaps)
        {
            if (Fill(table, Side(a)!, Side(b)!)) filled.Add($"{a}>{b}");
            if (Fill(table, Side(b)!, Side(a)!)) filled.Add($"{b}>{a}");
        }
        table.Save(target);
        return filled;
    }

    private static bool Fill(Table table, HostilitySide from, HostilitySide to)
    {
        var any = false;
        foreach (var role in from.Roles)
        {
            var open = to.Roles.Where(x => table.Find(role) is not { } e || !Decided(e, x)).ToList();
            if (open.Count == 0) continue;
            var entry = table.Get(role);
            foreach (var x in open) entry.AlwaysEnemies!.Add(x);
            any = true;
        }
        return any;
    }

    private static bool Decided(AdditionalHostilitySettings e, string role) =>
        Has(e.AlwaysEnemies, role) || Has(e.AlwaysFriends, role) || Has(e.Neutral, role) || Has(e.Warn, role)
        || e.ChancedEnemies?.Any(x => Same(x.Role, role)) == true;

    // ---- the user's own relations ----

    /// <summary>
    /// Puts the user's pairs into this raid's table. Friendship is rolled once per raid and per pair of sides, so both sides agree and a squad does not
    /// fall apart; the enemy chance goes into the game's own list, which rolls it for every group. How bots treat human players is not touched.
    /// </summary>
    public static IReadOnlyList<string> Apply(LocationBase? location, HostilityPlan plan, Func<int> roll)
    {
        if (plan.Mode != HostilityPlan.Custom || plan.Pairs.Count == 0 || location?.BotLocationModifier is not { } target) return [];
        List<string> done = [];
        Dictionary<string, int> rolls = [];
        var table = Table.Of(target);
        foreach (var (key, rule) in plan.Pairs.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (!TryPair(key, out var from, out var to)) continue;
            var both = string.CompareOrdinal(from.Id, to.Id) <= 0 ? $"{from.Id}>{to.Id}" : $"{to.Id}>{from.Id}";
            if (!rolls.TryGetValue(both, out var r)) rolls[both] = r = roll();
            var kind = rule.Kind;
            var chance = rule.Enemy;
            if (kind == "chance")
            {
                if (r < rule.Friend) kind = "friend";
                else
                {
                    chance = rule.Friend >= 100 ? 0 : (int)Math.Round(rule.Enemy * 100.0 / (100 - rule.Friend));
                    if (chance >= 100) kind = "enemy";
                    else if (chance <= 0) kind = "neutral";
                }
            }
            foreach (var role in from.Roles)
            {
                var e = table.Get(role);
                e.Neutral!.Add(Marker);
                foreach (var x in to.Roles)
                {
                    e.AlwaysEnemies!.RemoveWhere(y => Same(x, y));
                    e.AlwaysFriends!.RemoveWhere(y => Same(x, y));
                    e.Neutral.RemoveWhere(y => Same(x, y));
                    e.ChancedEnemies!.RemoveAll(y => Same(x, y.Role));
                    e.Warn = e.Warn!.Where(y => !Same(x, y)).ToList();
                    switch (kind)
                    {
                        case "enemy": e.AlwaysEnemies.Add(x); break;
                        case "friend": e.AlwaysFriends.Add(x); break;
                        case "chance":
                            // Also listed as neutral: that is how the client knows the percentage is the user's own, and what a missed roll means.
                            e.Neutral.Add(x);
                            e.ChancedEnemies.Add(new ChancedEnemy { Role = x, EnemyChance = chance });
                            break;
                        default:
                            // The 0% entry tells every other mod that puts map values back (Gravity 2.0.6, SAIN zzap 1.1.2) that this is decided.
                            e.Neutral.Add(x);
                            e.ChancedEnemies.Add(new ChancedEnemy { Role = x, EnemyChance = 0 });
                            break;
                    }
                }
            }
            done.Add(kind == "chance" ? $"{key}={chance}%" : $"{key}={kind}");
        }
        table.Save(target);
        return done;
    }

    // ---- what a pair looks like (for the settings page) ----

    /// <summary>A bot's built-in lists, used by the game when the map's table has no answer.</summary>
    public sealed record Nature(IReadOnlyCollection<string> Friends, IReadOnlyCollection<string> Enemies);

    /// <summary>The chance (0-100) that one role takes the other for an enemy, or -1 when they are friends. Rogue and scav "warnings" count as neutral.</summary>
    public static int Look(LocationBase? location, string role, string other, Func<string, Nature?> nature)
    {
        var e = location?.BotLocationModifier?.AdditionalHostilitySettings?.FirstOrDefault(x => Same(x?.BotRole, role));
        if (e != null)
        {
            if (Has(e.AlwaysFriends, other)) return -1;
            if (Has(e.AlwaysEnemies, other)) return 100;
            if (Has(e.Warn, other)) return 0;
        }
        var c = e?.ChancedEnemies?.FirstOrDefault(x => Same(x.Role, other));
        var own = c != null && Has(e!.Neutral, Marker) ? null : nature(role); // the user's own pairs win over the bot's built-in lists
        var rest = own == null ? 0 : Has(own.Friends, other) ? -1 : Has(own.Enemies, other) ? 100 : 0;
        return c == null ? rest : Math.Max(rest, Math.Clamp(c.EnemyChance, 0, 100));
    }

    /// <summary>For every pair of sides the lowest and highest value over the given maps ("usec>scav" → [70, 100]).</summary>
    public static Dictionary<string, int[]> Summary(IEnumerable<LocationBase> maps, Func<string, Nature?> nature)
    {
        var all = maps.ToList();
        var result = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var a in Sides)
            foreach (var b in Sides)
            {
                if (a == b && !SelfAllowed(a.Id)) continue;
                var seen = all.Select(m => Look(m, a.Roles[0], b.Roles[0], nature)).ToList();
                result[$"{a.Id}>{b.Id}"] = seen.Count == 0 ? [0, 0] : [seen.Min(), seen.Max()];
            }
        return result;
    }

    /// <summary>
    /// The summary of the values in force without the user's own pairs. adjust runs the game server's own step (and this mod's repairs) on a throwaway
    /// copy of each map, so the page shows what a raid really gets, including the user's pmc.json.
    /// </summary>
    public static Dictionary<string, int[]> Defaults(IEnumerable<LocationBase?> maps, Action<LocationBase> adjust, BotTable bots)
    {
        List<LocationBase> copies = [];
        foreach (var map in maps)
        {
            if (map?.BotLocationModifier is not { } m) continue;
            var copy = map with { BotLocationModifier = m with { AdditionalHostilitySettings = m.AdditionalHostilitySettings?.Select(Copy).ToList() } };
            adjust(copy);
            copies.Add(copy);
        }
        var natures = new Dictionary<string, Nature?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (role, bot) in bots.Types)
            if (bot?.BotDifficulty is { } d && (d.TryGetValue("normal", out var set) || d.TryGetValue("hard", out set)) && set?.Mind is { } mind)
                natures[role] = new Nature(mind.FriendlyBotTypes?.Select(x => x.ToString()).ToList() ?? [], mind.EnemyBotTypes?.Select(x => x.ToString()).ToList() ?? []);
        return Summary(copies, role => natures.GetValueOrDefault(role));
    }

    /// <summary>A copy that shares no list with the original (SPT adds to AlwaysEnemies without a null check).</summary>
    public static AdditionalHostilitySettings Copy(AdditionalHostilitySettings entry) => entry with
    {
        AlwaysEnemies = [.. entry.AlwaysEnemies ?? []],
        AlwaysFriends = entry.AlwaysFriends is null ? null : [.. entry.AlwaysFriends],
        Neutral = entry.Neutral is null ? null : [.. entry.Neutral],
        Warn = entry.Warn?.ToList(),
        ChancedEnemies = entry.ChancedEnemies?.Select(x => x with { }).ToList(),
    };

    // ---- table ----

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Has(IEnumerable<string>? list, string role) => list?.Any(x => Same(x, role)) == true;

    /// <summary>The raid's table as a list. New entries say nothing about human players, like the game's own entries for the Russians.</summary>
    private sealed class Table(List<AdditionalHostilitySettings> list)
    {
        private bool _changed;

        public static Table Of(BotLocationModifier m) => new(m.AdditionalHostilitySettings?.ToList() ?? []);

        public AdditionalHostilitySettings? Find(string role) => list.FirstOrDefault(x => Same(x?.BotRole, role));

        public AdditionalHostilitySettings Get(string role)
        {
            _changed = true;
            if (Find(role) is not { } e) list.Add(e = new AdditionalHostilitySettings { BotRole = role });
            e.AlwaysEnemies ??= [];
            e.AlwaysFriends ??= [];
            e.Neutral ??= [];
            e.Warn ??= new List<string>();
            e.ChancedEnemies ??= [];
            return e;
        }

        public void Save(BotLocationModifier m) { if (_changed) m.AdditionalHostilitySettings = list; }
    }
}
