using System;

namespace SAIN.Helpers;

/// <summary>
/// Looks up a class of another mod by its full name. HarmonyX's AccessTools.TypeByName lists every class of every loaded
/// assembly when the mod isn't installed, which logs a ReflectionTypeLoadException warning; this only asks each assembly
/// for the one name.
/// </summary>
internal static class ModTypes
{
    internal static Type Find(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }
            Type type = assembly.GetType(fullName, false);
            if (type != null)
            {
                return type;
            }
        }
        return null;
    }
}
