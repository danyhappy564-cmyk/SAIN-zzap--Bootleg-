using System;
using System.Collections.Generic;
using System.Linq;
using SAIN.Plugin;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.BotSettings.SAINSettings.Categories;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.Preset;
using UnityEngine;

namespace SAIN.Editor;

/// <summary>
/// zzap (user 2026-11-04: "the bot settings are too crowded - split them into tabs; a ZZAP part per bot; personality right there;
/// per-map numbers per bot type"): the tab bar of the bot settings page and its two new tabs (ZZAP, maps). The quick knobs,
/// personality and advanced numbers stay in BotSelectionClass. Every change goes through <c>write</c> (applied next frame).
/// </summary>
internal static class BotTabsGUI
{
    public enum Tab
    {
        Quick,
        Personality,
        Zzap,
        Maps,
        Advanced,
    }

    public static Tab Current = Tab.Quick;

    private static bool Korean => EditorText.Korean;

    private static string T(string ko, string en) => Korean ? ko : en;

    private static string Name(Tab tab) => tab switch
    {
        Tab.Quick => T("빠른 설정", "Quick"),
        Tab.Personality => T("성격", "Personality"),
        Tab.Zzap => T("전술 (ZZAP)", "Tactics (ZZAP)"),
        Tab.Maps => T("맵별 보정", "Per map"),
        _ => T("고급 · 숫자로 직접", "Advanced · exact numbers"),
    };

    /// <param name="badge">Optional count per tab (changed items), shown after the name.</param>
    public static void TabBar(Action<Action> write, Func<Tab, string> badge = null)
    {
        GUILayout.Space(10f);
        GUILayout.BeginHorizontal();
        foreach (Tab tab in Enum.GetValues(typeof(Tab)))
        {
            string text = Name(tab);
            string extra = badge?.Invoke(tab);
            if (!string.IsNullOrEmpty(extra))
            {
                text += "  " + ZzapUI.AccentTag + extra + "</color>";
            }
            if (GUILayout.Button(text, Current == tab ? ZzapUI.Pill : ZzapUI.Button, GUILayout.Height(30f), GUILayout.ExpandWidth(false)))
            {
                var picked = tab;
                write(() => Current = picked);
            }
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
    }

    // ---------------------------------------------------------------- ZZAP

    private static readonly EZzapToggle[] Toggles = { EZzapToggle.Global, EZzapToggle.On, EZzapToggle.Off };

    private static string ToggleName(EZzapToggle toggle) => toggle switch
    {
        EZzapToggle.On => T("켬", "On"),
        EZzapToggle.Off => T("끔", "Off"),
        _ => T("전역 따름", "Global"),
    };

    public static void ZzapPanel(List<SAINSettingsGroupClass> groups, Action<Action> write, Action<string, object> track)
    {
        ZzapUI.StepHeading(T("전술 (ZZAP) — 이 봇 종류만 따로", "Tactics (ZZAP) — for these bot types only"),
            T("전역 따름 = '전술 (ZZAP)' 탭의 스위치대로", "Global = as on the 'Tactics (ZZAP)' tab"));
        GUILayout.Label(T("난이도 4칸 모두에 적용됩니다. 켬은 전역 스위치·'스캐브 제외'보다 우선합니다(누가 다이아몬드 스텝을 하는지 같은 성격 규칙은 그대로).",
            "Applies to all four difficulty slots. On wins over the global switch and Skip Scavs (personality rules such as who diamond-steps stay)."), ZzapUI.Small);
        var global = SAINPlugin.LoadedPreset.GlobalSettings;
        ZzapUI.TwoColumns("bot.zzap", BotZzapSwitches.All, sw =>
        {
            var value = BotZzapSwitches.Get(groups, sw);
            GUILayout.BeginHorizontal();
            string now = BotZzapSwitches.HasGlobalSwitch(sw)
                ? T("  · 전역: ", "  · global: ") + (sw.Global(global) ? T("켬", "on") : T("끔", "off"))
                : string.Empty;
            GUILayout.Label("<b>" + EditorText.Setting(sw.Name) + "</b><size=12><color=" + ZzapUI.MutedHex + ">" + now + "</color></size>"
                + (value == null ? "  " + ZzapUI.AccentTag + T("섞임", "mixed") + "</color>" : string.Empty), ZzapUI.Name, GUILayout.ExpandWidth(true));
            foreach (var toggle in Toggles)
            {
                if (GUILayout.Button(ToggleName(toggle), value == toggle ? ZzapUI.Pill : ZzapUI.Button, GUILayout.Width(78f), GUILayout.Height(28f)) && value != toggle)
                {
                    write(() =>
                    {
                        BotZzapSwitches.Set(groups, sw, toggle);
                        track(sw.Name, toggle);
                    });
                }
            }
            GUILayout.EndHorizontal();
            ZzapUI.Help("bot.zzap." + sw.Name, EditorText.Setting(sw.Description));
        });
    }

    // ---------------------------------------------------------------- maps

    private static readonly MapSelection _maps = new();

    public static void MapsPanel(List<SAINSettingsGroupClass> groups, Action<Action> write, Action<string, object> track)
    {
        ZzapUI.StepHeading(T("맵별 보정 — 이 봇 종류만 따로", "Per map — for these bot types only"),
            T("1 = 그대로 · 전역 '맵별 보정' 위에 곱해짐", "1 = unchanged · multiplies the global per-map modifiers"));
        GUILayout.Label(T("예: 연구소에서만 청각 0.6 → 연구소에서 이 봇들은 소리를 덜 멀리서 듣고, 다른 맵은 그대로입니다. 다음 레이드부터 적용.",
            "E.g. Labs hearing 0.6 -> on Labs these bots hear from less far, other maps unchanged. From the next raid."), ZzapUI.Small);
        MapModifiersGUI.Draw("bot.maps", MapModifierSet.ForBots(groups), _maps, write, track, GlobalNote);
    }

    // What the global per-map modifiers do on the same map: the bot's value is multiplied on top of it.
    private static string GlobalNote(List<ELocation> maps, MapModifierField field)
    {
        var all = SAINPlugin.LoadedPreset.GlobalSettings.Location?.LocationSettings;
        return maps.Count == 1 && all != null && all.TryGetValue(maps[0], out var settings) && Math.Abs(field.Get(settings) - 1f) > 0.001f
            ? T($"전역 이 맵 {field.Get(settings):0.##}배", $"global on this map {field.Get(settings):0.##}x")
            : null;
    }
}
