namespace SAINServerMod.Models;

public sealed class SAINServerConfig
{
    public List<string> DisabledPresets { get; set; } = [];
    public string? ForcedPresetName { get; set; }
    public bool AllowClientEditing { get; set; } = true;
    public List<string> EditAllowlist { get; set; } = [];

    /// <summary>zzap: language of the SAIN web pages, "ko" (default) or "en".</summary>
    public string WebLanguage { get; set; } = "ko";

    /// <summary>Colour theme of the SAIN web pages: "amber" (default), "celadon" or "lavender" (UiThemes.cs).</summary>
    public string WebTheme { get; set; } = "amber";

    /// <summary>zzap 1.1.3: who fights whom, {mode, pairs} (HostilityPlan.Read). Missing = the game's own relations with the gaps filled.</summary>
    public System.Text.Json.Nodes.JsonObject? Hostility { get; set; }

    /// <summary>Show the simulation, test and log pages in the web menu. Off: most players never need them.</summary>
    public bool ShowDeveloperMenu { get; set; }
}
