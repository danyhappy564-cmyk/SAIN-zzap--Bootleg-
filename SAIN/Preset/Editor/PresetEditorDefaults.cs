using SAIN.Plugin;
using SAIN.Preset.Shared.Attributes;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;

namespace SAIN.Editor;

public class PresetEditorDefaults : SAINSettingsBase<PresetEditorDefaults>, ISAINSettings
{
    public PresetEditorDefaults()
    {
        DefaultPreset = PresetHandler.DefaultPreset;
    }

    public PresetEditorDefaults(string selectedPreset)
    {
        SelectedCustomPreset = selectedPreset;
        DefaultPreset = PresetHandler.DefaultPreset;
    }

    [Category("General")]
    [Name("Show Advanced Bot Configs")]
    [Description("Show Advanced Settings. Most of these should remain unchanged, unless you want to change something specific.")]
    public bool AdvancedBotConfigs = false;

    [Category("General")]
    [Name("Korean UI (한국어)")]
    [Description("Show the F6 editor in Korean. Off = original English. Also switchable with the 한/EN button in the top bar.")]
    public bool KoreanUI = true;

    /// <summary>Colour theme of the F6 window (UiThemes.cs), picked with the dots in the top bar.</summary>
    [Category("General")]
    [Hidden]
    public string ColorTheme = "amber";

    [Category("General")]
    [Name("Show Developer Options")]
    [Description("Adds a Developer tab with the raid journal, test switches and debug tools. Normal play doesn't need any of it.")]
    public bool DevBotConfigs = false;

    [Category("General")]
    [Hidden]
    public SAINDifficulty SelectedDefaultPreset = SAINDifficulty.none;

    [Category("General")]
    [Hidden]
    public string SelectedCustomPreset;

    [Category("General")]
    [Hidden]
    public string DefaultPreset;

    /// <summary>zzap: set once the bundled "zzap" preset has been picked for this install (see PresetHandler.ApplyZzapOnce).</summary>
    [Category("General")]
    [Hidden]
    public bool ZzapPresetApplied = false;

    [Hidden]
    public bool BotSelectionIntroDismissed = false;

    [Name("GUI Size Scaling")]
    [Category("GUI Dimensions")]
    [MinMax(1f, 2f, 100f)]
    [DefaultFloat(1f)]
    public float ConfigScaling = 1f;

    [Name("Config Entry Sliders")]
    [Category("GUI Dimensions")]
    public bool SliderToggle = true;

    [Category("GUI Dimensions")]
    [Advanced]
    [MinMax(12f, 40f, 1f)]
    [DefaultFloat(20f)]
    public float ConfigEntryHeight = 20f;

    [Category("GUI Dimensions")]
    [DeveloperOption]
    [SimpleValue]
    [MinMax(0.25f, 0.7f, 1000f)]
    [DefaultFloat(0.59f)]
    public float ConfigSliderWidth = 0.59f;

    [Category("GUI Dimensions")]
    [DeveloperOption]
    [SimpleValue]
    [MinMax(0.02f, 0.1f, 1000f)]
    [DefaultFloat(0.045f)]
    public float ConfigResultsWidth = 0.045f;

    [Category("GUI Dimensions")]
    [DeveloperOption]
    [SimpleValue]
    [MinMax(0.01f, 0.1f, 1000f)]
    [DefaultFloat(0.024f)]
    public float ConfigResetWidth = 0.024f;

    [Category("GUI Dimensions")]
    [DeveloperOption]
    [SimpleValue]
    [MinMax(0f, 5f, 1f)]
    [DefaultFloat(2f)]
    public float SubList_Indent_Vertical = 2f;

    [Category("GUI Dimensions")]
    [Advanced]
    [SimpleValue]
    [MinMax(0f, 100f, 1f)]
    [DefaultFloat(25f)]
    public float SubList_Indent_Horizontal = 25f;
}
