using System;
using System.Text.RegularExpressions;
using EFT.UI;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.Server;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Preset;
using UnityEngine;
using static SAIN.Editor.SAINLayout;

namespace SAIN.Editor.GUISections;

public static class PresetSelection
{
    private const float PRESET_LABEL_HEIGHT = 55f;
    private const float PRESET_OPTION_HEIGHT = 25f;
    private const float PRESET_OPTION_WIDTH = 500;
    private const float PRESET_BASE_OPTION_WIDTH = 150f;
    private const float PRESET_ALERT_HEIGHT = 30f;

    public static void PresetSelectionMenu()
    {
        SAINPresetDefinition selectedPreset = SAINPlugin.LoadedPreset.Info;

        if (SAIN.Preset.Server.ServerConfigClient.PresetLocked)
        {
            string reason = SAIN.Preset.Server.ServerConfigClient.ForcedActive
                ? string.Format(EditorText.UI("The server has forced the preset '{0}'."), selectedPreset.Name)
                : EditorText.UI("SAIN presets are disabled by the server.");
            Label($"{reason} {EditorText.UI("Preset selection is locked.")}");
            return;
        }

        checkCreateWarning(selectedPreset);

        /////
        BeginHorizontal();

        baseSelectionOptions();
        // Generated originals are internal baselines only.
        selectedPreset = selectCustom(selectedPreset);
        checkCreateNew();
        if (checkDeletePreset())
        {
            selectedPreset = SAINPresetClass.Instance.Info;
        }
        FlexibleSpace();

        EndHorizontal();
        /////

        if (selectedPreset.Name != SAINPlugin.LoadedPreset.Info.Name)
        {
            PresetHandler.InitPresetFromDefinition(selectedPreset);
        }
    }

    private static void checkCreateWarning(SAINPresetDefinition selectedPreset)
    {
        string sainPresetV = selectedPreset.SAINPresetVersion;
        if (string.IsNullOrEmpty(sainPresetV))
        {
            sainPresetV = selectedPreset.SAINVersion;
        }
        GUIContent content = new(
            string.Format(
                EditorText.UI(
                    "Warning: The selected preset version is: [{0}], "
                        + "but current SAIN preset version is: [{1}] (SAIN version [{2}]), default bot config values may be set incorrectly due to updates to SAIN. THIS DOESN'T MEAN YOUR GAME IS BROKEN, just be aware bots might not act as intended."
                ),
                sainPresetV,
                SAINVersionInfo.SAINPresetVersion,
                SAINVersionInfo.SAINVersion
            )
        );

        Rect rect = GUILayoutUtility.GetRect(content, GetStyle(Style.alert), Height(PRESET_ALERT_HEIGHT));
        if (selectedPreset.IsCustom && sainPresetV != SAINVersionInfo.SAINPresetVersion)
        {
            GUI.Box(rect, content, GetStyle(Style.alert));
        }
        else
        {
            GUI.Box(rect, new GUIContent(""), GetStyle(Style.blankbox));
        }
    }

    private static void baseSelectionOptions()
    {
        BeginVertical();
        Box(EditorText.UI("Presets"), EditorText.UI("Select an Installed preset for SAIN Settings"), Height(PRESET_LABEL_HEIGHT), Width(PRESET_BASE_OPTION_WIDTH));
        if (
            Button(
                EditorText.UI("Refresh"),
                EditorText.UI("Refresh installed Presets"),
                EUISoundType.ButtonClick,
                Height(PRESET_LABEL_HEIGHT),
                Width(PRESET_BASE_OPTION_WIDTH)
            )
        )
        {
            PresetHandler.LoadCustomPresetOptions();
        }

        _makeNewPresetMenuToggle = Toggle(
            _makeNewPresetMenuToggle,
            new GUIContent(EditorText.UI("Create New Preset")),
            EUISoundType.ButtonClick,
            Height(PRESET_LABEL_HEIGHT),
            Width(PRESET_BASE_OPTION_WIDTH)
        );

        EndVertical();
    }

