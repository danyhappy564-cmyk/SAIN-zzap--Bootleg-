using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.Server;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.Preset;
using UnityEngine;

namespace SAIN.Editor.GUISections;

/// <summary>
/// zzap fork (2026-10-18, user approved mockup 5): the F6 "Quick settings" tab - preset cards on the left, the low-spec switch
/// and the most changed values on the right. Same list as the web page (SAIN.Preset.Shared QuickSettings); every slider makes
/// bots stronger to the right and each value is read out in plain words (user: "the numbers are too hard to read").
/// </summary>
public static class QuickSettingsGUI
{
    private const float LEFT_WIDTH = 360f;
    private const float RESET_WIDTH = 74f;

    private static int _stylesTheme;
    private static GUIStyle _cardTitle;
    private static GUIStyle _cardTitleLegacy;
    private static GUIStyle _title;
    private static GUIStyle _name;
    private static GUIStyle _muted;
    private static GUIStyle _section;
    private static GUIStyle _value;
    private static GUIStyle _small;
    private static GUIStyle _delta;

    // The values as last saved (or as loaded): a value differing from these is "changed" and gets a reset button.
    private static readonly Dictionary<string, float> _saved = new();
    private static SAINPresetClass _savedFor;

    private static string _newName = string.Empty;
    private static string _pendingDelete;

    private static bool Korean
    {
        get { return EditorText.Korean; }
    }

    private static string T(string korean, string english)
    {
        return Korean ? korean : english;
    }

    public static void Draw()
    {
        var preset = SAINPlugin.LoadedPreset;
        if (preset == null)
        {
            return;
        }
        EnsureStyles();
        var view = View(preset);
        RememberSaved(preset, view);

        GUILayout.BeginHorizontal();

        GUILayout.BeginVertical(GUILayout.Width(LEFT_WIDTH));
        PresetCards();
        GUILayout.EndVertical();

        GUILayout.Space(14f);

        GUILayout.BeginVertical();
        TestNotice(preset);
        LowSpec(view);
        GUILayout.Space(10f);
        _refValues = ReferenceValues(preset);
        ReferenceBar();
        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        Group("aim", view);
        GUILayout.Space(10f);
        Group("behavior", view);
        GUILayout.EndVertical();
        GUILayout.Space(10f);
        GUILayout.BeginVertical();
        Group("sense", view);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
        GUILayout.Label(
            T("위쪽 '저장'을 눌러야 게임과 봇에 적용됩니다. 나머지 설정은 '전역 설정'과 '봇별 설정'에 있습니다.",
              "Press 'Save' at the top to apply to the game and bots. Everything else is under 'Global settings' and 'Per bot'."),
            _muted);
        GUILayout.EndVertical();

        GUILayout.EndHorizontal();
    }

    private static QuickPresetView View(SAINPresetClass preset)
    {
        var bots = preset.BotSettings?.SAINSettings?.Select(kv => new KeyValuePair<string, SAINSettingsGroupClass>(kv.Key.ToString(), kv.Value))
            ?? Enumerable.Empty<KeyValuePair<string, SAINSettingsGroupClass>>();
        return new QuickPresetView(preset.GlobalSettings, bots.ToList());
    }

    private static void RememberSaved(SAINPresetClass preset, QuickPresetView view)
    {
        if (ReferenceEquals(_savedFor, preset) && ConfigEditingTracker.UnsavedChanges)
        {
            return;
        }
        _savedFor = preset;
        _saved.Clear();
        foreach (var q in QuickSettings.All)
        {
            _saved[q.Id] = q.Get(view);
        }
    }

    // ---------------------------------------------------------------- preset cards

