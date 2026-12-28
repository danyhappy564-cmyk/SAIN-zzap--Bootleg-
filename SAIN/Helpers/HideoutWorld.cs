using System;
using EFT;

namespace SAIN.Helpers;

/// <summary>
/// One answer to "is this world the hideout?". The class alone is not enough: a patch on the shared GameWorld.Create body turns
/// the hideout into an ordinary local world whose location is named "hideout". It has no location name yet while it is created.
/// </summary>
internal static class HideoutWorld
{
    private const string LocationName = "hideout";

    internal static bool Is(GameWorld world)
    {
        return world != null
            && (Il2.Is<HideoutGameWorld>(world) || string.Equals(world.LocationId, LocationName, StringComparison.OrdinalIgnoreCase));
    }
}