    private static SAINPresetDefinition selectDefault(SAINPresetDefinition selectedPreset)
    {
        BeginVertical();
        Label(EditorText.UI("Default Presets"), Width(PRESET_OPTION_WIDTH));

        var defaultPresets = PresetHandler.DefaultPresetOptions();
        for (int i = 0; i < defaultPresets.Count; i++)
        {
            var preset = defaultPresets[i];
            SAINDifficulty sainDifficulty = preset.BaseSAINDifficulty;
            bool selected = SAINPlugin.EditorDefaults.SelectedDefaultPreset == sainDifficulty;

            if (
                Toggle(
                    selected,
                    QuickSettings.DisplayName(preset.Name, EditorText.Korean),
                    QuickSettings.DisplayDescription(preset.Description, EditorText.Korean),
                    EUISoundType.MenuCheckBox,
                    Height(PRESET_OPTION_HEIGHT),
                    Width(PRESET_OPTION_WIDTH)
                )
            )
            {
                if (!selected)
                {
                    SAINPlugin.EditorDefaults.SelectedDefaultPreset = sainDifficulty;
                    selectedPreset = preset;
                }
            }
        }
        EndVertical();
        return selectedPreset;
    }

    private static SAINPresetDefinition selectCustom(SAINPresetDefinition selectedPreset)
    {
        BeginVertical();
        Label(EditorText.UI("Custom Presets"), Width(PRESET_OPTION_WIDTH));
        for (int i = 0; i < PresetHandler.CustomPresetOptions.Count; i++)
        {
            var preset = PresetHandler.CustomPresetOptions[i];
            if (preset.Name == QuickSettings.SimPreset && !PresetHandler.EditorDefaults.DevBotConfigs && SAINPlugin.LoadedPreset?.Info?.Name != preset.Name)
            {
                continue;
            }
            if (preset.IsCustom == true)
            {
                bool selected =
                    SAINPlugin.EditorDefaults.SelectedDefaultPreset == SAINDifficulty.none && selectedPreset.Name == preset.Name;

                if (
                    Toggle(
                        selected,
                        QuickSettings.DisplayName(preset.Name, EditorText.Korean),
                        QuickSettings.DisplayDescription(preset.Description, EditorText.Korean),
                        EUISoundType.MenuCheckBox,
                        Height(PRESET_OPTION_HEIGHT),
                        Width(PRESET_OPTION_WIDTH)
                    )
                )
                {
                    if (!selected)
                    {
                        selectedPreset = preset;
                    }
                }
            }
        }
        EndVertical();
        return selectedPreset;
    }

