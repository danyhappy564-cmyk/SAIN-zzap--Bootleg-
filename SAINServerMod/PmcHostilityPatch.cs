using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.InRaid;

namespace SAINServerMod;

/// <summary>
/// zzap fork 1.1.0: SPT 5.0's data for Ground Zero below level 21 (sandbox) has no PMC hostility entries, and SPT only edits
/// entries that exist (AdjustBotHostilitySettings), so USEC and BEAR never got their pmc.json hostility on that map.
/// The missing PMC entries are copied from the same terrain (sandbox_high) right before SPT fills in the user's pmc.json values.
/// </summary>
public static class PmcHostility
{
    public const string DonorMap = "sandbox_high";
    private static readonly string[] _pmcRoles = ["pmcUSEC", "pmcBEAR"];

    /// <summary>Adds the PMC entries that are missing and returns their names. Existing entries and the donor stay untouched.</summary>
    public static IReadOnlyList<string> Fill(LocationBase? location, LocationBase? donor)
    {
        if (
            location?.BotLocationModifier is not { } target
            || donor?.BotLocationModifier?.AdditionalHostilitySettings is not { } source
        )
        {
            return [];
        }
        var list = target.AdditionalHostilitySettings?.ToList() ?? [];
        List<string> added = [];
        foreach (var role in _pmcRoles)
        {
            if (Find(list, role) is not null || Find(source, role) is not { } entry)
            {
                continue;
            }
            list.Add(
                entry with
                {
                    AlwaysEnemies = [.. entry.AlwaysEnemies ?? []], // SPT adds to this one without a null check
                    AlwaysFriends = entry.AlwaysFriends is null ? null : [.. entry.AlwaysFriends],
                    Neutral = entry.Neutral is null ? null : [.. entry.Neutral],
                    Warn = entry.Warn?.ToList(),
                    ChancedEnemies = entry.ChancedEnemies?.Select(x => x with { }).ToList(),
                }
            );
            added.Add(role);
        }
        if (added.Count > 0)
        {
            target.AdditionalHostilitySettings = list;
        }
        return added;
    }

    private static AdditionalHostilitySettings? Find(IEnumerable<AdditionalHostilitySettings> list, string role)
    {
        return list.FirstOrDefault(x => string.Equals(x?.BotRole, role, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Kept apart from SimLab on purpose: this has to work in normal raids even when the simulation lab fails to load.</summary>
public sealed class PmcHostilityPatch() : AbstractPatch("zzap.SAIN.PmcHostilityPatch")
{
    internal static Func<LocationBase?>? Donor;
    internal static Action<string>? Info;
    internal static Action<string>? Warn;

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(LocationLifecycleService), "AdjustBotHostilitySettings");
    }

    [PatchPrefix]
    public static void Prefix(LocationBase location)
    {
        try
        {
            var added = PmcHostility.Fill(location, Donor?.Invoke());
            if (added.Count > 0)
            {
                Info?.Invoke($"[SAIN] {location.Id}: added the PMC hostility entries missing from the SPT map data ({string.Join(", ", added)})");
            }
        }
        catch (Exception ex)
        {
            Warn?.Invoke($"[SAIN] Could not add the PMC hostility entries: {ex.Message}");
        }
    }
}

[Injectable(TypePriority = OnLoadOrder.PostLoad + 5)]
public sealed class PmcHostilityLoader(LocationTable locationTable, ISptLogger<PmcHostilityLoader> logger) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PmcHostilityPatch.Donor = () => locationTable.GetLocation(PmcHostility.DonorMap)?.Base;
            PmcHostilityPatch.Info = message => logger.Info(message);
            PmcHostilityPatch.Warn = message => logger.Warning(message);
            new PmcHostilityPatch().Enable();
        }
        catch (Exception ex)
        {
            logger.Error($"[SAIN] Ground Zero PMC hostility fix is off: {ex.Message}");
        }
        return Task.CompletedTask;
    }
}
