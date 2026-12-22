using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.Models.Preset.Personalities;

namespace SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;

[DataContract]
public class SAINMindSettings : SAINSettingsBase<SAINMindSettings>, ISAINSettings
{
    [DataMember]
    [Category("Personality")]
    [Name("Personality Override")]
    [Description(
        "Always assign this personality to this bot type at the selected difficulty. Unassigned keeps normal assignment. Ignored if the personality is disabled. Black Division defaults to Chad/GigaChad; Wedge defaults to GigaChad. An explicit candidate pool takes precedence."
    )]
    public EPersonality PersonalityOverride = EPersonality.None;

    /// <summary>Null reads the legacy/default choice; empty means automatic; multiple choices are sampled once per bot.</summary>
    [DataMember]
    [Category("Personality")]
    [Name("Personality candidates")]
    [Description("Select one personality to fix it, several to choose equally at spawn, or none for automatic assignment.")]
    public System.Collections.Generic.List<EPersonality> PersonalityPool;

    // zzap (2026-10-23): use role IDs so Black Division defaults need no dependency on its DLL.
    public static EPersonality DefaultPersonalityOverride(ESainWildSpawnType type)
    {
        return SAIN.Preset.Shared.Preset.RoleFactions.IsWedge(type)
            ? EPersonality.GigaChad
            : EPersonality.None;
    }

    [DataMember]
    [Category("Personality")]
    [Name("Aggression Multiplier")]
    [Description(
        "How quickly bots will move to search for enemies after losing sight, and how carefully they will search. Higher number equals higher aggression."
    )]
    [MinMax(0.01f, 3f, 10f)]
    public float Aggression = 1f;

    [DataMember]
    [Category("Weapon Control")]
    [Name("Weapon Proficiency")]
    [Description(
        "How Well this bot can fire any weapon type, affects recoil, fire-rate, and burst length. Higher number equals harder bots."
    )]
    [Percentage01to99]
    public float WeaponProficiency = 0.5f;

    [DataMember]
    [Name("Suppression Resistance")]
    [Description(
        "Higher = Less affected by suppression. A Value of 0 means No Resistance. "
            + "A Value of 1 means Full Resistance. "
            + "The final resistance number is the mid-point between their personality and bot type resistance. "
            + "So a value of 0.25 for personality and a value of 0.75 for bot type would result in 0.5"
    )]
    [MinMax(0.0f, 1f, 100)]
    public float SuppressionResistance = 0f;

    [DataMember]
    [Category("Talk")]
    [Name("Talk Frequency")]
    [Description("How often to check if a bot wants to talk. Higher = More Delay between Talking.")]
    [MinMax(0f, 30f)]
    public float TalkFrequency = 1f;

    [DataMember]
    [Category("Talk")]
    [Name("Can Talk")]
    [Description("Off: this bot type says nothing. Breathing, and pain or death sounds stay.")]
    public bool CanTalk = true;

    [DataMember]
    [Category("Talk")]
    [Name("Bot Taunts")]
    [Description("Off: this bot type doesn't taunt or yell back. On: its personality's taunt settings decide.")]
    public bool BotTaunts = true;

    [DataMember]
    [Category("Talk")]
    [Name("Squad Talk")]
    [Description("Off: this bot type doesn't call out to its squad.")]
    public bool SquadTalk = true;

    [DataMember]
    [Category("Talk")]
    [Name("Squad Talk Frequency. Higher = More Delay between Talking.")]
    [Description("Seconds a squad member waits between voice lines. Higher = talks less often.")]
    [MinMax(0f, 60f)]
    public float SquadMemberTalkFreq = 3f;

    [DataMember]
    [Category("Talk")]
    [Name("Squad Leader Talk Frequency. Higher = More Delay between Talking.")]
    [Description("Seconds the squad leader waits between voice lines. Higher = talks less often.")]
    [MinMax(0f, 60f)]
    public float SquadLeadTalkFreq = 3f;

    [DataMember]
    [Category("Extract")]
    [Name("Enable Extracts")]
    [Description("On = this bot type may head for an extract late in the raid (the raid percentage limits below). Only while the global SAIN Extract Behavior is on - it is off in the zzap presets, so ORBIT or nobody handles extracts.")]
    public bool EnableExtracts = true;

    [DataMember]
    [Category("Extract")]
    [Name("Max Raid Percentage before Extract")]
    [Description(
        "The longest possible time before this bot can decide to move to extract. Based on total raid timer and time remaining. 60 min total raid time with 6 minutes remaining would be 10 percent"
    )]
    [MinMax(0f, 100f)]
    public float MaxExtractPercentage = 30f;

    [DataMember]
    [Category("Extract")]
    [Name("Min Raid Percentage before Extract")]
    [Description(
        "The longest possible time before this bot can decide to move to extract. Based on total raid timer and time remaining. 60 min total raid time with 6 minutes remaining would be 10 percent"
    )]
    [MinMax(0f, 100f)]
    public float MinExtractPercentage = 5f;
}
