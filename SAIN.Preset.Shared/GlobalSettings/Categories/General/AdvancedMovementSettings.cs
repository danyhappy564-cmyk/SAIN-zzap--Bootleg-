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

    // zzap 11-30 (user): slides when rushing in shooting (#117), when running away, and a dive when it's desperate (#118).
    [DataMember]
    [Name("Rush Slide")]
    [Description("Needs Advanced Movement (by Sage). An aggressive bot (GigaChad, Chad, Wreckless) sprinting at an enemy it just got eyes on, 5.5-12 m ahead, slides at it and shoots from the hip on the way in.")]
    public bool RushSlide = true;

    [DataMember]
    [Name("Rush Slide: Chance")]
    [Description("Percent, rolled once per enemy a rushing bot gets eyes on.")]
    [MinMax(0f, 100f, 1f)]
    public float RushSlideChance = 35f;

    [DataMember]
    [Name("Retreat Slide")]
    [Description("Needs Advanced Movement (by Sage). A bot sprinting away from an enemy that is on it (shot at in the last 2 s or seen) slides on the way, alternating left and right of its run so a chain of them zig-zags.")]
    public bool RetreatSlide = true;

    [DataMember]
    [Name("Retreat Slide: Chance")]
    [Description("Percent, rolled at most every 1.5 s while the bot runs away under pressure.")]
    [MinMax(0f, 100f, 1f)]
    public float RetreatSlideChance = 35f;

    [DataMember]
    [Name("Desperate Dive")]
    [Description("Needs Advanced Movement (by Sage). A bot sprinting to cover while badly hurt or taking hits (see below) dives ahead and goes prone - only where the landing spot is out of the enemy's sight and there is room to lie down.")]
    public bool DesperateDive = true;

    [DataMember]
    [Name("Desperate Dive: Chance")]
    [Description("Percent, rolled at most every 1.5 s while it fits.")]
    [MinMax(0f, 100f, 1f)]
    public float DesperateDiveChance = 50f;

    [DataMember]
    [Name("Desperate Dive: Hits In 2 Seconds")]
    [Description("Hits taken within 2 seconds that count as desperate even when health is still fine. Badly injured or dying always counts.")]
    [MinMax(1f, 10f, 1f)]
    public float DesperateDiveHits = 3f;

    [DataMember]
    [Name("Cooldown Per Bot")]
    [Description("Seconds. After a slide or dive the same bot waits at least this long before the next one.")]
    [MinMax(2f, 120f, 1f)]
    public float CooldownSeconds = 12f;

    // zzap 11-30 (user): bot types with their own animations never slide/dive (infected incl. zombie Tagilla, Killa,
    // Tagilla - fixed in code); every other type can be switched off here.
    [DataMember]
    [Name("Bot Type: PMCs")]
    [Description("PMC bots (USEC / BEAR) may slide and dive.")]
    public bool AllowPmc = true;

    [DataMember]
    [Name("Bot Type: Scavs")]
    [Description("Scav bots may slide and dive.")]
    public bool AllowScav = true;

    [DataMember]
    [Name("Bot Type: Raiders")]
    [Description("Raiders may slide and dive.")]
    public bool AllowRaider = true;

    [DataMember]
    [Name("Bot Type: Rogues")]
    [Description("Rogues may slide and dive.")]
    public bool AllowRogue = true;

    [DataMember]
    [Name("Bot Type: Boss Guards")]
    [Description("Boss followers and guards (incl. the Goons' followers) may slide and dive.")]
    public bool AllowFollowers = true;

    [DataMember]
    [Name("Bot Type: Bosses")]
    [Description("Bosses may slide and dive. Off by default. Killa and Tagilla (all variants) never do - they have their own moves.")]
    public bool AllowBosses = false;

    [DataMember]
    [Name("Bot Type: Cultists")]
    [Description("Cultists may slide and dive. Off by default.")]
    public bool AllowCultists = false;

    [DataMember]
    [Name("Bot Type: Other Special Bots")]
    [Description("Event and special bots (Santa, arena fighters, crazy Scavs and the like) may slide and dive. Off by default. Infected (zombies, incl. zombie Tagilla) never do.")]
    public bool AllowOtherSpecial = false;

    [DataMember]
    [Name("TEST MODE: Always Slide/Dive")]
    [Description("For testing only. Every slide/dive whose conditions are met is used (100% chance, 2 s cooldown). Turn it off for normal play.")]
    public bool TestModeAlways = false;
}
