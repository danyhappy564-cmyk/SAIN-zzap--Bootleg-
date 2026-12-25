using System;
using System.Collections.Generic;
using System.Reflection;
using SAIN.Editor;
using SAIN.Preset.Shared.Attributes;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;

namespace SAIN.Preset.Shared.Preset;

/// <summary>
/// The switches that make bots act for a test (the "TEST MODE" ones and Simulation Mode). They sit in the developer menu, which is
/// hidden by default, so a preset can carry one that is on without anything on screen saying so - F6 and the web page show a notice.
/// </summary>
public static class TestSwitches
{
    private static List<(FieldInfo Section, FieldInfo Switch, string Name)> _all;

    public static bool AnyOn(GlobalSettingsClass settings)
    {
        if (settings?.General == null)
        {
            return false;
        }
        foreach (var (section, field, _) in All())
        {
            if (IsOn(settings, section, field))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The names of the switches that are on, as the settings page shows them.</summary>
    public static List<string> Names(GlobalSettingsClass settings, bool korean)
    {
        var names = new List<string>();
        if (settings?.General == null)
        {
            return names;
        }
        foreach (var (section, field, name) in All())
        {
            if (IsOn(settings, section, field))
            {
                names.Add(korean && KoreanSettingText.Map.TryGetValue(name, out string text) ? text : name);
            }
        }
        return names;
    }

    public static void TurnOff(GlobalSettingsClass settings)
    {
        if (settings?.General == null)
        {
            return;
        }
        foreach (var (section, field, _) in All())
        {
            object owner = section.GetValue(settings.General);
            if (owner != null)
            {
                field.SetValue(owner, false);
            }
        }
    }

    private static bool IsOn(GlobalSettingsClass settings, FieldInfo section, FieldInfo field)
    {
        object owner = section.GetValue(settings.General);
        return owner != null && (bool)field.GetValue(owner);
    }

    private static List<(FieldInfo Section, FieldInfo Switch, string Name)> All()
    {
        if (_all != null)
        {
            return _all;
        }
        var found = new List<(FieldInfo, FieldInfo, string)>();
        foreach (var section in typeof(GeneralSettings).GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            foreach (var field in section.FieldType.GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                string path = $"General.{section.Name}.{field.Name}";
                bool test = path == "General.SimLab.Enabled" || SettingsMenu.Find(path)?.Id == "test";
                if (field.FieldType == typeof(bool) && test)
                {
                    found.Add((section, field, field.GetCustomAttribute<NameAttribute>()?.Value ?? field.Name));
                }
            }
        }
        return _all = found;
    }
}
