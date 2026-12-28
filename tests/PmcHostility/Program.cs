// Ground Zero (sandbox) PMC hostility: dotnet run --project tests/PmcHostility -c Release
using System.Reflection;
using System.Runtime.CompilerServices;
using SAINServerMod;
using SAINServerMod.Hostility;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.InRaid;

int failed = 0;
void Test(string name, Action body) { try { body(); Console.WriteLine("PASS " + name); } catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + (e.InnerException ?? e).Message); } }
static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
static AdditionalHostilitySettings Entry(string role) => new()
{
    BotRole = role, AlwaysEnemies = ["bossKilla"], AlwaysFriends = ["gifter"], Neutral = ["marksman"], Warn = ["sectactPriestEvent"],
    ChancedEnemies = [new() { Role = "assault", EnemyChance = 80 }], BearEnemyChance = 75, UsecEnemyChance = 75,
};
static LocationBase Map(params string[] roles)
{
    var map = (LocationBase)RuntimeHelpers.GetUninitializedObject(typeof(LocationBase));
    map.BotLocationModifier = (BotLocationModifier)RuntimeHelpers.GetUninitializedObject(typeof(BotLocationModifier));
    if (roles.Length > 0) map.BotLocationModifier.AdditionalHostilitySettings = roles.Select(Entry).ToList();
    return map;
}
static string Roles(LocationBase map) => string.Join(",", map.BotLocationModifier.AdditionalHostilitySettings?.Select(x => x.BotRole) ?? []);
static LocationBase High() => Map("pmcBEAR", "pmcUSEC", "assault");

