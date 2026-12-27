using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SAIN.Attributes;
using SAIN.Plugin;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.Preset.Shared.Preset;
using UnityEngine;

namespace SAIN.Editor;

/// <summary>A list of settings: name, help, control, original value, reset. Rows are rebuilt on the layout pass only and writes go through Defer.</summary>
internal static class SettingsFilterGUI
{
    private sealed class Row
    {
        public SettingsObjectField Value;
        public ConfigInfoClass Info;
        public bool Changed, New, Folded, Locked;
        public GUIContent Label;
        public string Heading;
        public string Original;
    }

    // Room for the name and the first sentence of its help; the control takes the rest of the row.
    private const float NAME_WIDTH = 560f;

    private static bool _newOnly, _changedOnly;
    private static readonly List<Row> _rows = new();
    private static readonly HashSet<string> _unfolded = new();
    private static readonly GUIEntryConfig Config = new();
    private static object _target, _baseline;
    private static string _key;
    private static float _rebuildAt;

    private static string T(string ko, string en) => EditorText.Korean ? ko : en;

    public static bool Active => _newOnly || _changedOnly;

    public static void Filters()
    {
        GUILayout.BeginHorizontal();
        bool next = ZzapUI.Switch(_newOnly, 26f, showState: false);
        if (next != _newOnly) ZzapUI.Defer(() => _newOnly = next);
        GUILayout.Label(T("새 항목만", "New only"), ZzapUI.SmallLine, GUILayout.Height(26f), GUILayout.ExpandWidth(false));
        GUILayout.Space(18f);
        bool changed = ZzapUI.Switch(_changedOnly, 26f, showState: false);
        if (changed != _changedOnly) ZzapUI.Defer(() => _changedOnly = changed);
        GUILayout.Label(T("바뀐 항목만", "Changed only"), ZzapUI.SmallLine, GUILayout.Height(26f), GUILayout.ExpandWidth(false));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    /// <param name="id">Names the list (its rows are kept until the list, the search or a value changes).</param>
    /// <param name="keep">Which settings to list, by their path inside <paramref name="target"/>.</param>
    /// <param name="group">One menu group: drop the headings the page already shows and fold the advanced settings.</param>
    /// <remarks>One call per frame: the rows are shared.</remarks>
    public static void Draw(object target, object baseline, string id, string search, Func<string, bool> keep, bool group, Func<string, bool> locked)
    {
        if (Event.current.type == EventType.Layout)
        {
            string key = $"{id}|{search}|{_newOnly}|{_changedOnly}|{EditorText.Korean}|{PresetHandler.EditorDefaults.DevBotConfigs}";
            if (!ReferenceEquals(target, _target) || !ReferenceEquals(baseline, _baseline) || key != _key || Time.unscaledTime >= _rebuildAt)
            {
                _target = target;
                _baseline = baseline;
                _key = key;
                _rebuildAt = Time.unscaledTime + 0.5f;
                Rebuild(target, baseline, search, keep, group, locked);
            }
        }

        if (_rows.Count == 0)
        {
            GUILayout.Label(T("해당하는 설정이 없습니다.", "No settings here."), ZzapUI.Small);
            return;
        }
        Rows(false);
        int folded = _rows.Count(r => r.Folded);
        if (folded == 0)
        {
            return;
        }
        bool open = _unfolded.Contains(id);
        if (ZzapUI.ListItem((open ? "▾ " : "▸ ") + T($"고급 설정 {folded}개", $"{folded} advanced settings"), null, open))
        {
            ZzapUI.Defer(() => { if (!_unfolded.Remove(id)) _unfolded.Add(id); });
        }
        if (open)
        {
            Rows(true);
        }
    }

    private static void Rebuild(object target, object baseline, string search, Func<string, bool> keep, bool group, Func<string, bool> locked)
    {
        _rows.Clear();
        string[] words = (search ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var value in SettingsFieldStatus.Rows(target, baseline))
        {
            if (!keep(value.Path)) continue;
            var info = AttributesGUI.GetAttributeInfo(value.Field);
            if (info == null || info.Hidden || (info.DeveloperOption && !PresetHandler.EditorDefaults.DevBotConfigs)) continue;
            bool changed = value.Changed;
            if ((_newOnly && !value.New) || (_changedOnly && !changed)) continue;
            if (words.Length > 0)
            {
                var menu = SettingsMenu.Find(value.Path);
                string text = string.Join(" ", value.Path, info.Name, info.EnglishName, info.Description, info.EnglishDescription, menu?.NameKo, menu?.NameEn);
                if (!words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
            }
            var parts = value.Heading.Split(new[] { " › " }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (group && parts.Count > 0) parts.RemoveAt(0);
            if (group && parts.Count > 0 && value.Path.StartsWith("General.", StringComparison.Ordinal)) parts.RemoveAt(0);
            _rows.Add(new Row
            {
                Value = value,
                Info = info,
                Changed = changed,
                New = value.New,
                Folded = group && info.AdvancedOption,
                Locked = locked(value.Path),
                Label = new GUIContent(info.Name, info.Description),
                Heading = string.Join(" › ", parts.Select(EditorText.Setting)),
                Original = value.HasBaseline ? Shown(value.Baseline) : null,
            });
        }
        // A group that is all advanced would open empty, so it is shown unfolded.
        if (_rows.Count > 0 && _rows.All(r => r.Folded))
        {
            foreach (var row in _rows) row.Folded = false;
        }
    }

    private static string Shown(object value) => value switch
    {
        bool on => on ? T("켬", "On") : T("끔", "Off"),
        float number => number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        int number => number.ToString(),
        Enum option => EditorText.UI(option.ToString()),
        _ => null,
    };

    private static void Rows(bool folded)
    {
        string heading = string.Empty;
        foreach (var row in _rows)
        {
            if (row.Folded != folded) continue;
            if (heading != row.Heading)
            {
                heading = row.Heading;
                if (heading.Length > 0) GUILayout.Label(heading, ZzapUI.Section);
            }
            DrawRow(row);
            ZzapUI.Separator(5f);
        }
    }

    private static void DrawRow(Row row)
    {
        var field = row.Value;
        object value = field.Field.GetValue(field.Owner);
        object before = value;
        bool simple = value is float || value is bool || value is int || value is EPersonality;
        bool edited;
        string details = null;
        GUI.enabled = !row.Locked;
        if (simple)
        {
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(NAME_WIDTH));
            GUILayout.BeginHorizontal();
            ZzapUI.NameLabel(row.Label, NAME_WIDTH - (row.New ? 70f : 22f));
            ZzapUI.ChangeMark(row.Changed);
            if (row.New) GUILayout.Label("NEW", ZzapUI.NewTag, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            details = ZzapUI.HelpLine(field.Path, row.Info.Description);
            GUILayout.EndVertical();
            GUILayout.Space(16f);
            value = AttributesGUI.EditFloatBoolInt(ref value, field.Owner, row.Info, Config, 0, out edited, false, false, showDefaultReset: false);
        }
        else
        {
            // Lists and tables keep their own editor.
            value = AttributesGUI.EditValue(ref value, field.Owner, row.Info, out edited, 0, Config);
        }
        if (edited && !row.Locked && !Equals(before, value))
        {
            object selected = value;
            ZzapUI.Defer(() => { field.Field.SetValue(field.Owner, selected); ConfigEditingTracker.Add(row.Info.Name, selected); _rebuildAt = 0f; });
        }
        if (simple && row.Original != null)
        {
            GUILayout.Label(T("원래 ", "was ") + row.Original, ZzapUI.SmallLine, GUILayout.Width(90f), GUILayout.Height(26f));
        }
        GUI.enabled = row.Changed && !row.Locked;
        if (GUILayout.Button(T("원래대로", "Reset"), ZzapUI.Button, GUILayout.Width(90f)))
        {
            ZzapUI.Defer(() =>
            {
                field.Field.SetValue(field.Owner, JsonConvert.DeserializeObject(JsonConvert.SerializeObject(field.Baseline), field.Field.FieldType));
                ConfigEditingTracker.Add(row.Info.Name, "reset");
                _rebuildAt = 0f;
            });
        }
        GUI.enabled = true;
        if (simple) GUILayout.EndHorizontal();
        if (details != null) GUILayout.Label(details, ZzapUI.Small);
    }
}
