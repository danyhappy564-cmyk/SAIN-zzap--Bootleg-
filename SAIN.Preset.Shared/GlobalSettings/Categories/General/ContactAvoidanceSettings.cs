using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

/// <summary>
/// zzap 8.2 (from COMET 1.3.0 A14 by Chazut, MIT): fight withdrawal after a setback and avoiding contacts worth avoiding.
/// zzap 1.1.3 adds the wounded conditions (untreated wound, badly hurt) and a retreat without cover.
/// </summary>
[DataContract]
public class ContactAvoidanceSettings : SAINSettingsBase<ContactAvoidanceSettings>, ISAINSettings
{
    [DataMember]
    [Name("Withdraw After A Setback")]
    [Description("A setback in a fight - a squadmate seen going down, being outnumbered, or running low on usable ammunition - gets one roll by personality. On a hit the bot runs to cover away from the threat (toward its squad), holds it and only fires back at an enemy shooting at it or facing it. The choice lasts the whole fight (from COMET 1.3.0 by Chazut).")]
    public bool Withdraw = true;

    [DataMember]
    [Name("Withdraw On Squad Loss")]
    [Description("A squadmate the bot saw going down (within 80 m, in front, clear line) is a setback. The last one standing weighs more, a whole squad lost most.")]
    public bool WithdrawOnLoss = true;

    [DataMember]
    [Name("Withdraw When Outnumbered")]
    [Description("More fresh enemies within 120 m than the bot and its squadmates within 35 m is a setback.")]
    public bool WithdrawOutnumbered = true;

    [DataMember]
    [Name("Withdraw On Low Ammo")]
    [Description("After the fight has gone on a while (Fight Time Before Ammo Check), no gun left with more than Low Ammo Rounds rounds it can actually fire is a setback.")]
    public bool WithdrawOnLowAmmo = true;

    [DataMember]
    [Name("Withdraw When A Wound Can't Be Treated")]
    [Description("A bleed, a fracture, a lost limb or low health that nothing the bot carries can treat is a setback (weight 65 %).")]
    [NewIn("rebuild1.1.3")]
    public bool WithdrawUntreated = true;

    [DataMember]
    [Name("Withdraw Without Cover")]
    [Description("With no cover to fall back to, a withdrawing bot runs 6 to 13 m away from the enemy instead of dropping the withdrawal (from SAIN 5.0.0-rc4 by Chazut).")]
    [NewIn("rebuild1.1.3")]
    public bool WithdrawWithoutCover = true;

    [DataMember]
    [Name("Coward Withdraw Chance")]
    [Description("Percent before the setback weight (whole squad lost 100 %, outnumbered 70 %, low ammo 65 %, last squadmate 60 %, one squadmate 35 %).")]
    [MinMax(0f, 100f, 1f)]
    public float CowardWithdrawal = 75f;

    [DataMember]
    [Name("Rat Withdraw Chance")]
    [Description("Percent before the setback weight. Timmy and Snapping Turtle use the middle of Rat and Normal.")]
    [MinMax(0f, 100f, 1f)]
    public float RatWithdrawal = 60f;

    [DataMember]
    [Name("Normal Withdraw Chance")]
    [Description("Percent before the setback weight, for every personality not named in the other chances.")]
    [MinMax(0f, 100f, 1f)]
    public float NormalWithdrawal = 30f;

    [DataMember]
    [Name("Aggressive Withdraw Chance")]
    [Description("Percent before the setback weight for Chad, GigaChad and Wreckless.")]
    [MinMax(0f, 100f, 1f)]
    public float AggressiveWithdrawal = 10f;

    [DataMember]
    [Name("Cargo Bonus")]
    [Description("Percent added to a withdrawal chance while the bot carries valuable cargo (Valuable Cargo Line).")]
    [MinMax(0f, 100f, 1f)]
    public float CargoBonus = 10f;

    [DataMember]
    [Name("Extract Bonus")]
    [Description("Percent added to a withdrawal chance while the bot is on its way out of the raid.")]
    [MinMax(0f, 100f, 1f)]
    public float ExtractBonus = 15f;

    [DataMember]
    [Name("Withdrawal Hold Time")]
    [Description("Seconds a withdrawal lasts, counted again once the bot is in its withdrawal cover.")]
    [MinMax(1f, 90f, 1f)]
    public float WithdrawalTime = 25f;

    [DataMember]
    [Name("Low Ammo Rounds")]
    [Description("A gun with this many usable rounds or fewer counts as low.")]
    [MinMax(1f, 30f, 1f)]
    public int WithdrawalAmmo = 6;

    [DataMember]
    [Name("Fight Time Before Ammo Check")]
    [Description("Seconds into a fight before low ammo can count as a setback.")]
    [MinMax(0f, 120f, 1f)]
    public float SupplyFightTime = 12f;

    [DataMember]
    [Name("Avoid Contacts")]
    [Description("A bot that sees an enemy first - one who has not shot at it for a minute - while carrying valuable cargo or on its way out may let him pass (stays still, holds fire) or break contact to cover for 12 s. Rats and Cowards may also let an AI scav pass that has not noticed them. Coward 40 %, Rat 32 %, Timmy / Snapping Turtle 18 %, Chad / GigaChad / Wreckless 4 %, others 12 %, +20 % with cargo, +25 % on the way out (from COMET 1.3.0 by Chazut).")]
    public bool AvoidContact = true;

    [DataMember]
    [Name("Avoid Contacts When Badly Hurt")]
    [Description("A badly hurt bot that sees an enemy first may let him pass or break contact too, +12 % (from SAIN 5.0.0-rc4 by Chazut).")]
    [NewIn("rebuild1.1.3")]
    public bool AvoidWhenHurt = true;

    [DataMember]
    [Name("Valuable Cargo Line")]
    [Description("Roubles of handbook value in the backpack, pockets and rig that count as valuable for a Timmy. Rat, Coward and Snapping Turtle x2, others x3, Chad and Wreckless x5, GigaChad x8.")]
    [MinMax(10000f, 10000000f, 1f)]
    public float ValuableCargo = 250000f;

    [DataMember]
    [Name("Chance Scale")]
    [Description("Multiplies every withdrawal and avoidance chance. 0 = both off.")]
    [MinMax(0f, 2f, 100f)]
    public float ChanceScale = 1f;

    [DataMember]
    [Name("PMCs Only")]
    [Description("Only PMC bots withdraw and avoid. Off = every SAIN bot.")]
    public bool PmcOnly = true;
}
