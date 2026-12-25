using System.Collections.Generic;
using System.Linq;
using SAIN.Plugin;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.Preset;
using UnityEngine;
using static SAIN.Editor.SAINLayout;

namespace SAIN.Editor.GUISections;

/// <summary>The global settings in F6, one page per tab: a group list on the left, that group's settings on the right.
/// Groups, names and order come from <see cref="SettingsMenu"/>, the same list the web page uses.</summary>
public static class BotSettingsEditor
{
    private static string T(string ko, string en) => EditorText.Korean ? ko : en;

    private const string OVERVIEW = "overview";

    private sealed class PageState
    {
        public string Selected;
        public string Search = string.Empty;
        public Vector2 ListScroll;
        public Vector2 Scroll;
    }

    private static readonly Dictionary<string, PageState> _pages = new();

    private static PageState State(string page)
    {
        if (!_pages.TryGetValue(page, out var state))
        {
            _pages[page] = state = new PageState { Selected = page == SettingsMenu.PageTactics ? OVERVIEW : SettingsMenu.OnPage(page).First().Id };
        }
        return state;
    }

    public static void Page(GlobalSettingsClass settings, string page, string title, string hint)
    {
        ZzapUI.EnsureStyles();
        var state = State(page);
        // What the right panel shows is decided before this frame's clicks and typing (they apply next frame, see ZzapUI.Defer).
        string selected = state.Selected;
        string search = state.Search;
        bool searching = search.Length > 0;

        BeginHorizontal();

        GUILayout.BeginVertical(ZzapUI.Panel1, Width(ZzapUI.SIDE_WIDTH), Height(ZzapUI.PANEL_HEIGHT));
        state.Search = ZzapUI.Search(search, EditorText.UI("Search settings (Korean or English)"));
        Space(8f);
        state.ListScroll = BeginScrollView(state.ListScroll, GUILayout.ExpandHeight(true));
        if (page == SettingsMenu.PageTactics)
        {
            Item(state, OVERVIEW, T("한눈에 켜고 끄기", "Main switches"), T("전술을 쉬운 말로 켜고 끕니다.", "Turn the tactics on and off in plain words."), searching);
        }
        foreach (var group in SettingsMenu.OnPage(page))
        {
            Item(state, group.Id, group.Name(EditorText.Korean), group.Hint(EditorText.Korean), searching);
        }
        EndScrollView();
        GUILayout.EndVertical();

        Space(12f);

        GUILayout.BeginVertical(ZzapUI.Panel1, Height(ZzapUI.PANEL_HEIGHT), GUILayout.ExpandWidth(true));
        var baseline = QuickObjectGUI.Defaults()?.GlobalSettings;
        if (searching || SettingsFilterGUI.Active)
        {
            ZzapUI.PanelHeading(title, hint);
            SettingsFilterGUI.Filters();
            state.Scroll = BeginScrollView(state.Scroll, GUILayout.ExpandHeight(true));
            SettingsFilterGUI.Draw(settings, baseline, page, search, path => SettingsMenu.PageOf(path) == page, false, path => Locked(SettingsMenu.Find(path)));
            EndScrollView();
        }
        else if (selected == OVERVIEW)
        {
            ZzapUI.PanelHeading(T("한눈에 켜고 끄기", "Main switches"),
                T("모든 봇에 적용됩니다. 봇 종류마다 다르게 하려면 '봇별 설정'의 전술 (ZZAP) 칸에서 바꾸고, 세부 숫자는 왼쪽 묶음에서 바꿉니다.",
                    "Applies to every bot. To differ by bot type, use the Tactics (ZZAP) tab in 'Per bot'. The exact numbers are in the groups on the left."));
            state.Scroll = BeginScrollView(state.Scroll, GUILayout.ExpandHeight(true));
            Overview(settings, baseline);
            EndScrollView();
        }
        else
        {
            var group = SettingsMenu.Groups.First(g => g.Id == selected);
            ZzapUI.PanelHeading(group.Name(EditorText.Korean), group.Hint(EditorText.Korean));
            SettingsFilterGUI.Filters();
            state.Scroll = BeginScrollView(state.Scroll, GUILayout.ExpandHeight(true));
            if (group.Id == "vanilla")
            {
                GUILayout.Label(T("켠 묶음은 봇별 설정보다 우선합니다. SAIN 값은 그대로 보관되고, 끄면 돌아옵니다.",
                    "A group that is on wins over the per-bot settings. The SAIN values are kept and come back when you turn it off."), ZzapUI.Small);
            }
            bool locked = Locked(group);
            if (locked)
            {
                LockNote();
            }
            SettingsFilterGUI.Draw(settings, baseline, group.Id, null, path => SettingsMenu.Find(path) == group, true, _ => locked);
            EndScrollView();
        }
        GUILayout.EndVertical();

        EndHorizontal();
    }

