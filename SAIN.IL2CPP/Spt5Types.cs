using System;
using Il2CppInterop.Runtime.Injection;

namespace SAIN;

/// <summary>
/// The game only knows the C# components it was told about: gameObject.AddComponent on one it was not fails. Base classes first.
/// </summary>
internal static class Spt5Types
{
    internal static void Register()
    {
        foreach (Type type in new[]
        {
            typeof(Components.BotComponentBase),
            typeof(Components.BotComponent),
            typeof(Components.PlayerComponentSpace.PlayerComponent),
            typeof(Components.GameWorldComponent),
            typeof(Components.BotManagerComponent),
            typeof(Components.CoverFinder.CoverFinderComponent),
            typeof(Components.Extract.ExtractFinderComponent),
            typeof(SAINComponent.Classes.WeaponFunction.GrenadeVelocityTracker),
        })
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(type))
            {
                ClassInjector.RegisterTypeInIl2Cpp(type);
            }
        }
    }
}
