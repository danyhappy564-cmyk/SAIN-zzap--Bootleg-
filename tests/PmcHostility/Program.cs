// Ground Zero (sandbox) PMC hostility: dotnet run --project tests/PmcHostility -c Release
using System.Reflection;
using System.Runtime.CompilerServices;
using SAINServerMod;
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
Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
