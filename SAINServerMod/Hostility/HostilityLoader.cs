using HarmonyLib;
using SAINServerMod.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.InRaid;

namespace SAINServerMod.Hostility;

[Injectable(TypePriority = OnLoadOrder.PostLoad + 5)]
public sealed class PmcHostilityLoader(
    LocationTable locationTable,
    SainServerConfigService serverConfig,
    ISptLogger<PmcHostilityLoader> logger
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PmcHostilityPatch.Donor = () => locationTable.GetLocation(PmcHostility.DonorMap)?.Base;
            PmcHostilityPatch.Plan = () => HostilityPlan.Read(serverConfig.Config.Hostility);
            PmcHostilityPatch.Info = message => logger.Info(message);
            PmcHostilityPatch.Warn = message => logger.Warning(message);
            new PmcHostilityPatch().Enable();
        }
        catch (Exception ex)
        {
            logger.Error($"[SAIN] Relations between bots are left to the server: {ex.Message}");
        }
        return Task.CompletedTask;
    }
}

/// <summary>The relations raids use without the user's own pairs, for the page. Counted once per server start: it only depends on the map data and pmc.json.</summary>
[Injectable(InjectionType.Singleton)]
public sealed class HostilityDefaults(LocationTable locations, BotTable bots, LocationLifecycleService life)
{
    private readonly Lazy<Dictionary<string, int[]>> _values = new(() =>
    {
        var step = AccessTools.Method(typeof(LocationLifecycleService), "AdjustBotHostilitySettings");
        PmcHostilityPatch.Preview = true;
        try
        {
            return FactionHostility.Defaults(Maps.Select(id => locations.GetLocation(id)?.Base), map => step.Invoke(life, [map]), bots);
        }
        finally
        {
            PmcHostilityPatch.Preview = false;
        }
    });

    private static readonly string[] Maps =
    [
        "bigmap", "factory4_day", "factory4_night", "interchange", "laboratory", "labyrinth", "lighthouse", "rezervbase",
        "sandbox", "sandbox_high", "shoreline", "tarkovstreets", "woods", "terminal", "icebreaker",
    ];

    public Dictionary<string, int[]> Values => _values.Value;
}
