using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

[DataContract]
public class CoverSettings : SAINSettingsBase<CoverSettings>, ISAINSettings
{
    [DataMember]
    [MinMax(20f, 100f, 10f)]
    [Advanced]
    public float MaxCoverPathLength = 60f;

    [DataMember]
    [MinMax(1f, 30f, 1f)]
    [Advanced]
    public float ShiftCoverChangeDecisionTime = 6f;

    [DataMember]
    [MinMax(2f, 120f, 1f)]
    [Advanced]
    public float ShiftCoverTimeSinceSeen = 30f;

    [DataMember]
    [MinMax(1f, 120f, 1f)]
    [Advanced]
    public float ShiftCoverTimeSinceEnemyCreated = 30f;

    [DataMember]
    [MinMax(1f, 120f, 1f)]
    [Advanced]
    public float ShiftCoverNoEnemyResetTime = 10f;

    [DataMember]
    [MinMax(1f, 120f, 1f)]
    [Advanced]
    public float ShiftCoverNewCoverTime = 10f;

    [DataMember]
    [MinMax(1f, 120f, 1f)]
    [Advanced]
    public float ShiftCoverResetTime = 10f;

    [DataMember]
    [MinMax(0.5f, 1.5f, 100f)]
    [Advanced]
    public float CoverMinHeight = 0.75f;

    [DataMember]
    [MinMax(0f, 30f, 1f)]
    [Advanced]
    public float CoverMinEnemyDistance = 8f;

    [DataMember]
    [Name("Escape Spotted Cover")]
    [Description("A cover point the enemy keeps hitting (SAIN marks it spotted for 2 s after enough hits in it) is let go instead of held, and when the bot is hit there again with no other cover in reach it sprints 9 m (then 4 m) to a side or back, preferring a spot out of the shooter's sight, instead of fighting in place (from COMET by Chazut).")]
    public bool EscapeSpottedCover = true;

    [DataMember]
    [Name("Forget Unreachable Enemy In Cover")]
    [Description("Seconds. A PMC that sits still in cover this long on an enemy it can't reach (no complete path, not seen, not shooting nor shot at) and gets no news of him lets him go - hearing or seeing him again brings him back. 0 = off (from COMET by Chazut: 45).")]
    [MinMax(0f, 300f, 5f)]
    public float ForgetUnreachableInCover = 45f;

    [DataMember]
    [Name("Forget Far Enemy That Stays Away")]
    [Description("Seconds. An enemy more than 100 m away who stays out of sight and doesn't shoot at the bot for this long is let go, so the bot doesn't sit in cover for minutes over someone it only glimpses. Seeing him, his shots or him coming closer start the time again; a bot already searching for him goes on. 0 = off (from SAIN 5.0.0-rc4: 60).")]
    [MinMax(0f, 300f, 5f)]
    [NewIn("rebuild1.1.3")]
    public float ForgetFarEnemy = 60f;

    [DataMember]
    [Name("Forget Enemy When Search Never Starts")]
    [Description("Seconds. A PMC whose search on an unvisited spot never gets moving this long (a path is there, but it stands still with no news, not seeing, aiming, shooting nor shot at) lets that enemy go - hearing or seeing him again brings him back. 0 = off (from COMET 1.3.0 by Chazut: 45).")]
    [MinMax(0f, 300f, 5f)]
    public float ForgetUnstartedSearch = 45f;

    [DataMember]
    [Name("Cover First After A Distant Surprise Hit")]
    [Description("Meters. A PMC shot from at least this far by an enemy it has never seen prefers running to cover for 3 s after each hit (if it has cover to go to) instead of turning to trade shots. Seeing the shooter, being in cover or seeing any enemy ends it. 0 = off (from COMET 1.3.0 by Chazut: 80).")]
    [MinMax(0f, 500f, 5f)]
    public float DistantHitCoverDistance = 80f;

    [DataMember]
    [Name("No Bush Cover In Autumn / Winter")]
    [Description("In autumn, late autumn and winter the bushes are bare: a cover point that only a bush covers is not used, and neither is a spot standing inside a bush unless something solid (a trunk, rock or wall) is within 3 m toward the enemy. Summer and spring keep bushes as cover (from COMET by Chazut).")]
    public bool NoBushCoverInBareSeasons = true;

    [DataMember]
    [Advanced]
    public bool DebugCoverFinder = false;
}
