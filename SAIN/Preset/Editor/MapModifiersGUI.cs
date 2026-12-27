using System;
using System.Collections.Generic;
using System.Linq;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Preset;
using UnityEngine;

namespace SAIN.Editor;

/// <summary>
/// The per-map multipliers in F6, one page for a bot type ("Per bot") and for every bot ("Global settings"): the maps as an even
/// grid, the seven values in two columns under it. A change goes to every map that is picked (user 2026-12-28).
/// </summary>
internal static class MapModifiersGUI
{
    private const int MAPS_PER_ROW = 8;

    private static bool Korean => EditorText.Korean;

    private static string T(string ko, string en) => Korean ? ko : en;

    /// <param name="key">Names the page: two pages never share a typed number.</param>
    /// <param name="note">Optional grey text behind a value's name (the global value, on the bot page).</param>
    public static void Draw(string key, MapModifierSet set, MapSelection pick, Action<Action> write, Action<string, object> track, Func<List<ELocation>, MapModifierField, string> note = null)
    {
        var maps = pick.Maps;
        string shown = pick.Name(Korean);
        MapGrid(key, set, pick, write);
        GUILayout.Label(T("누르면 그 맵만, Ctrl+클릭으로 여러 맵을 함께 고칩니다. 색 점은 값을 바꾼 맵입니다.",
            "Click for one map, Ctrl+click for several at once. The dot marks maps with changed values."), ZzapUI.Small);
        ZzapUI.Separator(8f);

        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        GUILayout.Label(shown, ZzapUI.Title, GUILayout.ExpandWidth(false));
        GUILayout.FlexibleSpace();
        GUI.enabled = maps.Any(set.Changed);
        if (GUILayout.Button(T("고른 맵 모두 원래대로", "Reset the picked maps"), ZzapUI.Button, GUILayout.Height(28f), GUILayout.ExpandWidth(false)))
        {
            write(() =>
            {
                set.Reset(maps);
                track("Per map @" + string.Join(",", maps), "reset");
            });
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        GUILayout.Space(4f);

        ZzapUI.TwoColumns(key, BotMapModifiers.Fields, field => Field(key, set, maps, field, write, track, note));
    }

    private static void MapGrid(string key, MapModifierSet set, MapSelection pick, Action<Action> write)
    {
        float width = ZzapUI.ColumnWidth(key + ".maps", MAPS_PER_ROW, 6f);
        bool ctrl = Event.current.control || SAINEditor.CtrlKeyPressed;
        for (int index = 0; index <= BotMapModifiers.Maps.Length; index++)
        {
            if (index % MAPS_PER_ROW == 0)
            {
                GUILayout.BeginHorizontal();
            }
            else
            {
                GUILayout.Space(6f);
            }
            if (index == 0)
            {
                if (GUILayout.Button(T("모든 맵", "All maps"), pick.All ? ZzapUI.CellOn : ZzapUI.Cell, GUILayout.Width(width), GUILayout.Height(32f)))
                {
                    write(pick.PickAll);
                }
            }
            else
            {
                var map = BotMapModifiers.Maps[index - 1];
                string dot = set.Changed(map) ? " " + ZzapUI.AccentTag + "●</color>" : string.Empty;
                if (GUILayout.Button(BotMapModifiers.MapName(map, Korean) + dot, !pick.All && pick.Has(map) ? ZzapUI.CellOn : ZzapUI.Cell, GUILayout.Width(width), GUILayout.Height(32f)))
                {
                    write(() => pick.Pick(map, ctrl));
                }
            }
            if (index % MAPS_PER_ROW == MAPS_PER_ROW - 1 || index == BotMapModifiers.Maps.Length)
            {
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
            }
        }
    }

    private static void Field(string key, MapModifierSet set, List<ELocation> maps, MapModifierField field, Action<Action> write, Action<string, object> track, Func<List<ELocation>, MapModifierField, string> note)
    {
        float value = set.Value(maps, field, out bool mixed);
        bool changed = maps.Any(m => set.Changed(m, field));
        GUILayout.BeginHorizontal();
        GUILayout.Label("<b>" + field.Name(Korean) + "</b>", ZzapUI.NameLine, GUILayout.Height(28f), GUILayout.ExpandWidth(false));
        ZzapUI.ChangeMark(changed, 28f);
        if (mixed)
        {
            GUILayout.Label(new GUIContent(T("섞임", "mixed"), T("고른 맵마다 값이 다릅니다. 바꾸면 모두 같은 값이 됩니다.", "The picked maps have different values. Changing it makes them all the same.")), ZzapUI.Tag, GUILayout.ExpandWidth(false));
        }
        string extra = note?.Invoke(maps, field);
        if (!string.IsNullOrEmpty(extra))
        {
            GUILayout.Label(extra, ZzapUI.SmallLine, GUILayout.Height(28f), GUILayout.ExpandWidth(false));
        }
        GUILayout.FlexibleSpace();
        float typed = QuickObjectGUI.NumberInput($"{key}.{field.Field.Name}.{string.Join(",", maps)}", value, 64f);
        GUI.enabled = changed;
        bool reset = GUILayout.Button(T("원래대로", "Reset"), ZzapUI.Button, GUILayout.Width(80f), GUILayout.Height(26f));
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        float original = set.Original(maps[0], field);
        float position = Mathf.Clamp(value, BotMapModifiers.MIN, BotMapModifiers.MAX);
        float moved = ZzapUI.DiffSlider(position, BotMapModifiers.MIN, BotMapModifiers.MAX, original, 0, GUILayout.Height(26f), GUILayout.ExpandWidth(true));
        GUILayout.Label(field.Help(Korean), ZzapUI.Small);

        if (reset)
        {
            write(() =>
            {
                set.Reset(maps, field);
                track(field.NameEn + " @" + string.Join(",", maps), "reset");
            });
            return;
        }
        // Only a moved slider or a typed number writes: a value outside the slider's range must not be pulled in by just looking at it.
        float next = Math.Abs(moved - position) > 0.0005f ? moved : Math.Abs(typed - value) > 0.0005f ? Mathf.Clamp(typed, BotMapModifiers.MIN, BotMapModifiers.MAX) : value;
        next = (float)Math.Round(next, 2);
        if (Math.Abs(next - value) > 0.0005f && (Math.Abs(moved - position) > 0.0005f || Math.Abs(typed - value) > 0.0005f))
        {
            write(() =>
            {
                set.Set(maps, field, next);
                track(field.NameEn + " @" + string.Join(",", maps), next);
            });
        }
    }
}
