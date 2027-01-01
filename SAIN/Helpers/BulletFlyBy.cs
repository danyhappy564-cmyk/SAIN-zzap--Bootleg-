using UnityEngine;

namespace SAIN.Helpers;

/// <summary>How close a bullet passed somebody (from SAIN 5.0.0 RC5.2, MIT).</summary>
internal static class BulletFlyBy
{
    // The game leaves CurrentPosition at the end of the frame's step, which can be many meters past the wall or
    // body that stopped the bullet.
    public static Vector3 EndOfStretch(bool finished, bool hitSomething, Vector3 hitPoint, Vector3 currentPosition)
    {
        return finished && hitSomething ? hitPoint : currentPosition;
    }

    // Miss distance between a point and the stretch a bullet flew this frame. False while the bullet is still
    // closing in (the nearest point is where it is now), so the next stretch can come nearer.
    public static bool TryGetMiss(Vector3 from, Vector3 to, Vector3 point, bool finished, out float distance)
    {
        Vector3 travel = to - from;
        float lengthSqr = travel.sqrMagnitude;
        float along = lengthSqr > 0f ? Mathf.Clamp01(Vector3.Dot(point - from, travel) / lengthSqr) : 1f;
        distance = (point - (from + travel * along)).magnitude;
        return finished || along < 1f;
    }
}
