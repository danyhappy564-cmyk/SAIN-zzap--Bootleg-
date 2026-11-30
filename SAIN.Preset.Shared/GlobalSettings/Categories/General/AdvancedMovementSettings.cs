using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

/// <summary>
/// zzap (2026-11-30): bot slides/dives with Sage's Advanced Movement installed (optional soft dependency, not shipped with SAIN).
/// Without that mod every setting here is ignored and bots behave exactly as before.
/// </summary>
[DataContract]
public class AdvancedMovementSettings : SAINSettingsBase<AdvancedMovementSettings>, ISAINSettings
{
    [DataMember]
    [Name("Grenade Dive")]
    [Description("Needs Advanced Movement (by Sage) - does nothing without it. A bot that can't outrun a grenade any more (the moment it would drop prone) dives away from it instead when it is already moving, the lane ahead is open and the landing spot is on walkable ground, then ends up prone like before. Otherwise it just goes prone as always.")]
    public bool GrenadeDive = true;

    [DataMember]
    [Name("Grenade Dive: Chance")]
    [Description("Percent, rolled each time a dive would fit.")]
    [MinMax(0f, 100f, 1f)]
    public float GrenadeDiveChance = 60f;

    [DataMember]
    [Name("Cover Slide")]
    [Description("Needs Advanced Movement (by Sage) - does nothing without it. A bot sprinting to cover while the enemy is on it (shot at or seen in the last seconds) slides the last few meters into the cover spot: straight open lane, walkable all the way, no doors, stairs or water. Otherwise it runs in as always.")]
    public bool CoverSlide = true;

    [DataMember]
    [Name("Cover Slide: Chance")]
    [Description("Percent, rolled once per cover run that reaches the slide distance.")]
    [MinMax(0f, 100f, 1f)]
    public float CoverSlideChance = 30f;

    [DataMember]
    [Name("Cooldown Per Bot")]
    [Description("Seconds. After a slide or dive the same bot waits at least this long before the next one.")]
    [MinMax(2f, 120f, 1f)]
    public float CooldownSeconds = 12f;

    [DataMember]
    [Name("TEST MODE: Always Slide/Dive")]
    [Description("For testing only. Every slide/dive whose conditions are met is used (100% chance, 2 s cooldown). Turn it off for normal play.")]
    public bool TestModeAlways = false;
}