    private static void Item(PageState state, string id, string label, string tip, bool searching)
    {
        if (ZzapUI.ListItem(label, null, !searching && state.Selected == id, tip, 0f, 32f))
        {
            ZzapUI.Defer(() =>
            {
                state.Selected = id;
                state.Search = string.Empty;
                state.Scroll = Vector2.zero;
            });
        }
    }

    // zzap (user 2026-11-30): a client mod's switches are locked while that mod isn't installed (values kept).
    private static bool Locked(SettingsGroup group) => group?.Id == "advmove" && !SAIN.AdvancedMovementInterop.PlayerMoveDetect;

    private static void LockNote()
    {
        GUILayout.Label(ZzapUI.AccentTag + T("Advanced Movement가 설치되어 있지 않아 잠겨 있습니다. 설치하면 바로 바꿀 수 있고, 저장된 값은 그대로 남습니다.",
            "Locked because Advanced Movement isn't installed. Install it to change these; the saved values are kept.") + "</color>", ZzapUI.Small);
    }

    // Each main tactic switch as one line: name, plain help, switch, and a dot when it differs from the original preset.
    private static void Overview(GlobalSettingsClass settings, GlobalSettingsClass reference)
    {
        string lastGroup = null;
        foreach (var tactic in ZzapTactics.All)
        {
            if (ZzapTactics.PageOf(tactic) != SettingsMenu.PageTactics)
            {
                continue;
            }
            bool locked = tactic.Group == ZzapTactics.GroupAdvMove && !SAIN.AdvancedMovementInterop.PlayerMoveDetect;
            if (tactic.Group != lastGroup)
            {
                if (lastGroup != null) GUILayout.Space(10f);
                lastGroup = tactic.Group;
                GUILayout.Label(ZzapTactics.GroupName(tactic.Group, EditorText.Korean), ZzapUI.Section);
                if (locked) LockNote();
                GUILayout.Space(2f);
            }
            bool on = tactic.Get(settings);
            GUILayout.BeginHorizontal(ZzapUI.Panel1, GUILayout.Height(52f));
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            string dot = reference != null && tactic.Get(reference) != on ? " " + ZzapUI.AccentTag + "●</color>" : string.Empty;
            GUILayout.Label("<b>" + tactic.Name(EditorText.Korean) + "</b>" + dot, ZzapUI.Name);
            GUILayout.Label(tactic.Help(EditorText.Korean), ZzapUI.Small);
            GUILayout.EndVertical();
            bool next = locked ? on : ZzapUI.Switch(on, 30f, T("켬", "On"), T("끔", "Off"));
            if (locked)
            {
                GUILayout.Label(T("잠김", "Locked"), ZzapUI.Small, GUILayout.Width(60f));
            }
            GUILayout.EndHorizontal();
            if (next != on)
            {
                var captured = tactic;
                ZzapUI.Defer(() => { captured.Set(settings, next); ConfigEditingTracker.Add(captured.NameEn, next); });
            }
            GUILayout.Space(4f);
        }
        if (reference != null)
        {
            GUILayout.Label(T("색 점: 원래 프리셋과 다른 값", "Coloured dot: differs from the original preset"), ZzapUI.Small);
        }
    }
}
