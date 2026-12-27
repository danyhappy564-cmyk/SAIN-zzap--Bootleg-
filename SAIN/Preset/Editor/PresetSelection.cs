using SAIN.Preset;
using SAIN.Preset.Server;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Preset;

namespace SAIN.Editor.GUISections;

/// <summary>Deleting a preset. Picking, copying, renaming and describing presets is on the "Quick settings" tab.</summary>
public static class PresetSelection
{
    public static void DeletePreset(SAINPresetDefinition preset)
    {
        // zzap (user 2026-10-24 "원본 프리셋은 삭제 안 되게"): shipped presets are read-only; only copies can be deleted.
        if (preset.IsCustom && !PresetSavePolicy.IsProtected(preset.Name))
        {
            PresetSync.DeleteCustomPreset(preset.Name);
        }
    }
}
