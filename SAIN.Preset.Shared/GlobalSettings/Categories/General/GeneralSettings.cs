using System.Collections.Generic;
using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

[DataContract]
public class GeneralSettings : SAINSettingsBase<GeneralSettings>, ISAINSettings
{
    [DataMember]
    [Name("Bots Use Grenades")]
    public bool BotsUseGrenades = true;

    [DataMember]
    [Name("Bots Use Grenades Vs Other Bots")]
    [Description("Bots are not as careful with grenades as players, this will prevent accidental deaths fighting other bots.")]
    public bool BotVsBotGrenade = true;

    [DataMember]
    [Name("PMCs And Cultists Are Enemies")]
    [Description("USEC and BEAR bots and cultists attack each other on sight. The raid data leaves this open, so they often walked past each other. Takes effect in the next raid (from SAIN 5.0.0-rc4 by Chazut).")]
    [NewIn("rebuild1.1.3")]
    public bool PmcsFightCultists = true;

    [DataMember]
    [Name("Raiders And Scourge Are Enemies On Labs")]
    [Description("On Labs, raiders and Black Division attack the Scourge squad on sight, not only the other way round. Takes effect in the next raid (from SAIN 5.0.0-rc4 by Chazut).")]
    [NewIn("rebuild1.1.3")]
    public bool RaidersFightScourge = true;

    [DataMember]
    [Name("Bot Inertia")]
    [Description(
        "Bots are properly affected by the weight of their equipment and loot for inertia. Requires raid restart for existing bots, as it applies on bot creation."
    )]
    public bool BOT_INERTIA_TOGGLE = true;

    [DataMember]
    [Name("Vanilla Bot Behavior Settings")]
    [Description(
        "If a option here is set to ON, they will use vanilla logic, ALL Features will be disabled for these types, including personality, recoil, difficulty, and behavior."
    )]
    public VanillaBotSettings VanillaBots = new();

    [DataMember]
    public PerformanceSettings Performance = new();

    [DataMember]
    public AILimitSettings AILimit = new();

    [DataMember]
    public CoverSettings Cover = new();

    [DataMember]
    public DoorSettings Doors = new();

    [DataMember]
    [Name("Door Tactics (zzap)")]
    [Description("Skilled-player door tactics added by the zzap fork: jump peek, fake grenade/heal, room trap, door grenade, silent ambush.")]
    public DoorTacticSettings DoorTactics = new();

    [DataMember]
    [Name("Freeze Ambush (zzap)")]
    [Description("When a Freeze personality hears an enemy close by before any fight, it holds still and ambushes. These limits were hardcoded before.")]
    public FreezeAmbushSettings FreezeAmbush = new();

    [DataMember]
    [Name("Squad Combat (zzap)")]
    [Description("Squad engagement in a live firefight: crossfire angles, covering a reloading/healing teammate, trading a downed teammate.")]
    public SquadCombatSettings SquadCombat = new();

    [DataMember]
    [Name("Close Combat (zzap)")]
    [Description("Close-range standoff: don't sprint away showing the back to an enemy that was just seen nearby.")]
    public CloseCombatSettings CloseCombat = new();

    [DataMember]
    [Name("Avoid & Withdraw (zzap)")]
    [Description("Withdraw from a fight after a setback (squadmate down, outnumbered, low ammo) and avoid contacts worth avoiding (valuable cargo, on the way out), by personality (from COMET 1.3.0 by Chazut).")]
    public ContactAvoidanceSettings ContactAvoidance = new();

    [DataMember]
    [Name("Senses & First Shot (zzap)")]
    [Description("The calm first shot at an unaware bot, and local light when a bot first notices someone.")]
    public SensesSettings Senses = new();

    [DataMember]
    [Name("Reposition (zzap)")]
    [Description("Relocate after being spotted, bait peeks, fake reload, fuse selection.")]
    public RepositionSettings Reposition = new();

    [DataMember]
    [Name("Advanced Movement Slides (zzap, optional)")]
    [Description("Bot slides and dives - only with Sage's Advanced Movement mod installed (not included). Without it these settings do nothing.")]
    public AdvancedMovementSettings AdvancedMovement = new();

    [DataMember]
    [Name("Player Style Recorder (zzap)")]
    [Description("Records how you play each raid (log + file) for bot adaptation later. Recording only.")]
    public PlayerStyleSettings PlayerStyle = new();

    [DataMember]
    [Name("Simulation Lab (zzap)")]
    [Description("Map rotation simulation for testing bot behavior. Only the simulation preset turns it on.")]
    public SimLabSettings SimLab = new();

    [DataMember]
    public ExtractSettings Extract = new();

    [DataMember]
    public FlashlightSettings Flashlight = new();

    [DataMember]
    [Name("Looting Bots Integration")]
    [Description("Modify settings that relate to Looting Bots. Requires Looting Bots to be installed.")]
    public LootingBotsSettings LootingBots = new();

    [DataMember]
    public JokeSettings Jokes = new();

    [DataMember]
    public DebugSettings Debug = new();

    [DataMember]
    [Hidden]
    public LayerSettings Layers = new();

    public override void Init(List<ISAINSettings> list)
    {
        list.Add(this);
        list.Add(VanillaBots);
        list.Add(Performance);
        list.Add(AILimit);
        list.Add(Cover);
        list.Add(Doors);
        list.Add(DoorTactics);
        list.Add(FreezeAmbush);
        list.Add(SquadCombat);
        list.Add(CloseCombat);
        list.Add(ContactAvoidance);
        list.Add(Senses);
        list.Add(Reposition);
        list.Add(PlayerStyle);
        list.Add(SimLab);
        list.Add(Extract);
        list.Add(Flashlight);
        list.Add(LootingBots);
        list.Add(Jokes);
        list.Add(Layers);
        Debug.Init(list);
    }
}
