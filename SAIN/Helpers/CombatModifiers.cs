using UnityEngine;

namespace SAIN.Helpers;

/// <summary>Small modifier rules without game types, so they can be tested outside the game (from SAIN 5.0.0 RC5.2, MIT).</summary>
internal static class CombatModifiers
{
    // Aim time is divided by the aim multiplier, so a recoil penalty (1 or higher) has to be inverted.
    public static float InjuryAim(float recoilPenalty)
    {
        return 1f / recoilPenalty;
    }

    // The shooter's own stance steadies its aim.
    public static float PoseAim(bool prone, float poseLevel, float proneMulti, float crouchMulti)
    {
        return prone ? proneMulti : Mathf.Lerp(crouchMulti, 1f, poseLevel);
    }

    // Time to spot grows from 1x up close to the full penalty at long range. The penalty already includes the 1.
    public static float DistanceScaledPenalty(float penalty, float distance, float minDist, float maxDist)
    {
        return Mathf.Lerp(1f, penalty, Mathf.InverseLerp(minDist, maxDist, distance));
    }

    // A faster reaction has a floor, but never one above the original time.
    public static float FasterAim(float fasterTime, float minimum, float original)
    {
        return Mathf.Max(fasterTime, Mathf.Min(minimum, original));
    }

    // Full strength up to half the range, then fading to nothing at the end of it. Night vision makes a visible light worse.
    public static float DazzleStrength(float distance, float maxRange, bool nightVision)
    {
        float half = maxRange / 2f;
        float strength = maxRange <= 0f ? 0f : 1f - Mathf.Clamp01((distance - half) / half);
        return nightVision ? strength * 1.5f : strength;
    }

    // No dazzle leaves the bot as it was (1), full strength gives the preset's value. A light never makes a bot aim better.
    public static float DazzleCoef(float strength, float full)
    {
        return Mathf.Max(1f, 1f + (full - 1f) * strength);
    }

    public static float Resist(float amount, float resistance)
    {
        return Mathf.Lerp(amount, 0f, Mathf.Clamp01(resistance));
    }

    // Strength scales how far a coefficient is from 1, so a penalty never turns into a bonus.
    public static float SuppressionCoef(float coef, float strength)
    {
        return Mathf.Max(0.01f, 1f + (coef - 1f) * strength);
    }
}