    private static void checkCreateNew()
    {
        if (_makeNewPresetMenuToggle)
        {
            BeginVertical();

            BeginHorizontal();
            Space(25);
            SAINPresetDefinition info = SAINPlugin.LoadedPreset.Info;
            if (
                info.CanEditName
                && Button(
                    EditorText.UI("Save Info"),
                    EditorText.UI("Update the selected presets name, description, and creator."),
                    EFT.UI.EUISoundType.InsuranceInsured,
                    Height(30f)
                )
            )
            {
                string oldName = info.Name;
                var newInfo = info.Clone();

                newInfo.Name = NewName;
                newInfo.Description = NewDescription;
                newInfo.Creator = NewCreator;

                // zzap (2026-10-24): the old file is removed only after the new one is saved (deleting first lost the preset when
                // the save was refused), and a rename never removes a shipped preset - its original stays and this becomes a copy.
                if (string.Equals(newInfo.Name, oldName, StringComparison.Ordinal))
                {
                    if (PresetSync.PublishCustom(SAINPlugin.LoadedPreset, newInfo))
                    {
                        PresetHandler.InitPresetFromDefinition(newInfo);
                    }
                }
                else
                {
                    PresetHandler.SavePresetDefinition(newInfo);
                    if (PresetHandler.InitPresetFromDefinition(newInfo, true) && !PresetSavePolicy.IsProtected(oldName))
                    {
                        DeletePreset(info);
                    }
                }
                PresetHandler.LoadCustomPresetOptions();
            }
            if (Button(EditorText.UI("Save A New Preset"), EFT.UI.EUISoundType.InsuranceInsured, Height(30f)))
            {
                SAINPresetDefinition newPreset = SAINPlugin.LoadedPreset.Info.Clone();

                newPreset.Name = NewName;
                newPreset.Description = NewDescription;
                newPreset.Creator = NewCreator;
                newPreset.SAINVersion = SAINVersionInfo.SAINPresetVersion;
                newPreset.DateCreated = DateTime.Today.ToString();

                PresetHandler.SavePresetDefinition(newPreset);
                PresetHandler.InitPresetFromDefinition(newPreset, true);
            }
            Space(25);
            EndHorizontal();

            Space(3);

            NewName = LabeledTextField(NewName, EditorText.UI("Name"));
            NewDescription = LabeledTextField(NewDescription, EditorText.UI("Description"));
            NewCreator = LabeledTextField(NewCreator, EditorText.UI("Creator"));

            EndVertical();
        }
    }

    private static bool checkDeletePreset()
    {
        // zzap (user 2026-10-24 "원본 프리셋은 삭제 안 되게"): shipped presets are read-only; only copies can be deleted.
        if (SAINPresetClass.Instance.Info.IsCustom && PresetSavePolicy.IsProtected(SAINPresetClass.Instance.Info.Name))
        {
            Label(EditorText.Korean ? "기본 zzap 프리셋은 삭제할 수 없습니다 (고치면 복사본으로 저장)" : "Bundled zzap presets can't be deleted (edits save as a copy)", Width(250f));
            return false;
        }
        if (SAINPresetClass.Instance.Info.IsCustom)
        {
            BeginVertical();
            _deletePresetConfirmation1 = Toggle(_deletePresetConfirmation1, EditorText.UI("Delete Selected Preset"), null, Height(30), Width(250f));
            if (_deletePresetConfirmation1)
            {
                _deletePresetConfirmation2 = Toggle(_deletePresetConfirmation2, EditorText.UI("Are you Sure?"), null, Height(30), Width(250f));
                if (_deletePresetConfirmation2)
                {
                    if (Button(string.Format(EditorText.UI("CONFIRM DELETE OF {0} ?"), SAINPresetClass.Instance.Info.Name), Height(60), Width(250f)))
                    {
                        var deletedInfo = SAINPresetClass.Instance.Info;
                        PresetHandler.loadDefault();
                        DeletePreset(deletedInfo);
                        Sounds.PlaySound(EUISoundType.MalfunctionExamined);
                        PresetHandler.LoadCustomPresetOptions();
                        _deletePresetConfirmation2 = false;
                        _deletePresetConfirmation1 = false;
                        return true;
                    }
                }
            }
            EndVertical();
        }
        return false;
    }

    private static bool _deletePresetConfirmation1 = false;
    private static bool _deletePresetConfirmation2 = false;

    private static string LabeledTextField(string value, string label)
    {
        BeginHorizontal();
        Box(label, Width(125f), Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
        value = TextField(value, null, Width(350f), Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
        EndHorizontal();

        return Regex.Replace(value, @"[^\w \-]", "");
    }

    public static void DeletePreset(SAINPresetDefinition preset)
    {
        if (preset.IsCustom && !PresetSavePolicy.IsProtected(preset.Name))
        {
            PresetSync.DeleteCustomPreset(preset.Name);
        }
    }

    private static bool _makeNewPresetMenuToggle;

    private static string NewName = "Enter Name Here";
    private static string NewDescription = "Enter Description Here";
    private static string NewCreator = "Your Name Here";
}
