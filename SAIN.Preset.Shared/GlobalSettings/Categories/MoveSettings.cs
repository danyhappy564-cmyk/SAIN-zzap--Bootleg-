using System.Collections.Generic;
using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories;

[DataContract]
public class MoveSettings : SAINSettingsBase<MoveSettings>, ISAINSettings
{
    [DataMember]
    [Name("Can Lean - Global")]
    [Description("Can any bot lean while peeking and while outside of cover?")]
    [Category("Movement Option Toggles")]
    public bool LEAN_TOGGLE = true;

    [DataMember]
    [Name("Can Lean in Cover - Global")]
    [Description("Can any bot lean while in cover?")]
    [Category("Movement Option Toggles")]
    public bool LEAN_INCOVER_TOGGLE = true;

    [DataMember]
    [Name("Can Jump - Global")]
    [Description("Can any bot Jump?")]
    [Category("Movement Option Toggles")]
    public bool JUMP_TOGGLE = true;

    [DataMember]
    [Name("Can Auto Pose - Global")]
    [Description("Does any bot automatically adjust their crouch height depending on objects between them and their enemy?")]
    [Category("Movement Option Toggles")]
    public bool AUTOCROUCH_TOGGLE = true;

    [DataMember]
    [Name("Can Go Prone - Global")]
    [Description("Can any bot go Prone at all?")]
    [Category("Movement Option Toggles")]
    public bool PRONE_TOGGLE = true;

    [DataMember]
    [Name("Can Go Prone from Suppression - Global")]
    [Description("Can any bot go Prone as a panic response to being suppressed?")]
    [Category("Movement Option Toggles")]
    public bool PRONE_SUPPRESS_TOGGLE = true;

    [DataMember]
    [Name("Can Vault - Global")]
    [Description("Can any bot Vault?")]
    [Category("Movement Option Toggles")]
    public bool VAULT_TOGGLE = true;

    [DataMember]
    [Name("Can Vault to get Unstuck - Global")]
    [Description("Can any bot Vault if they are stuck on map geometry?")]
    [Category("Movement Option Toggles")]
    public bool VAULT_UNSTUCK_TOGGLE = true;

    [DataMember]
    [Name("PMCs Sidestep at Long Range")]
    [Description("PMCs shooting from the open at more than 50 meters take a few steps to the side now and then, instead of standing still.")]
    [Category("Movement Option Toggles")]
    [NewIn("rebuild1.2.0")]
    public bool LONG_RANGE_SIDESTEP_TOGGLE = true;

    [DataMember]
    [Name("Time Between Long Range Sidesteps")]
    [Description("About how many seconds a PMC stands and shoots before the next sidestep. Lower makes them harder to hit.")]
    [Category("Movement Option Toggles")]
    [MinMax(0.5f, 10f, 100f)]
    [NewIn("rebuild1.2.0")]
    public float LONG_RANGE_SIDESTEP_PAUSE = 2f;

    [DataMember]
    [Name("Force Constant Sprint Speed")]
    [Description(
        "In vanilla, bot movement speed while sprinting is set to a constant speed, if this is disabled, bots will use the same movement speed calculations as a normal player."
    )]
    [Category("Sprinting")]
    [Advanced]
    [Hidden]
    public bool EditSprintSpeed = false;

    [DataMember]
    [Name("Not Moving Distance Threshold")]
    [Description("How far a bot can be from their last position before they are considered Not Moving. In Meters Squared")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 1.5f, 100f)]
    [Hidden]
    public float BotSprintNotMovingThreshold = 0.5f;

    [DataMember]
    [Name("Not Moving Check Frequency")]
    [Description("Seconds between checks for progress toward the next corner.")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 1.5f, 100f)]
    public float BotSprintNotMovingCheckFreq = 0.5f;

    [DataMember]
    [Name("Not Moving Vault Time")]
    [Description("If a bot is not moving for this length of time or longer, try vaulting to get themselves unstuck")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 1.5f, 100f)]
    public float BOT_NOMOVE_TRYVAULT_TIME = 0.5f;

    [DataMember]
    [Name("Not Moving Jump Time")]
    [Description("If a bot is not moving for this length of time or longer, try jumping to get themselves unstuck")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 1.5f, 100f)]
    public float BOT_NOMOVE_TRYJUMP_TIME = 1f;

    [DataMember]
    [Name("Not Moving Recalculate Time")]
    [Description("If a bot is not moving for this length of time or longer, recalculate a path to their destination")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 3f, 100f)]
    public float BOT_NOMOVE_RECALC_TIME = 2f;

    [DataMember]
    [Name("Path Corner Sprint Reach Distance")]
    [Description("How far from a corner along a path before a bot considers it self arrived, and attemps to navigate to the next corner.")]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(0.01f, 1f, 100f)]
    public float BotSprintCornerReachDist = 0.3f;

    [DataMember]
    [Name("Path Corner Walk Reach Distance")]
    [Description("How far from a corner along a path before a bot considers it self arrived, and attemps to navigate to the next corner.")]
    [Advanced]
    [MinMax(0.01f, 1f, 100f)]
    public float BotWalkCornerReachDist = 0.1f;

    [DataMember]
    [Name("Max Corner Angle to Pause Sprint")]
    [Description(
        "Pause sprinting when the bot looks more than this many degrees away from the next path corner."
    )]
    [Category("Sprinting")]
    [Advanced]
    [MinMax(1f, 90f, 1f)]
    public float BotSprintCurrentCornerAngleMax = 45f;

    public override void Init(List<ISAINSettings> list)
    {
        list.Add(this);
    }
}
