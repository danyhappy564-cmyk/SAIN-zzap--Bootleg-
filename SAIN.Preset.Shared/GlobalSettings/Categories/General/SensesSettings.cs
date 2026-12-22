using System.Runtime.Serialization;
using SAIN.Preset.Shared.Attributes;

namespace SAIN.Preset.Shared.GlobalSettings.Categories.General;

/// <summary>zzap Rebuild (from SAIN rc2 by Archangel, MIT): the calm first shot and local light at first contact.</summary>
[DataContract]
public class SensesSettings : SAINSettingsBase<SensesSettings>, ISAINSettings
{
    [DataMember]
    [Name("Calm First Shot")]
    [Description("A PMC bot that has just spotted another bot looking elsewhere, and is not under pressure, steadies its aim for 1 second (2 seconds at 100 m) before the first shot. Any threat, or 1.5 seconds past that time, and it fires as usual. Never used against players.")]
    [NewIn("rebuild1")]
    public bool CalmFirstShot = true;

    [DataMember]
    [Name("Local Light At First Contact")]
    [Description("A bot takes up to 35 percent longer to first notice someone standing in the dark, judged by the lamps and the sun at that spot. No effect within 6 m, on someone already seen in the last 10 seconds, with night vision, or against a white light. Off by default.")]
    [NewIn("rebuild1")]
    public bool SceneLight = false;
}
