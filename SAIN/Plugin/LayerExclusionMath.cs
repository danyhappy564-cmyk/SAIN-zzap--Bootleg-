using System.Collections.Generic;

namespace SAIN;

/// <summary>One exclusion BigBrain holds for a layer: these brains, for these roles.</summary>
public sealed class ExclusionPart<TRole>
{
    public List<string> Brains { get; }
    public List<TRole> Roles { get; }

    public ExclusionPart(IEnumerable<string> brains, IEnumerable<TRole> roles)
    {
        Brains = [.. brains];
        Roles = [.. roles];
    }
}

/// <summary>
/// zzap (2026-12-22, boss check raid): BigBrain's RestoreLayer drops a whole exclusion when both its brain list and its role
/// list differ from the request, and its RemoveLayer adds nothing when any part of the request is already covered. Setting one
/// bot type to the game's AI therefore gave every boss its "Bully Layer" / "Kill logic" / "TagillaMain" back. These work out
/// exactly which brain and role pairs are missing or have to survive. No game types, so the tests can run them.
/// </summary>
public static class LayerExclusionMath
{
    /// <summary>The brain and role pairs of the request that no part covers yet, with equal role lists grouped together.</summary>
    public static List<ExclusionPart<TRole>> Missing<TRole>(List<ExclusionPart<TRole>> parts, List<string> brains, List<TRole> roles)
    {
        List<ExclusionPart<TRole>> result = [];
        HashSet<string> seen = [];
        foreach (string brain in brains)
        {
            if (!seen.Add(brain))
            {
                continue;
            }
            HashSet<TRole> missing = [.. roles];
            foreach (ExclusionPart<TRole> part in parts)
            {
                if (part.Brains.Contains(brain))
                {
                    missing.ExceptWith(part.Roles);
                }
            }
            if (missing.Count == 0)
            {
                continue;
            }
            ExclusionPart<TRole> same = result.Find(x => missing.SetEquals(x.Roles));
            if (same != null)
            {
                same.Brains.Add(brain);
            }
            else
            {
                result.Add(new ExclusionPart<TRole>([brain], missing));
            }
        }
        return result;
    }

    public static bool Overlaps<TRole>(ExclusionPart<TRole> part, List<string> brains, List<TRole> roles)
    {
        return part.Brains.Exists(brains.Contains) && part.Roles.Exists(roles.Contains);
    }

    /// <summary>What has to stay excluded of the parts the request touches.</summary>
    public static List<ExclusionPart<TRole>> Survivors<TRole>(List<ExclusionPart<TRole>> parts, List<string> brains, List<TRole> roles)
    {
        List<ExclusionPart<TRole>> result = [];
        foreach (ExclusionPart<TRole> part in parts)
        {
            if (!Overlaps(part, brains, roles))
            {
                continue;
            }
            List<string> otherBrains = part.Brains.FindAll(x => !brains.Contains(x));
            if (otherBrains.Count > 0)
            {
                result.Add(new ExclusionPart<TRole>(otherBrains, part.Roles));
            }
            List<TRole> otherRoles = part.Roles.FindAll(x => !roles.Contains(x));
            if (otherRoles.Count > 0)
            {
                result.Add(new ExclusionPart<TRole>(part.Brains.FindAll(brains.Contains), otherRoles));
            }
        }
        return result;
    }
}
