using System.Reflection;
using HarmonyLib;
using SAINServerMod.Hostility;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Eft.Common;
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
            list.Add(FactionHostility.Copy(entry));
            added.Add(role);
        }
        if (added.Count > 0)
        {
            target.AdditionalHostilitySettings = list;
        }
        return added;
    }

    /// <summary>The map's own chances of the PMC entries, taken before SPT clears them. Role → chance per enemy role.</summary>
    public static Dictionary<string, List<ChancedEnemy>> MapChances(LocationBase? location)
    {
        var kept = new Dictionary<string, List<ChancedEnemy>>(StringComparer.OrdinalIgnoreCase);
        if (location?.BotLocationModifier?.AdditionalHostilitySettings is not { } list)
        {
            return kept;
        }
        foreach (var role in _pmcRoles)
        {
            if (Find(list, role)?.ChancedEnemies is { } chances)
            {
                kept[role] = chances.Select(x => x with { }).ToList();
            }
        }
        return kept;
    }

    /// <summary>
    /// zzap 2026-12-27: SPT clears the PMC entries' chances and writes back only the two PMC sides from pmc.json. The map's chance
    /// to be hostile to scavs (assault, assaultGroup: 70-100%) was lost, so the game fell back to "warn" and PMCs rarely shot scavs
    /// first. Only roles pmc.json (or another mod) left open get the map's value back. Returns what was put back.
    /// Gravity 2.0.6 does the same; whichever runs second finds the role already there and adds nothing.
    /// </summary>
    public static IReadOnlyList<string> RestoreMapChances(LocationBase? location, IReadOnlyDictionary<string, List<ChancedEnemy>>? kept)
    {
        if (kept is null || location?.BotLocationModifier?.AdditionalHostilitySettings is not { } list)
        {
            return [];
        }
        HashSet<string> back = [];
        foreach (var (role, chances) in kept)
        {
            if (Find(list, role) is not { } entry)
            {
                continue;
            }
            foreach (var chance in chances)
            {
                if (entry.AlwaysEnemies?.Contains(chance.Role) == true || entry.AlwaysFriends?.Contains(chance.Role) == true)
                {
                    continue;
                }
                if (entry.ChancedEnemies?.Any(x => x.Role == chance.Role) == true)
                {
                    continue;
                }
                (entry.ChancedEnemies ??= []).Add(chance with { });
                back.Add($"{chance.Role} {chance.EnemyChance}%");
            }
        }
        return [.. back];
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

    /// <summary>zzap 1.1.3: what the relations page says (/sain/hostility).</summary>
    internal static Func<HostilityPlan>? Plan;

    /// <summary>While the page counts the default values: no log lines and none of the user's own pairs.</summary>
    [ThreadStatic]
    internal static bool Preview;

    private static HostilityPlan Now => Preview ? HostilityPlan.Default : Plan?.Invoke() ?? HostilityPlan.Default;

    private static void Say(string message)
    {
        if (!Preview)
        {
            Info?.Invoke(message);
        }
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(LocationLifecycleService), "AdjustBotHostilitySettings");
    }

    [PatchPrefix]
    public static void Prefix(LocationBase location, out Dictionary<string, List<ChancedEnemy>>? __state)
    {
        __state = null;
        try
        {
            if (Now.Mode == HostilityPlan.Off)
            {
                return;
            }
            var added = PmcHostility.Fill(location, Donor?.Invoke());
            if (added.Count > 0)
            {
                Say($"[SAIN] {location.Id}: added the PMC hostility entries missing from the SPT map data ({string.Join(", ", added)})");
            }
            __state = PmcHostility.MapChances(location);
        }
        catch (Exception ex)
        {
            Warn?.Invoke($"[SAIN] Could not add the PMC hostility entries: {ex.Message}");
        }
    }

    // first of the postfixes: the simulation lab rewrites the table for its raids after this one
    [PatchPostfix]
    [HarmonyPriority(Priority.First)]
    public static void Postfix(LocationBase location, Dictionary<string, List<ChancedEnemy>>? __state)
    {
        try
        {
            var plan = Now;
            if (plan.Mode == HostilityPlan.Off)
            {
                return;
            }
            var back = PmcHostility.RestoreMapChances(location, __state);
            if (back.Count > 0)
            {
                Say($"[SAIN] {location.Id}: restored the map's chance for PMCs to be hostile to scavs ({string.Join(", ", back)})");
            }
            var filled = FactionHostility.FillGaps(location);
            if (filled.Count > 0)
            {
                Say($"[SAIN] {location.Id}: filled hostility the map data leaves out ({string.Join(", ", filled)})");
            }
            var own = Preview ? [] : FactionHostility.Apply(location, plan, () => Random.Shared.Next(100));
            if (own.Count > 0)
            {
                Say($"[SAIN] {location.Id}: your own bot relations ({string.Join(", ", own)})");
            }
        }
        catch (Exception ex)
        {
            Warn?.Invoke($"[SAIN] Could not set the relations between bots: {ex.Message}");
        }
    }
}
