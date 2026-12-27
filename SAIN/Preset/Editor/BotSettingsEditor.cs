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

    private const string OVERVIEW = SettingsMenu.Overview;

    // The tab row above the panels.
    private const float TOPIC_ROW = 44f;

    private sealed class PageState
    {
        public string Selected;
        public string Search = string.Empty;
        public Vector2 ListScroll;
        public Vector2 Scroll;
        /// <summary>The group last opened under each tab.</summary>
        public readonly Dictionary<string, string> Last = new();
    }

    private static readonly Dictionary<string, PageState> _pages = new();

    private static readonly MapSelection _maps = new();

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
        var topic = SettingsMenu.TopicOf(page, selected);

        BeginHorizontal();
        GUILayout.BeginVertical(Width(ZzapUI.SIDE_WIDTH));
        string typed = ZzapUI.Search(search, EditorText.UI("Search settings (Korean or English)"));
        if (typed != search) ZzapUI.Defer(() => state.Search = typed);
        GUILayout.EndVertical();
        Space(12f);
        foreach (var other in SettingsMenu.TopicsOn(page))
        {
            if (GUILayout.Button(other.Name(EditorText.Korean), !searching && other == topic ? ZzapUI.TopicOn : ZzapUI.Topic, Height(32f), GUILayout.ExpandWidth(false)))
            {
                var target = other;
                ZzapUI.Defer(() => Select(state, target.Groups.Length == 0 ? target.Id : state.Last.TryGetValue(target.Id, out string last) ? last : target.Groups[0]));
            }
        }
        FlexibleSpace();
        EndHorizontal();
        Space(TOPIC_ROW - 32f);

        float height = ZzapUI.PANEL_HEIGHT - TOPIC_ROW;
        BeginHorizontal();
        // The overview is one list of switches: no groups to pick, so it takes the whole width.
        var listed = topic == null ? SettingsMenu.OnPage(page).ToList() : SettingsMenu.InTopic(topic).ToList();
        if (listed.Count > 0)
        {
            GUILayout.BeginVertical(ZzapUI.Panel1, Width(ZzapUI.SIDE_WIDTH), Height(height));
            state.ListScroll = BeginScrollView(state.ListScroll, GUILayout.ExpandHeight(true));
            foreach (var group in listed)
            {
                Item(state, topic, group, searching);
                ZzapUI.Separator();
            }
            EndScrollView();
            GUILayout.EndVertical();
            Space(12f);
        }

        GUILayout.BeginVertical(ZzapUI.Panel1, Height(height), GUILayout.ExpandWidth(true));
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
                T("모든 봇에 적용됩니다. 봇 종류마다 다르게 하려면 '봇별 설정'의 전술 (ZZAP) 칸에서 바꾸고, 세부 숫자는 위쪽의 다른 분류에서 바꿉니다.",
                    "Applies to every bot. To differ by bot type, use the Tactics (ZZAP) tab in 'Per bot'. The exact numbers are under the other tabs above."));
            state.Scroll = BeginScrollView(state.Scroll, GUILayout.ExpandHeight(true));
            Overview(settings, baseline);
            EndScrollView();
        }
        else if (selected == "maps")
        {
            var group = SettingsMenu.Groups.First(g => g.Id == selected);
            ZzapUI.PanelHeading(group.Name(EditorText.Korean),
                T("모든 봇에 곱해집니다. 1 = 그대로. 봇 종류마다 따로 곱하려면 '봇별 설정'의 맵별 보정에서 바꿉니다.",
                    "Multiplied into every bot. 1 = unchanged. For some bot types only, use Per map in 'Per bot'."));
            state.Scroll = BeginScrollView(state.Scroll, GUILayout.ExpandHeight(true));
            MapModifiersGUI.Draw("global.maps", MapModifierSet.ForEveryBot(settings.Location, baseline?.Location ?? settings.Location), _maps, ZzapUI.Defer, ConfigEditingTracker.Add);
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

    private static void Select(PageState state, string id)
    {
        state.Selected = id;
        state.Search = string.Empty;
        state.Scroll = Vector2.zero;
    }

    private static void Item(PageState state, SettingsTopic topic, SettingsGroup group, bool searching)
    {
        if (ZzapUI.ListItem(group.Name(EditorText.Korean), group.Hint(EditorText.Korean), !searching && state.Selected == group.Id, null, 0f, 48f, detailOnNewLine: true))
        {
            ZzapUI.Defer(() =>
            {
                Select(state, group.Id);
                if (topic != null) state.Last[topic.Id] = group.Id;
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

    // Each main tactic switch: name, plain help, switch, and a dot when it differs from the original preset. Two in a row.
    private static void Overview(GlobalSettingsClass settings, GlobalSettingsClass reference)
    {
        foreach (var tactics in ZzapTactics.All.Where(t => ZzapTactics.PageOf(t) == SettingsMenu.PageTactics).GroupBy(t => t.Group))
        {
            bool locked = tactics.Key == ZzapTactics.GroupAdvMove && !SAIN.AdvancedMovementInterop.PlayerMoveDetect;
            GUILayout.Space(8f);
            GUILayout.Label(ZzapTactics.GroupName(tactics.Key, EditorText.Korean), ZzapUI.Section);
            if (locked) LockNote();
            ZzapUI.TwoColumns("overview", tactics.ToList(), tactic => Tactic(settings, reference, tactic, locked));
            GUILayout.Space(8f);
        }
        if (reference != null)
        {
            GUILayout.Label(T("색 점: 원래 프리셋과 다른 값", "Coloured dot: differs from the original preset"), ZzapUI.Small);
        }
    }

    private static void Tactic(GlobalSettingsClass settings, GlobalSettingsClass reference, ZzapTactic tactic, bool locked)
    {
        bool on = tactic.Get(settings);
        GUILayout.BeginHorizontal();
        GUILayout.Label("<b>" + tactic.Name(EditorText.Korean) + "</b>", ZzapUI.NameLine, Height(26f), GUILayout.ExpandWidth(false));
        ZzapUI.ChangeMark(reference != null && tactic.Get(reference) != on, 26f);
        FlexibleSpace();
        bool next = locked ? on : ZzapUI.Switch(on, 26f, T("켬", "On"), T("끔", "Off"));
        if (locked)
        {
            GUILayout.Label(T("잠김", "Locked"), ZzapUI.SmallLine, Height(26f), GUILayout.ExpandWidth(false));
        }
        GUILayout.EndHorizontal();
        ZzapUI.Help("tactic." + tactic.NameEn, tactic.Help(EditorText.Korean));
        if (next != on)
        {
            ZzapUI.Defer(() => { tactic.Set(settings, next); ConfigEditingTracker.Add(tactic.NameEn, next); });
        }
    }
}