    private static void PresetCards()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(T("ZZAP 프리셋 — 난이도 순", "ZZAP PRESETS — BY DIFFICULTY"), _section);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent(T("새로고침", "Refresh"), T("서버에 있는 프리셋 목록을 다시 읽습니다", "Read the preset list from the server again")), ZzapUI.Button, GUILayout.Width(90f), GUILayout.Height(26f)))
        {
            ZzapUI.Defer(PresetHandler.LoadCustomPresetOptions);
        }
        GUILayout.EndHorizontal();
        if (ServerConfigClient.PresetLocked)
        {
            GUILayout.Label(
                string.Format(T("서버가 프리셋 '{0}'을(를) 고정했습니다. 고르기는 잠겨 있고, 값은 바꿀 수 있습니다.", "The server forced the preset '{0}'. Picking is locked; values can still be changed."),
                    QuickSettings.DisplayName(SAINPlugin.LoadedPreset.Info.Name, Korean)),
                _muted);
            return;
        }
        GUILayout.Label(T("고쳐서 저장하면 '이름 [Modified]' 복사본이 생기고, 원본은 그대로 남습니다(모드 업데이트 때 새 값으로 바뀜).",
            "Saving changes makes a 'name [Modified]' copy; the original stays as shipped (mod updates refresh it)."), _muted);

        PendingSwitchBox();
        OldVersionNotice();

        var customs = PresetHandler.CustomPresetOptions;
        foreach (var zzap in QuickSettings.ZzapPresets)
        {
            var def = customs.FirstOrDefault(d => d.Name == zzap.Name);
            if (def != null)
            {
                Card(def, zzap);
            }
        }

        GUILayout.Space(6f);
        GUILayout.Label(T("내 프리셋", "MY PRESETS"), _section);
        bool any = false;
        foreach (var def in customs)
        {
            if (QuickSettings.FindZzap(def.Name) != null || (def.Name == QuickSettings.SimPreset && !PresetHandler.EditorDefaults.DevBotConfigs && SAINPlugin.LoadedPreset.Info.Name != def.Name))
            {
                continue;
            }
            any = true;
            Card(def, null);
        }
        if (!any)
        {
            GUILayout.Label(T("아직 없음 — 아래에서 지금 프리셋을 복사해 만들 수 있습니다.", "None yet - copy the current preset below."), _muted);
        }

        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        _newName = GUILayout.TextField(_newName ?? string.Empty, 40, ZzapUI.FieldStyle, GUILayout.Height(30f));
        if (GUILayout.Button(new GUIContent(T("+ 만들기", "+ Create"), T("지금 프리셋(바꾼 값 포함)을 이 이름으로 복사", "Copy the current preset (with its changes) under this name")), ZzapUI.ButtonPrimary, GUILayout.Width(90f), GUILayout.Height(30f)))
        {
            ZzapUI.Defer(CreateCopy);
        }
        var loaded = SAINPlugin.LoadedPreset.Info;
        if (loaded.IsCustom && !PresetSavePolicy.IsProtected(loaded.Name)
            && GUILayout.Button(new GUIContent(T("이름 바꾸기", "Rename"), string.Format(T("지금 프리셋 '{0}'의 이름을 왼쪽 칸의 이름으로 바꿉니다", "Rename the current preset '{0}' to the name on the left"), loaded.Name)), ZzapUI.Button, GUILayout.Width(100f), GUILayout.Height(30f)))
        {
            ZzapUI.Defer(RenameCurrent);
        }
        GUILayout.EndHorizontal();
        PresetInfo(loaded);
        if (_renameNote != null)
        {
            GUILayout.Label(_renameNote, _muted);
        }
        GUILayout.Label(T("카드를 누르면 바로 그 프리셋으로 바뀝니다.", "Click a card to switch to that preset."), _muted);
    }

    // zzap fork (2026-10-18): drawn by hand so the card grows with its text (the first version was a button with a fixed
    // minimum height, and "zzap 저사양 [테스트]" spilled out of it in game). Level = three small bars at the top right.
    private static void Card(SAINPresetDefinition def, ZzapPresetCard zzap)
    {
        bool selected = SAINPlugin.LoadedPreset.Info.Name == def.Name;
        bool deletable = def.IsCustom && zzap == null;
        string tagText = zzap?.TagKo == null ? null : zzap.Tag(Korean);
        string shownName = QuickSettings.DisplayName(def.Name, Korean);
        bool showTag = tagText != null && shownName.IndexOf("[" + tagText + "]", System.StringComparison.Ordinal) < 0;
        string summary = zzap != null ? zzap.Summary(Korean) : Short(QuickSettings.DisplayDescription(def.Description, Korean));
        bool legacy = zzap?.Legacy == true;

        float width = LEFT_WIDTH - (deletable ? (_pendingDelete == def.Name ? 62f : 34f) : 0f);
        float summaryHeight = string.IsNullOrEmpty(summary) ? 0f : _small.CalcHeight(new GUIContent(summary), width - 24f);
        float height = 34f + summaryHeight + 8f;

        GUILayout.BeginHorizontal();
        Rect rect = GUILayoutUtility.GetRect(width, height, GUILayout.Width(width), GUILayout.Height(height));
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            ZzapUI.Fill(rect, selected ? ZzapUI.AccentTint : hover ? ZzapUI.PanelHover : ZzapUI.Panel);
            Color border = selected ? ZzapUI.Accent : ZzapUI.Line;
            ZzapUI.Fill(new Rect(rect.x, rect.y, rect.width, 1f), border);
            ZzapUI.Fill(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), border);
            ZzapUI.Fill(new Rect(rect.x, rect.y, 1f, rect.height), border);
            ZzapUI.Fill(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), border);
            if (zzap != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    ZzapUI.Fill(new Rect(rect.xMax - 12f - (3 - i) * 20f, rect.y + 15f, 16f, 5f), i < zzap.Level ? ZzapUI.Accent : ZzapUI.Track);
                }
            }
        }
        string title = "<b>" + shownName + "</b>" + (showTag ? "  " + ZzapUI.AccentTag + "[" + tagText + "]</color>" : string.Empty);
        GUI.Label(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 24f - (zzap != null ? 70f : 0f), 24f), title, legacy ? _cardTitleLegacy : _cardTitle);
        if (summaryHeight > 0f)
        {
            GUI.Label(new Rect(rect.x + 12f, rect.y + 32f, rect.width - 24f, summaryHeight), summary, _small);
        }
        if (GUI.Button(rect, new GUIContent(string.Empty, QuickSettings.DisplayDescription(def.Description, Korean)), GUIStyle.none) && !selected)
        {
            Sounds.PlaySound(EUISoundType.MenuCheckBox);
            var picked = def;
            if (ConfigEditingTracker.UnsavedChanges)
            {
                ZzapUI.Defer(() => _pendingSwitch = picked);
            }
            else
            {
                ZzapUI.Defer(() => SwitchTo(picked, false));
            }
        }
        if (deletable)
        {
            if (_pendingDelete == def.Name)
            {
                if (GUILayout.Button(new GUIContent(T("삭제!", "Delete!"), T("한 번 더 누르면 지웁니다", "Click again to delete")), ZzapUI.ButtonPrimary, GUILayout.Width(56f), GUILayout.Height(height)))
                {
                    var target = def;
                    ZzapUI.Defer(() => Delete(target));
                }
            }
            else if (GUILayout.Button(new GUIContent("X", T("이 프리셋 삭제", "Delete this preset")), ZzapUI.Button, GUILayout.Width(28f), GUILayout.Height(height)))
            {
                string name = def.Name;
                ZzapUI.Defer(() => _pendingDelete = name);
            }
        }
        GUILayout.EndHorizontal();
        GUILayout.Space(4f);
    }

    // ---------------------------------------------------------------- switching with unsaved changes

    private static SAINPresetDefinition _pendingSwitch;

    // The editor changes the loaded preset's cached copy directly, so unsaved values used to survive a switch and come back
    // looking saved. Now a switch with unsaved changes asks first, and "discard" really restores the preset as last saved.
    private static void PendingSwitchBox()
    {
        if (_pendingSwitch == null)
        {
            return;
        }
        GUILayout.BeginVertical(ZzapUI.PanelAccent);
        GUILayout.Label(
            string.Format(
                T("저장 안 한 변경 {0}개가 있습니다. '{1}'(으)로 바꾸기 전에 어떻게 할까요?", "{0} unsaved changes. What should happen before switching to '{1}'?"),
                ConfigEditingTracker.EditedConfigValues.Count,
                _pendingSwitch.Name),
            _small);
        GUILayout.BeginHorizontal();
        var target = _pendingSwitch;
        if (GUILayout.Button(new GUIContent(T("저장하고 바꾸기", "Save, then switch"), T("지금 값을 저장(zzap 프리셋이면 [Modified] 복사본)한 뒤 바꿈", "Saves first (a [Modified] copy for zzap presets), then switches")), ZzapUI.ButtonPrimary, GUILayout.Height(28f)))
        {
            ZzapUI.Defer(() => SwitchTo(target, true));
        }
        if (GUILayout.Button(new GUIContent(T("버리고 바꾸기", "Discard and switch"), T("바꾼 값을 버리고 저장된 상태로 되돌린 뒤 바꿈", "Throws the changes away (back to the saved state), then switches")), ZzapUI.Button, GUILayout.Height(28f)))
        {
            ZzapUI.Defer(() => SwitchTo(target, false));
        }
        if (GUILayout.Button(T("취소", "Cancel"), ZzapUI.Button, GUILayout.Height(28f)))
        {
            ZzapUI.Defer(() => _pendingSwitch = null);
        }
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
        GUILayout.Space(6f);
    }

    private static void SwitchTo(SAINPresetDefinition target, bool saveFirst)
    {
        _pendingSwitch = null;
        var current = SAINPlugin.LoadedPreset?.Info;
        if (saveFirst)
        {
            SAINPresetClass.ExportAll(SAINPlugin.LoadedPreset);
            if (ConfigEditingTracker.UnsavedChanges)
            {
                // Not saved (editing locked by the server, or a sim cross-check is running): stay, keep the changes.
                Sounds.PlaySound(EUISoundType.ErrorMessage);
                return;
            }
        }
        else if (current != null && ConfigEditingTracker.UnsavedChanges)
        {
            if (current.IsCustom)
            {
                PresetSync.RevertCustom(current.Name);
            }
            else
            {
                PresetSync.RefreshServerDefaults();
            }
        }
        ConfigEditingTracker.Clear();
        PresetHandler.LoadCustomPresetOptions();
        PresetHandler.ApplyDefinition(PresetHandler.FindDefinitionByName(target.Name) ?? target);
    }

    private static string Short(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        return text.Length <= 90 ? text : text.Substring(0, 90) + "…";
    }

    private static void CreateCopy()
    {
        string name = System.Text.RegularExpressions.Regex.Replace((_newName ?? string.Empty).Trim(), @"[^\w \-\[\]]", "");
        if (name.Length == 0 || PresetHandler.CustomPresetOptions.Any(d => d.Name == name))
        {
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        SAINPresetDefinition copy = SAINPlugin.LoadedPreset.Info.Clone();
        copy.Name = name;
        copy.Creator = "user";
        copy.SAINVersion = SAINVersionInfo.SAINPresetVersion;
        copy.DateCreated = System.DateTime.Today.ToString();
        PresetHandler.SavePresetDefinition(copy);
        if (!PresetHandler.InitPresetFromDefinition(copy, true))
        {
            // Not saved (refused by the server or a shipped name): keep the edits marked unsaved.
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        PresetHandler.LoadCustomPresetOptions();
        ConfigEditingTracker.Clear();
        Sounds.PlaySound(EUISoundType.InsuranceInsured);
        _newName = string.Empty;
    }

    private static string _renameNote;

    // zzap (user 2026-11-04 "let me rename my presets"): renames the loaded preset - saved under the new name first, the old file
    // removed only after that worked (same order as the old preset-management "Save Info"). Shipped zzap presets can't be renamed.
    private static void RenameCurrent()
    {
        _renameNote = null;
        var info = SAINPlugin.LoadedPreset.Info;
        string name = System.Text.RegularExpressions.Regex.Replace((_newName ?? string.Empty).Trim(), @"[^\w \-\[\]]", "");
        if (!info.IsCustom || PresetSavePolicy.IsProtected(info.Name) || PresetSavePolicy.IsProtected(name))
        {
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        if (ConfigEditingTracker.UnsavedChanges)
        {
            _renameNote = T("저장 안 한 변경이 있습니다. 먼저 저장하거나 되돌린 뒤 이름을 바꾸세요.", "There are unsaved changes. Save or revert them first, then rename.");
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        if (name.Length == 0 || name == info.Name || PresetHandler.CustomPresetOptions.Any(d => d.Name == name))
        {
            _renameNote = T("새 이름을 왼쪽 칸에 적으세요(이미 있는 이름은 안 됨).", "Type a new name in the box on the left (not one that already exists).");
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        var old = info;
        var renamed = info.Clone();
        renamed.Name = name;
        PresetHandler.SavePresetDefinition(renamed);
        if (!PresetHandler.InitPresetFromDefinition(renamed, true))
        {
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        PresetSelection.DeletePreset(old);
        PresetHandler.LoadCustomPresetOptions();
        Sounds.PlaySound(EUISoundType.InsuranceInsured);
        _newName = string.Empty;
    }

    // ---------------------------------------------------------------- description and author of my own preset

    private static bool _infoOpen;
    private static string _infoFor;
    private static string _infoDescription = string.Empty;
    private static string _infoCreator = string.Empty;

    private static void PresetInfo(SAINPresetDefinition info)
    {
        if (!info.IsCustom || !info.CanEditName || PresetSavePolicy.IsProtected(info.Name))
        {
            return;
        }
        bool open = _infoOpen && _infoFor == info.Name;
        if (ZzapUI.ListItem((open ? "▾ " : "▸ ") + T("설명·만든 사람 고치기", "Edit description and author"), null, open))
        {
            ZzapUI.Defer(() =>
            {
                _infoOpen = !open;
                _infoFor = info.Name;
                _infoDescription = info.Description ?? string.Empty;
                _infoCreator = info.Creator ?? string.Empty;
                _renameNote = null;
            });
        }
        if (!open)
        {
            return;
        }
        GUILayout.Label(T("설명", "Description"), _muted);
        _infoDescription = GUILayout.TextField(_infoDescription, 300, ZzapUI.FieldStyle, GUILayout.Height(30f), GUILayout.Width(LEFT_WIDTH - 8f));
        GUILayout.Label(T("만든 사람", "Author"), _muted);
        GUILayout.BeginHorizontal();
        _infoCreator = GUILayout.TextField(_infoCreator, 40, ZzapUI.FieldStyle, GUILayout.Height(30f));
        if (GUILayout.Button(T("저장", "Save"), ZzapUI.ButtonPrimary, GUILayout.Width(90f), GUILayout.Height(30f)))
        {
            ZzapUI.Defer(SaveInfo);
        }
        GUILayout.EndHorizontal();
    }

    private static void SaveInfo()
    {
        var info = SAINPlugin.LoadedPreset.Info;
        if (_infoFor != info.Name || !info.IsCustom || PresetSavePolicy.IsProtected(info.Name))
        {
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        if (ConfigEditingTracker.UnsavedChanges)
        {
            _renameNote = T("저장 안 한 변경이 있습니다. 먼저 저장하거나 되돌린 뒤 설명을 바꾸세요.", "There are unsaved changes. Save or revert them first, then change the description.");
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        var edited = info.Clone();
        edited.Description = _infoDescription.Trim();
        edited.Creator = _infoCreator.Trim();
        if (!PresetSync.PublishCustom(SAINPlugin.LoadedPreset, edited))
        {
            _renameNote = T("서버가 저장을 받지 않았습니다.", "The server refused to save it.");
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        PresetHandler.InitPresetFromDefinition(edited);
        PresetHandler.LoadCustomPresetOptions();
        _infoOpen = false;
        _renameNote = null;
        Sounds.PlaySound(EUISoundType.InsuranceInsured);
    }

    private static void OldVersionNotice()
    {
        var info = SAINPlugin.LoadedPreset.Info;
        string version = string.IsNullOrEmpty(info.SAINPresetVersion) ? info.SAINVersion : info.SAINPresetVersion;
        if (!info.IsCustom || version == SAINVersionInfo.SAINPresetVersion)
        {
            return;
        }
        GUILayout.BeginVertical(ZzapUI.Notice, GUILayout.Width(LEFT_WIDTH));
        GUILayout.Label(
            string.Format(
                T("이 프리셋은 옛 판({0})에서 만들었습니다. 지금은 {1}입니다. 새로 생긴 설정은 기본값으로 들어가므로 봇이 생각과 다르게 움직일 수 있습니다.",
                    "This preset was made with an older version ({0}); this is {1}. Newer settings use their defaults, so bots may not act as you expect."),
                version, SAINVersionInfo.SAINPresetVersion),
            ZzapUI.NoticeText);
        GUILayout.EndVertical();
        GUILayout.Space(6f);
    }

    private static void Delete(SAINPresetDefinition def)
    {
        _pendingDelete = null;
        if (PresetSavePolicy.IsProtected(def.Name))
        {
            Sounds.PlaySound(EUISoundType.ErrorMessage);
            return;
        }
        if (SAINPlugin.LoadedPreset.Info.Name == def.Name)
        {
            PresetHandler.loadDefault();
        }
        PresetSelection.DeletePreset(def);
        PresetHandler.LoadCustomPresetOptions();
        Sounds.PlaySound(EUISoundType.MalfunctionExamined);
    }

    // ---------------------------------------------------------------- test switches left on (their tab is hidden by default)

    private static void TestNotice(SAINPresetClass preset)
    {
        if (!TestSwitches.AnyOn(preset.GlobalSettings))
        {
            return;
        }
        bool sim = preset.Info?.Name == QuickSettings.SimPreset;
        GUILayout.BeginHorizontal(ZzapUI.Notice);
        GUILayout.Label(
            "<b>" + T("시험용 스위치가 켜져 있습니다", "Test switches are on") + "</b>  " + string.Join(", ", TestSwitches.Names(preset.GlobalSettings, Korean))
                + "\n<size=12>" + (sim
                    ? T("봇끼리 돌리는 시험 전용 프리셋입니다. 실제로 플레이할 때는 다른 프리셋을 고르세요.", "This preset is only for unattended bot tests. Pick another one to play.")
                    : T("봇이 시험할 때처럼 억지로 움직입니다. 실제로 플레이할 때는 끄세요.", "Bots are forced to act as in a test. Turn them off to play.")) + "</size>",
            ZzapUI.NoticeText);
        if (!sim && GUILayout.Button(T("모두 끄기", "Turn all off"), ZzapUI.Button, GUILayout.Height(28f), GUILayout.Width(110f)))
        {
            ZzapUI.Defer(() =>
            {
                TestSwitches.TurnOff(preset.GlobalSettings);
                ConfigEditingTracker.Add("Test switches", false);
            });
        }
        GUILayout.EndHorizontal();
        GUILayout.Space(10f);
    }

    // ---------------------------------------------------------------- low-spec switch

    private static void LowSpec(QuickPresetView view)
    {
        int on = QuickSettings.LowSpecCount(view);
        int total = QuickSettings.LowSpec.Length;
        GUILayout.BeginVertical(on == total ? ZzapUI.PanelAccent : ZzapUI.Panel1);
        GUILayout.BeginHorizontal();
        GUILayout.Label(
            "<b>" + T("저사양 PC — 한 번에 맞추기", "Low-spec PC — one switch") + "</b>  <size=12>"
                + T("난이도는 그대로, 프레임을 잡아먹는 계산만 줄임", "keeps the difficulty, only cuts the costly calculations") + "</size>",
            _title);
        GUILayout.FlexibleSpace();
        string state = on == total ? T("켬", "On") : on == 0 ? T("끔", "Off") : T("일부", "Partly");
        bool newValue = ZzapUI.Switch(on == total, 30f, $"{state} ({on}/{total})", $"{state} ({on}/{total})");
        if (newValue != (on == total))
        {
            if (newValue)
            {
                QuickSettings.ApplyLowSpec(view);
            }
            else
            {
                QuickSettings.RestoreLowSpec(view, null);
            }
            ConfigEditingTracker.Add("Low-spec PC", newValue);
        }
        GUILayout.EndHorizontal();

        var items = QuickSettings.LowSpec;
        for (int i = 0; i < items.Length; i += 3)
        {
            GUILayout.BeginHorizontal();
            for (int j = i; j < i + 3 && j < items.Length; j++)
            {
                bool itemOn = items[j].IsLowSpec(view);
                GUILayout.Label((itemOn ? "<color=#5fd4a6>● " : "<color=#b3b5ba>○ ") + items[j].Name(Korean) + "</color>", _small, GUILayout.Width(400f));
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndVertical();
    }

    // ---------------------------------------------------------------- value rows

    // ---------------------------------------------------------------- comparison reference (mockup 7)

    private const string SAVED = "";
    private static readonly string[] _referenceNames = QuickSettings.ReferenceOrder;
    private static string _reference = "zzap";
    private static Dictionary<string, float> _refValues = new();

    private static string ReferenceLabel(string name) => QuickSettings.ReferenceLabel(name, Korean);

    // The reference preset's quick values. The preset being edited and "Saved" both use the snapshot taken when it was
    // loaded or last saved, so the bars show exactly what changed since then.
    private static int _refFrame = -1;
    private static string _refFor;

    private static Dictionary<string, float> ReferenceValues(SAINPresetClass preset)
    {
        // Several GUI events run per frame; read the reference preset once per frame.
        if (_refFrame == Time.frameCount && _refFor == _reference)
        {
            return _refValues;
        }
        _refFrame = Time.frameCount;
        _refFor = _reference;
        if (_reference == SAVED || _reference == preset.Info.Name || !PresetSync.TryGetCustomBundle(_reference, out var bundle) || bundle?.GlobalSettings == null)
        {
            return _saved;
        }
        var bots = bundle.BotSettings.Select(kv => new KeyValuePair<string, SAINSettingsGroupClass>(kv.Key.ToString(), kv.Value)).ToList();
        var view = new QuickPresetView(bundle.GlobalSettings, bots);
        var values = new Dictionary<string, float>();
        foreach (var q in QuickSettings.All)
        {
            values[q.Id] = q.Get(view);
        }
        return values;
    }

    private static float RefValue(QuickSetting q, float fallback)
    {
        return _refValues.TryGetValue(q.Id, out float value) ? value : fallback;
    }

    private static void ReferenceBar()
    {
        GUILayout.BeginHorizontal(ZzapUI.Panel1);
        GUILayout.Label(T("비교 기준", "Compare with"), _section, GUILayout.Height(28f));
        foreach (string name in _referenceNames)
        {
            if (name != SAVED && !PresetSync.TryGetCustomBundle(name, out _))
            {
                continue;
            }
            bool selected = _reference == name;
            string tip = name == SAVED ? T("불러오거나 저장한 뒤 바꾼 것만 막대로 보기", "Bars show only what changed since the preset was loaded or saved") : T("이 프리셋 값과 비교", "Compare with this preset's values");
            if (GUILayout.Button(new GUIContent(ReferenceLabel(name), tip), selected ? ZzapUI.Pill : ZzapUI.Button, GUILayout.Height(28f), GUILayout.MinWidth(70f)))
            {
                Sounds.PlaySound(EUISoundType.MenuCheckBox);
                string picked = name;
                ZzapUI.Defer(() => _reference = picked);
            }
        }
        GUILayout.Space(16f);
        Swatch(ZzapUI.Text, 3f, 16f);
        GUILayout.Label(T("기준 위치", "reference"), _muted, GUILayout.Height(28f));
        Swatch(ZzapUI.Harder, 30f, 6f);
        GUILayout.Label(T("기준보다 봇 강함 = 어려워짐", "bots stronger = harder"), _muted, GUILayout.Height(28f));
        Swatch(ZzapUI.Easier, 30f, 6f);
        GUILayout.Label(T("봇 약함 = 쉬워짐", "bots weaker = easier"), _muted, GUILayout.Height(28f));
        GUILayout.Label(T("· 슬라이더는 오른쪽 = 봇 강함", "· right = stronger bots"), _muted, GUILayout.Height(28f));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private static void Swatch(Color color, float width, float height)
    {
        Rect rect = GUILayoutUtility.GetRect(width + 8f, 28f, GUILayout.Width(width + 8f), GUILayout.Height(28f));
        if (Event.current.type == EventType.Repaint)
        {
            ZzapUI.Fill(new Rect(rect.x + 4f, rect.center.y - height / 2f, width, height), color);
        }
    }

    private static string DeltaColor(int direction)
    {
        return direction > 0 ? ZzapUI.HarderHex : direction < 0 ? ZzapUI.EasierHex : ZzapUI.DimHex;
    }

    private static void Group(string group, QuickPresetView view)
    {
        GUILayout.BeginVertical(ZzapUI.Panel1);
        GUILayout.BeginHorizontal();
        GUILayout.Label("<b>" + QuickSettings.GroupName(group, Korean) + "</b>", _title);
        GUILayout.FlexibleSpace();
        GUILayout.Label(T("← 봇 약하게 · 강하게 →", "← weaker bots · stronger →"), _small);
        GUILayout.EndHorizontal();
        foreach (var q in QuickSettings.All)
        {
            if (q.Group != group)
            {
                continue;
            }
            if (q.Kind == QuickKind.Toggle)
            {
                ToggleRow(q, view);
            }
            else
            {
                NumberRow(q, view);
            }
        }
        GUILayout.EndVertical();
    }

    private static bool Changed(QuickSetting q, float value, out float saved)
    {
        return _saved.TryGetValue(q.Id, out saved) && Mathf.Abs(saved - value) > 0.0001f;
    }

    private static string ChangedMark(bool changed)
    {
        return changed ? "  " + ZzapUI.AccentTag + "<size=11>● " + T("바꿈", "changed") + "</size></color>" : string.Empty;
    }

    // Mockup 7: name and "reference → now  ▼ weaker · 25% slower" on top, the difference slider under it, the meaning below.
    private static void NumberRow(QuickSetting q, QuickPresetView view)
    {
        float value = q.Get(view);
        bool changed = Changed(q, value, out float saved);
        float reference = RefValue(q, q.ZzapValue);
        int direction = q.Direction(value, reference);

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent("<b>" + q.Name(Korean) + "</b>" + ChangedMark(changed), q.Help(Korean)), _name, GUILayout.Height(24f));
        GUILayout.FlexibleSpace();
        string delta = $"<color=#989ba2>{ReferenceLabel(_reference)} {q.Format(reference, Korean)}</color>  →  <b>{q.Format(value, Korean)}</b>   "
            + $"<color={DeltaColor(direction)}><b>{q.DeltaText(value, reference, Korean)}</b></color>";
        GUILayout.Label(delta, _delta, GUILayout.Height(24f));
        float newValue = value;
        if (changed)
        {
            if (GUILayout.Button(new GUIContent(T("되돌리기", "Undo"), string.Format(T("저장된 값 {0}(으)로", "Back to the saved {0}"), q.Format(saved, Korean))), ZzapUI.Button, GUILayout.Width(RESET_WIDTH), GUILayout.Height(24f)))
            {
                newValue = saved;
            }
        }
        else
        {
            GUILayout.Space(RESET_WIDTH + 8f);
        }
        GUILayout.EndHorizontal();

        float position = ZzapUI.DiffSlider(q.ToSlider(value), q.Min, q.Max, q.ToSlider(reference), direction, GUILayout.Height(24f), GUILayout.ExpandWidth(true));
        GUILayout.Label(q.Text(value, Korean), _small);
        GUILayout.Space(4f);
        ZzapUI.Separator();

        // Only a moved slider writes: rounding an untouched value to the slider step would change presets on its own
        // (e.g. easy's 0.33 spotting speed).
        if (newValue == value && Mathf.Abs(position - q.ToSlider(value)) > 0.0001f)
        {
            newValue = q.Round(Mathf.Clamp(q.FromSlider(position), q.Min, q.Max));
        }
        if (Mathf.Abs(newValue - value) > 0.0001f)
        {
            q.Set(view, newValue);
            ConfigEditingTracker.Add(q.NameEn, newValue);
        }
    }

    private static void ToggleRow(QuickSetting q, QuickPresetView view)
    {
        float value = q.Get(view);
        bool on = value >= 0.5f;
        bool changed = Changed(q, value, out _);
        bool referenceOn = RefValue(q, q.ZzapValue) >= 0.5f;

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical();
        GUILayout.Label(new GUIContent("<b>" + q.Name(Korean) + "</b>" + ChangedMark(changed), q.Help(Korean)), _name, GUILayout.Height(24f));
        GUILayout.Label(q.Help(Korean), _small);
        GUILayout.EndVertical();
        GUILayout.FlexibleSpace();
        string state = referenceOn ? T("켬", "on") : T("끔", "off");
        string note = referenceOn == on
            ? $"<color=#989ba2>{ReferenceLabel(_reference)}{T("과 같음", ": same")}</color>"
            : $"<color=#989ba2>{ReferenceLabel(_reference)} {state} →</color>";
        GUILayout.Label(note, _delta, GUILayout.Height(36f));
        bool newOn = ZzapUI.Switch(on, 36f);
        GUILayout.EndHorizontal();
        GUILayout.Space(4f);
        ZzapUI.Separator();

        if (newOn != on)
        {
            q.Set(view, newOn ? 1f : 0f);
            ConfigEditingTracker.Add(q.NameEn, newOn);
        }
    }

    // ---------------------------------------------------------------- styles

    private static void EnsureStyles()
    {
        ZzapUI.EnsureStyles();
        if (_stylesTheme == ZzapUI.ThemeVersion && _cardTitle != null)
        {
            return;
        }
        _stylesTheme = ZzapUI.ThemeVersion;
        // One-line styles turn wrapping off: Unity's default label wraps, and next to the "reference -> now" text the names
        // were squeezed into two clipped lines (user's screenshot).
        _cardTitle = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 15, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false };
        SetText(_cardTitle, ZzapUI.Text);
        _cardTitleLegacy = new GUIStyle(_cardTitle);
        SetText(_cardTitleLegacy, ZzapUI.Dim);

        _title = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 15, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        SetText(_title, Color.white);

        _name = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 14, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        SetText(_name, ZzapUI.Text);

        _small = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 12, wordWrap = true, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Overflow };
        SetText(_small, ZzapUI.Muted);

        _muted = new GUIStyle(_small) { fontSize = 12 };

        _section = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        SetText(_section, ZzapUI.Accent);

        _delta = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 13, alignment = TextAnchor.MiddleRight, wordWrap = false };
        SetText(_delta, ZzapUI.Text);

        _value = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
        SetText(_value, Color.white);
    }

    private static void SetText(GUIStyle style, Color color)
    {
        style.normal.textColor = color;
        style.onNormal.textColor = color;
        style.hover.textColor = color;
        style.onHover.textColor = color;
        style.active.textColor = color;
        style.onActive.textColor = color;
        style.focused.textColor = color;
        style.onFocused.textColor = color;
    }
}
