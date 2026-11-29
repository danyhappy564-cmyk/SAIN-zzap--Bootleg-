using System;

namespace SAIN.Classes.Bot.Sense.Hearing;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - P01 "AI footstep range by gait", Shared/FootstepAudibility.cs):
/// how far a bot's step carries to another bot, by gait. EFT emits a sprint with volume 0.475 and a step with 0.85 at the same
/// 70 m base range, and SAIN multiplies range by volume, so a sprinting bot was heard closer than a walking one (COMET measured
/// 5.85 m vs 10.47 m on Factory; the 1st stage sim: 26 m vs 39 m on Customs). For bot footsteps the gait now sets the clear
/// range (headset: quiet 5 m, walk 20 m, sprint 30 m by default); the listener's gear and state, environment, occlusion and
/// floors still shorten it, and the preset's hard footstep cap and the difficulty distance multiplier no longer cut it first.
/// Pure functions so the offline sim links this file as is.
/// </summary>
public static class FootstepGaitRange
{
    public enum Gait { Quiet, Walk, Sprint }

    /// <summary>A crouched, prone or slow (a quarter of full speed or less) step is quiet; a zero speed reads as a walk, since
    /// EFT reports 0 in walking animation transitions (COMET).</summary>
    public static Gait GaitOf(bool sprint, bool crouchedOrProne, float speedNormal) =>
        sprint ? Gait.Sprint : crouchedOrProne || (speedNormal > 0f && speedNormal <= 0.25f) ? Gait.Quiet : Gait.Walk;

    public static float ClearRange(Gait gait, float quiet, float walk, float sprint) =>
        gait switch { Gait.Sprint => sprint, Gait.Quiet => quiet, _ => walk };

    /// <summary>One roll per step: always heard within 1 m (0.25 m without a headset), never past the effective range, a linear
    /// falloff toward max(range, 70 m / 40 m) in between, at least 1 %. Reads no preset cap.</summary>
    public static float Chance(float distance, float effectiveRange, bool hasHeadset)
    {
        if (!(distance >= 0f && distance <= effectiveRange && effectiveRange > 0f))
        {
            return 0f;
        }
        float near = hasHeadset ? 1f : 0.25f;
        if (distance <= near)
        {
            return 1f;
        }
        float far = Math.Max(effectiveRange, hasHeadset ? 70f : 40f);
        return Math.Max(0.01f, 1f - (distance - near) / (far - near));
    }
}