Test("missing table gets only the two PMC entries", () => { var low = Map(); PmcHostility.Fill(low, High()); Check(Roles(low) == "pmcUSEC,pmcBEAR", Roles(low)); });
Test("existing entries are left alone", () => { var map = High(); var before = map.BotLocationModifier.AdditionalHostilitySettings; Check(PmcHostility.Fill(map, High()).Count == 0, "added"); Check(ReferenceEquals(before, map.BotLocationModifier.AdditionalHostilitySettings), "list replaced"); });
Test("only the missing side is added, twice changes nothing", () => { var low = Map("PMCbear"); PmcHostility.Fill(low, High()); PmcHostility.Fill(low, High()); Check(Roles(low) == "PMCbear,pmcUSEC", Roles(low)); });
Test("donor map is not changed through the copy", () =>
{
    LocationBase low = Map(), high = High(); PmcHostility.Fill(low, high);
    foreach (var e in low.BotLocationModifier.AdditionalHostilitySettings!) { e.AlwaysEnemies!.Add("x"); e.AlwaysFriends!.Add("x"); e.Neutral!.Add("x"); e.ChancedEnemies![0].EnemyChance = 1; e.BearEnemyChance = 1; }
    Check(high.BotLocationModifier.AdditionalHostilitySettings!.All(e => e.AlwaysEnemies!.Count == 1 && e.AlwaysFriends!.Count == 1 && e.Neutral!.Count == 1 && e.ChancedEnemies![0].EnemyChance == 80 && e.BearEnemyChance == 75), "donor changed");
});
Test("no donor or no location is harmless", () => { Check(PmcHostility.Fill(Map(), null).Count == 0 && PmcHostility.Fill(null, High()).Count == 0 && PmcHostility.Fill(Map(), Map()).Count == 0, "added"); });
Test("SPT fills in the user's pmc.json afterwards", () =>
{
    var low = Map(); PmcHostility.Fill(low, High());
    var cfg = (PmcConfig)RuntimeHelpers.GetUninitializedObject(typeof(PmcConfig));
    cfg.HostilitySettings = new() { ["pmcusec"] = new() { BearEnemyChance = 63 }, ["pmcbear"] = new() { UsecEnemyChance = 64 } };
    var type = typeof(LocationLifecycleService); var svc = RuntimeHelpers.GetUninitializedObject(type);
    type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance).Single(f => f.FieldType == typeof(PmcConfig)).SetValue(svc, cfg);
    type.GetMethod("AdjustBotHostilitySettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(svc, [low]);
    var t = low.BotLocationModifier.AdditionalHostilitySettings!.ToDictionary(x => x.BotRole);
    Check(t["pmcUSEC"].BearEnemyChance == 63 && t["pmcBEAR"].UsecEnemyChance == 64, "pmc.json not applied");
});
static void Adjust(LocationBase map, PmcConfig cfg)
{
    var type = typeof(LocationLifecycleService); var svc = RuntimeHelpers.GetUninitializedObject(type);
    type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance).Single(f => f.FieldType == typeof(PmcConfig)).SetValue(svc, cfg);
    type.GetMethod("AdjustBotHostilitySettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(svc, [map]);
}
static PmcConfig Cfg(params ChancedEnemy[] chances)
{
    var cfg = (PmcConfig)RuntimeHelpers.GetUninitializedObject(typeof(PmcConfig));
    cfg.HostilitySettings = new() { ["pmcusec"] = new() { BearEnemyChance = 100, ChancedEnemies = [.. chances] }, ["pmcbear"] = new() { UsecEnemyChance = 100, ChancedEnemies = [.. chances] } };
    return cfg;
}
static string Chances(LocationBase map, string role) => string.Join(",", map.BotLocationModifier.AdditionalHostilitySettings!.First(x => x.BotRole == role).ChancedEnemies?.Select(x => $"{x.Role}:{x.EnemyChance}") ?? []);
Test("SPT still clears the scav chance on its own", () => { var map = High(); Adjust(map, Cfg()); Check(!Chances(map, "pmcUSEC").Contains("assault"), "SPT keeps it now - this fix can go: " + Chances(map, "pmcUSEC")); });
Test("the map's scav chance comes back for both sides", () => { var map = High(); var kept = PmcHostility.MapChances(map); Adjust(map, Cfg()); Check(PmcHostility.RestoreMapChances(map, kept).Count == 1, "not reported"); Check(Chances(map, "pmcUSEC").Contains("assault:80") && Chances(map, "pmcBEAR").Contains("assault:80"), Chances(map, "pmcUSEC")); });
Test("a second mod doing the same adds nothing", () => { var map = High(); var kept = PmcHostility.MapChances(map); Adjust(map, Cfg()); PmcHostility.RestoreMapChances(map, kept); var once = Chances(map, "pmcUSEC"); Check(PmcHostility.RestoreMapChances(map, kept).Count == 0 && Chances(map, "pmcUSEC") == once, "added twice"); });
Test("a chance set in pmc.json wins", () => { var map = High(); var kept = PmcHostility.MapChances(map); Adjust(map, Cfg(new ChancedEnemy { Role = "assault", EnemyChance = 5 })); PmcHostility.RestoreMapChances(map, kept); Check(Chances(map, "pmcUSEC") == "assault:5", Chances(map, "pmcUSEC")); });
Test("always friends stay friends", () => { var map = High(); var kept = PmcHostility.MapChances(map); Adjust(map, Cfg()); foreach (var e in map.BotLocationModifier.AdditionalHostilitySettings!) e.AlwaysFriends = ["assault"]; Check(PmcHostility.RestoreMapChances(map, kept).Count == 0, "added"); });
Test("no table, no harm", () => { Check(PmcHostility.MapChances(null).Count == 0 && PmcHostility.MapChances(Map()).Count == 0 && PmcHostility.RestoreMapChances(Map(), PmcHostility.MapChances(High())).Count == 0 && PmcHostility.RestoreMapChances(High(), null).Count == 0, "added"); });
static HostilityPlan Plan(string json) => HostilityPlan.Read(System.Text.Json.Nodes.JsonNode.Parse(json));
static LocationBase Raid(HostilityPlan plan) { var map = High(); PmcHostilityPatch.Plan = () => plan; PmcHostilityPatch.Donor = High; PmcHostilityPatch.Prefix(map, out var state); Adjust(map, Cfg()); PmcHostilityPatch.Postfix(map, state); return map; }
static int Look(LocationBase map, string a, string b) => FactionHostility.Look(map, a, b, _ => null);
Test("default fills the gaps on both sides", () => { var m = Raid(HostilityPlan.Default); foreach (var (a, b) in new[] { ("pmcUSEC", "vsRF"), ("vsRF", "pmcBEAR"), ("pmcBEAR", "blackDivision"), ("bossWedge", "vsRF"), ("vsRF", "bossWedge") }) Check(Look(m, a, b) == 100, $"{a}>{b} {Look(m, a, b)}"); Check(Look(m, "pmcUSEC", "assault") == 80, "scav chance"); });
Test("leave alone changes nothing", () => { var m = Raid(Plan("{\"mode\":\"off\"}")); Check(Look(m, "pmcUSEC", "vsRF") == 0 && Look(m, "pmcUSEC", "assault") == 0, "touched"); });
Test("own pairs win, and a mod that restores map chances afterwards cannot undo a neutral", () =>
{
    var m = Raid(Plan("{\"mode\":\"custom\",\"pairs\":{\"usec>scav\":{\"k\":\"neutral\"},\"usec>russian\":{\"k\":\"friend\"}}}"));
    PmcHostility.RestoreMapChances(m, PmcHostility.MapChances(High()));
    Check(Look(m, "pmcUSEC", "assault") == 0 && Look(m, "pmcUSEC", "vsRF") == -1 && Look(m, "pmcBEAR", "assault") == 80, "lost");
    Check(m.BotLocationModifier.AdditionalHostilitySettings!.First(x => x.BotRole == "pmcUSEC").Neutral!.Contains(FactionHostility.Marker), "no marker");
});
Test("a percentage is marked as the user's own, so the client rolls it for each group", () =>
{
    var m = Raid(Plan("{\"mode\":\"custom\",\"pairs\":{\"usec>scav\":{\"k\":\"chance\",\"e\":43,\"f\":0}}}"));
    var usec = m.BotLocationModifier.AdditionalHostilitySettings!.First(x => x.BotRole == "pmcUSEC"); var bear = m.BotLocationModifier.AdditionalHostilitySettings!.First(x => x.BotRole == "pmcBEAR");
    Check(Chances(m, "pmcUSEC").Contains("assault:43") && usec.Neutral!.Contains("assault") && Look(m, "pmcUSEC", "assault") == 43, "not marked");
    Check(bear.Neutral?.Contains("assault") != true, "marked a side the user left alone");
});
Test("settings survive the file", () => { var p = Plan("{\"mode\":\"custom\",\"pairs\":{\"boss>scav\":{\"k\":\"chance\",\"e\":30,\"f\":20}}}"); var q = HostilityPlan.Read(System.Text.Json.Nodes.JsonNode.Parse(p.Write().ToJsonString())); Check(q.Mode == "custom" && q.Pairs["boss>scav"] == new HostilityRule("chance", 30, 20), "lost"); });
Test("SeasonBackport's bosses join the bosses side only when the mod is there", () =>
{
    // The game cannot read a role name it does not know, so without the mod the names must not reach a raid.
    const string own = "{\"mode\":\"custom\",\"pairs\":{\"boss>scav\":{\"k\":\"friend\"},\"usec>boss\":{\"k\":\"friend\"}}}";
    static bool Named(LocationBase m) => m.BotLocationModifier.AdditionalHostilitySettings!.Any(e => e.BotRole.Contains("Povadyr") || e.AlwaysFriends?.Any(x => x.Contains("Povadyr")) == true);
    Check(!Named(Raid(Plan(own))), "written without the mod");
    FactionHostility.AddSeasonBosses(); FactionHostility.AddSeasonBosses();
    Check(FactionHostility.Side("boss")!.Roles.Count(x => x.Contains("Povadyr")) == 3, "not added once");
    var m = Raid(Plan(own));
    foreach (var role in new[] { "bossPovadyr", "followerPovadyr", "followerPovadyrPhantom" }) Check(Look(m, role, "assault") == -1 && Look(m, "pmcUSEC", role) == -1, role);
    Check(!Named(Raid(HostilityPlan.Default)), "default values touched");
});
Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
