using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.UI;
using SAIN.Editor;
using SAIN.Editor.GUISections;
using SAIN.Editor.Util;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Models.Structs;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.GearStealthValues;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Components.RotationController;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GearStealthValues;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.Models;
using SAIN.Preset.Shared.Models.Enums;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.Preset.Shared.Personalities;
using UnityEngine;
using static SAIN.Editor.SAINLayout;

namespace SAIN.Attributes;

public class AttributesGUI
{
    public static ConfigInfoClass GetAttributeInfo(MemberInfo member)
    {
        string name = member.Name + member.DeclaringType.Name;
        AddAttributesToDictionary(name, member);
        if (_attributeClasses.TryGetValue(name, out var value))
        {
            return value;
        }
        return null;
    }

    private static void AddAttributesToDictionary(string name, MemberInfo member)
    {
        if (!_attributeClasses.ContainsKey(name) && !_failedAdds.Contains(name))
        {
            var attributes = new ConfigInfoClass(member);
            if (attributes.ValueType != null)
            {
                _attributeClasses.Add(name, attributes);
            }
            else
            {
                _failedAdds.Add(name);
            }
        }
    }

    public static object EditValue(
        ref object value,
        object settingsObject,
        ConfigInfoClass attributes,
        out bool wasEdited,
        int listDepth,
        GUIEntryConfig config = null,
        string search = null
    )
    {
        CheckEditValue(ref value, settingsObject, attributes, out wasEdited, listDepth, config, search);
        if (wasEdited)
        {
            if (value is ISAINSettings || value is ISettingsGroup)
            {
                // is not
            }
            else
            {
                ConfigEditingTracker.Add(attributes.Name, value);
            }
        }
        return value;
    }

    private static object CheckEditValue(
        ref object value,
        object settingsObject,
        ConfigInfoClass info,
        out bool wasEdited,
        int listDepth,
        GUIEntryConfig config = null,
        string search = null
    )
    {
        wasEdited = false;
        if (value != null && info != null && !info.DoNotShowGUI)
        {
            config = config ?? _defaultEntryConfig;

            if (value is string stringValue)
            {
                DisplayString(stringValue, listDepth, config, info);
                return value;
            }

            if (value is float || value is bool || value is int || value is EPersonality)
            {
                value = EditFloatBoolInt(ref value, settingsObject, info, config, listDepth, out wasEdited);
                return value;
            }

            if (value is EHeardFromPeaceBehavior peaceBehavior)
            {
                // zzap fork: this used to be skipped (never shown in F6); now one button per option.
                return EditPeaceBehavior(peaceBehavior, info, config, listDepth, out wasEdited);
            }

            if (!ExpandableList(info, config.EntryHeight + 3, listDepth++, config))
            {
                return value;
            }
            //if (CheckEditDictionary(ref value, ref wasEdited, listDepth, config, search))
            //{
            //    return value;
            //}
            if (value is ISAINSettings settings)
            {
                listDepth++;
                EditAllValuesInObj(settings, out wasEdited, search, config, listDepth);
                return value;
            }
            if (value is ISettingsGroup group)
            {
                listDepth++;
                EditAllValuesInObj(group, out wasEdited, search, config, listDepth);
                return value;
            }
            value = FindListTypeAndEdit(ref value, settingsObject, info, listDepth, out wasEdited, config, search);
        }
        return value;
    }

    private static EHeardFromPeaceBehavior EditPeaceBehavior(
        EHeardFromPeaceBehavior current,
        ConfigInfoClass info,
        GUIEntryConfig config,
        int listDepth,
        out bool wasEdited
    )
    {
        CreateLabelStyle();
        float height = RowHeight - 4f;
        StartConfigEntry(listDepth, config, info);
        RowLabel(new GUIContent(info.Name, info.Description));

        EHeardFromPeaceBehavior selected = current;
        foreach (EHeardFromPeaceBehavior option in EnumValues.GetEnum<EHeardFromPeaceBehavior>())
        {
            bool on = Toggle(option == current, EditorText.Value(option), EUISoundType.MenuCheckBox, Width(150f), Height(height));
            if (on && option != current)
            {
                selected = option;
            }
        }
        FlexibleSpace();
        EndConfigEntry();

        wasEdited = selected != current;
        return selected;
    }

    private static bool CheckEditDictionary(ref object value, ref bool wasEdited, int listDepth, GUIEntryConfig config, string search)
    {
        if (value is Dictionary<EBotLookMode, TurnSettings> dictionary)
        {
            listDepth++;
            EditGenericStructDictionary(dictionary, out wasEdited, config, listDepth, search);
            return true;
        }
        return false;
    }

    private static void EditGenericStructDictionary<T, K>(
        Dictionary<T, K> dictionary,
        out bool wasEdited,
        GUIEntryConfig entryConfig,
        int listDepth,
        string search
    )
        where T : Enum
        where K : struct
    {
        wasEdited = false;
        Dictionary<T, K> changedValues = [];
        foreach (KeyValuePair<T, K> item in dictionary)
        {
            object value = item.Value;
            if (
                ExpandableList(
                    EditorText.Value(item.Key),
                    string.Empty,
                    PresetHandler.EditorDefaults.ConfigEntryHeight + 3,
                    listDepth,
                    entryConfig
                )
            )
            {
                ConfigParams config = new()
                {
                    EntryConfig = entryConfig,
                    ListDepth = listDepth,
                    SettingsObject = value,
                    Search = search,
                };
                BeginVertical(0f);
                List<ConfigInfoClass> attributeInfos = [];
                GetAllAttributeInfos(dictionary, attributeInfos, search);
                DisplayOptionsByCategory(config, attributeInfos, out bool newEdit);
                if (newEdit)
                {
                    wasEdited = true;
                    changedValues.Add(item.Key, item.Value);
                }
                attributeInfos.Clear();
                EndVertical(0f);
            }
        }
        foreach (KeyValuePair<T, K> item in changedValues)
        {
            dictionary[item.Key] = item.Value;
        }
    }

    private static void EditSuppressionDict(Dictionary<ESuppressionState, SuppressionConfig> suppDict, out bool wasEdited)
    {
        wasEdited = false;
        CreateLabelStyle();

        BeginVertical(5f);
        foreach (KeyValuePair<ESuppressionState, SuppressionConfig> kvp in suppDict)
        {
            BeginHorizontal(24f);
            string suppStateString = $"{EditorText.UI("Suppression State")}: {EditorText.Value(kvp.Key)}";
            if (ExpandableList(suppStateString, null, PresetHandler.EditorDefaults.ConfigEntryHeight, 1, _defaultEntryConfig)) { }
            EndHorizontal(ROW_INDENT);
        }
        EndVertical(5f);
    }

    public static void DisplayString(string value, float listDepth, GUIEntryConfig entryConfig, ConfigInfoClass info)
    {
        if (value != null && info != null && !info.DoNotShowGUI)
        {
            entryConfig ??= _defaultEntryConfig;
            StartConfigEntry(listDepth, entryConfig, info);
            RowLabel(new GUIContent(info.Name, info.Description));
            Label(value, ZzapUI.Small, Height(RowHeight));
            FlexibleSpace();
            EndConfigEntry();
        }
    }

    public static void DisplayString(string value, float listDepth, GUIEntryConfig entryConfig, float heightOverride = -1)
    {
        if (value != null)
        {
            if (entryConfig == null)
            {
                entryConfig = _defaultEntryConfig;
            }
            StartConfigEntry(listDepth, entryConfig, null);
            if (heightOverride < 0)
            {
                heightOverride = entryConfig.EntryHeight;
            }
            Box(value, Height(heightOverride));
            EndHorizontal(ROW_INDENT);
        }
    }

    public static object FindListTypeAndEdit(
        ref object value,
        object settingsObject,
        ConfigInfoClass info,
        int listDepth,
        out bool wasEdited,
        GUIEntryConfig config = null,
        string search = null
    )
    {
        wasEdited = false;
        CreateLabelStyle();

        if (value is Dictionary<EBotLookMode, TurnSettings> dictionary)
        {
            listDepth++;
            EditGenericStructDictionary(dictionary, out wasEdited, config, listDepth, search);
            return value;
        }

        if (value is Dictionary<ELocation, DifficultySettings> locationDict)
        {
            EditLocationDict(locationDict, settingsObject, info, listDepth, config, out wasEdited, search);
            return value;
        }

        if (value is Dictionary<ESuppressionState, SuppressionConfig> suppDict)
        {
            EditSuppressionDict(suppDict, out wasEdited);
            return value;
        }

        if (value is Dictionary<string, EPersonality> nicknamePersDict)
        {
            CreatePersonalityDict(nicknamePersDict, out wasEdited);
            return value;
        }

        if (value is Dictionary<WildSpawnType, EPersonality> bossPersDict)
        {
            CreatePersonalityDict(bossPersDict, config, out wasEdited);
            return value;
        }

        if (value is Dictionary<string, float>)
        {
            EditFloatDictionary<string>(value, info, out wasEdited);
            return value;
        }

        if (value is Dictionary<SAINSoundType, float>)
        {
            EditFloatDictionary<SAINSoundType>(value, info, out wasEdited);
            return value;
        }

        if (value is Dictionary<EWeaponClass, float>)
        {
            EditFloatDictionary<EWeaponClass>(value, info, out wasEdited);
            return value;
        }

        if (value is Dictionary<ESoundDispersionType, DispersionValues> dispDict)
        {
            EditDispersionDictionary(dispDict, settingsObject, info, out wasEdited);
            return value;
        }

        if (value is Dictionary<AILimitSetting, float> aiLimitDict)
        {
            EditAILimitDictionary(aiLimitDict, settingsObject, info, out wasEdited);
            return value;
        }

        if (value is Dictionary<EPersonality, bool> boolDict)
        {
            EditBoolDictionary<EPersonality>(boolDict, info, out wasEdited);
            return value;
        }

        if (value is List<WildSpawnType> wildList)
        {
            ModifyLists.AddOrRemove(wildList, out wasEdited);
            return value;
        }

        if (value is List<BotType> botList)
        {
            ModifyLists.AddOrRemove(botList, out wasEdited);
            return value;
        }

        if (value is List<EBrain> brainList)
        {
            ModifyLists.AddOrRemove(brainList, out wasEdited);
            return value;
        }

        return value;
    }

    private static void CreatePersonalityDict(Dictionary<string, EPersonality> persDictionary, out bool wasEdited)
    {
        CreateLabelStyle();
        BeginVertical(5f);

        wasEdited = false;

        foreach (KeyValuePair<string, EPersonality> kvp in persDictionary)
        {
            BeginHorizontal(24f);
            string outputNickname = TextArea(kvp.Key, null, Width(300f), Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
            string outputPers = TextArea(kvp.Value.ToString(), null, Width(300f), Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
            EndHorizontal(ROW_INDENT);
        }
        EndVertical(5f);
    }

    private static void CreatePersonalityDict(
        Dictionary<WildSpawnType, EPersonality> persDictionary,
        GUIEntryConfig entryConfig,
        out bool wasEdited
    )
    {
        CreateLabelStyle();
        _tempBossPersDict.Clear();
        _tempBossPersDict.AddRange(persDictionary);
        wasEdited = false;

        BeginVertical(5f);

        foreach (KeyValuePair<WildSpawnType, EPersonality> kvp in _tempBossPersDict)
        {
            BeginHorizontal(24f);
            string bossPerString = $"{EditorText.UI("Boss Personality")}: {kvp.Key}";
            if (ExpandableList(bossPerString, null, 25f, 1, entryConfig))
            {
                EPersonality newSelection = SelectPersonality(kvp.Value, entryConfig);
                if (newSelection != kvp.Value)
                {
                    persDictionary[kvp.Key] = newSelection;
                }
            }
            EndHorizontal(ROW_INDENT);
        }

        EndVertical(5f);

        _tempBossPersDict.Clear();
    }

    private static Dictionary<string, bool> openedSelections = new();
    private static Dictionary<WildSpawnType, EPersonality> _tempBossPersDict = new();

    private static EPersonality SelectPersonality(EPersonality selected, GUIEntryConfig entryConfig)
    {
        const float gridOptionHeight = 25f;
        int selectedId = 0;
        EPersonality[] allPersonalities = EnumValues.GetEnum<EPersonality>();

        // Get all possible personalities and create a string array of all options
        if (personalities_strings == null)
        {
            List<string> personalitiesstringList = new();
            for (int i = 0; i < allPersonalities.Length; i++)
            {
                personalitiesstringList.Add(allPersonalities[i].ToString());
            }
            personalities_strings = personalitiesstringList.ToArray();
        }

        // find which one we have selected
        for (int i = 0; i < personalities_strings.Length; i++)
        {
            if (personalities_strings[i] == selected.ToString())
            {
                selectedId = i;
                break;
            }
        }

        BeginVertical(5f);

        // select from string array
        EPersonality newPersonality = BotPersonalityEditor.SelectPersonality(selected, gridOptionHeight, 3);
        //int newSelection = GUILayout.SelectionGrid(selectedId, personalities_strings, 4, GetStyle(Style.selectionGrid), Width(gridWidth), Height(gridHeight));
        if (newPersonality != selected)
        {
            selected = newPersonality;
            SAIN.Editor.Sounds.PlaySound(EUISoundType.MenuCheckBox, 0.5f);
        }
        ;

        EndVertical(10f);

        return selected;
    }

    private static string[] personalities_strings;

    private static void CreateLabelStyle()
    {
        if (_labelStyle == null)
        {
            GUIStyle boxstyle = GetStyle(Style.box);
            _labelStyle = new GUIStyle(GetStyle(Style.label))
            {
                alignment = TextAnchor.MiddleLeft,
                margin = boxstyle.margin,
                padding = boxstyle.padding,
            };
        }
    }

    // zzap fork (2026-10-18, mockup 5): a setting row is name | slider (takes the room left) | number | "Reset" (only when the
    // value differs from the default). The old row gave the slider 59% of the whole window, so next to the group list the name
    // was squeezed into two clipped lines and the number and Reset fell off the right edge (user's in-game screenshot).
    private const float ROW_INDENT = 8f;
    private const float DEPTH_INDENT = 18f;
    private const float BADGE_WIDTH = 52f;

    private static float _rowNameWidth = ZzapUI.NAME_WIDTH;

    public static float RowHeight
    {
        get { return Mathf.Max(ZzapUI.ROW_HEIGHT, PresetHandler.EditorDefaults.ConfigEntryHeight); }
    }

    private static void StartConfigEntry(float listDepth, GUIEntryConfig entryConfig, ConfigInfoClass info)
    {
        ZzapUI.EnsureStyles();
        float indent = ROW_INDENT + listDepth * DEPTH_INDENT;
        BeginHorizontal(indent);
        _rowNameWidth = Mathf.Max(160f, ZzapUI.NAME_WIDTH - listDepth * DEPTH_INDENT);
        if (info != null && (info.AdvancedOption || info.DeveloperOption))
        {
            GUILayout.Label(
                new GUIContent(EditorText.UI(info.AdvancedOption ? "Advanced" : "Developer"), EditorText.UI("Shown because 'Advanced Settings' is on.")),
                ZzapUI.Badge,
                Width(BADGE_WIDTH - 8f),
                Height(RowHeight - 12f)
            );
            _rowNameWidth -= BADGE_WIDTH;
        }
    }

    private static void EndConfigEntry()
    {
        EndHorizontal(ROW_INDENT);
        ZzapUI.Separator();
    }

    /// <summary>The name column of a row: fixed width so the sliders line up, wraps instead of clipping.</summary>
    private static void RowLabel(GUIContent content)
    {
        ZzapUI.EnsureStyles();
        GUILayout.Label(content, ZzapUI.Name, Width(_rowNameWidth), GUILayout.MinHeight(RowHeight));
    }

    private static bool SameValue(object a, object b)
    {
        if (a is float fa && b is float fb)
        {
            return Mathf.Abs(fa - fb) < 0.0001f;
        }
        return Equals(a, b);
    }

    public static object EditFloatBoolInt(
        ref object value,
        object settingsObject,
        ConfigInfoClass info,
        GUIEntryConfig entryConfig,
        int listDepth,
        out bool wasEdited,
        bool showLabel = true,
        bool beginHoriz = true,
        bool showDefaultReset = true
    )
    {
        if (value == null)
        {
            wasEdited = false;
            return null;
        }

        if (beginHoriz)
        {
            StartConfigEntry(listDepth, entryConfig, info);
        }

        float height = RowHeight;
        bool useSimpleLayout = info.SimpleValueEdit || !PresetHandler.EditorDefaults.SliderToggle;

        if (showLabel)
        {
            RowLabel(new GUIContent(info.Name, info.Description));
        }

        object originalValue = value;
        var defaultValue = info.GetDefault(settingsObject);
        bool atDefault = defaultValue == null || SameValue(value, defaultValue);

        if (value is EPersonality personality)
        {
            value = EditPersonalityOverride(personality, height);
        }
        else if (info.ValueType == typeof(bool))
        {
            value = ZzapUI.Switch((bool)value, height);
            GUILayout.FlexibleSpace();
        }
        else
        {
            if (!useSimpleLayout && info.ValueType == typeof(float))
            {
                value = BuilderClass.CreateSlider((float)value, info.Min, info.Max, info.Rounding, Height(height), GUILayout.MinWidth(160f), GUILayout.ExpandWidth(true));
            }
            else
            {
                GUILayout.FlexibleSpace();
            }
            string result = value is float flValue ? flValue.Round(info.Rounding).ToString() : value.ToString();
            string dirtyString = TextField(result, null, Width(ZzapUI.VALUE_WIDTH), Height(height - 4f));
            if (dirtyString != result)
            {
                value = BuilderClass.CleanString(dirtyString, value);
            }
            if (value is int || value is float)
            {
                value = info.Clamp(value);
            }
        }

        // zzap (2026-10-23): the bot type page resets to the zzap reference with its own button, not to SAIN's class default.
        if (showDefaultReset && !atDefault)
        {
            string tip = string.Format(EditorText.UI("Back to the default ({0})"), defaultValue is float df ? df.Round(info.Rounding).ToString() : defaultValue.ToString());
            if (Button(new GUIContent(EditorText.UI("Reset"), tip), ZzapUI.Button, EUISoundType.ButtonClick, Width(ZzapUI.RESET_WIDTH), Height(height - 4f)))
            {
                value = defaultValue;
                ConfigEditingTracker.Remove(info);
            }
        }
        else if (showDefaultReset)
        {
            Space(ZzapUI.RESET_WIDTH + 8f);
        }

        if (beginHoriz)
        {
            EndConfigEntry();
        }

        wasEdited = originalValue.ToString() != value.ToString();
        return value;
    }

    private static readonly EPersonality[] _personalityOptions = EnumValues.GetEnum<EPersonality>();
    private static string[] _personalityOptionLabels;
    private static bool _personalityOptionLabelsKorean;
    private static GUIStyle _personalityGridStyle;
    private static int _personalityGridTheme;

    private static EPersonality EditPersonalityOverride(EPersonality current, float height)
    {
        if (_personalityGridTheme != ZzapUI.ThemeVersion)
        {
            _personalityGridTheme = ZzapUI.ThemeVersion;
            _personalityGridStyle = null;
        }
        _personalityGridStyle ??= new GUIStyle(ZzapUI.Button)
        {
            onNormal = ZzapUI.Pill.normal,
            onHover = ZzapUI.Pill.hover,
            onActive = ZzapUI.Pill.active,
            onFocused = ZzapUI.Pill.focused,
        };
        if (_personalityOptionLabels == null || _personalityOptionLabelsKorean != EditorText.Korean)
        {
            _personalityOptionLabelsKorean = EditorText.Korean;
            _personalityOptionLabels = new string[_personalityOptions.Length];
            for (int i = 0; i < _personalityOptions.Length; i++)
            {
                _personalityOptionLabels[i] = _personalityOptions[i] == EPersonality.None
                    ? EditorText.Setting("Unassigned")
                    : EditorText.Value(_personalityOptions[i]);
            }
        }
        int selected = Array.IndexOf(_personalityOptions, current);
        int next = GUILayout.SelectionGrid(
            selected,
            _personalityOptionLabels,
            3,
            _personalityGridStyle,
            Height(height * ((_personalityOptions.Length + 2) / 3)),
            GUILayout.ExpandWidth(true)
        );
        if (next >= 0 && next != selected)
        {
            SAIN.Editor.Sounds.PlaySound(EUISoundType.MenuCheckBox, 0.5f);
            return _personalityOptions[next];
        }
        return current;
    }

    public static void EditAllStealthValues(GearStealthValuesClass stealthClass)
    {
        BeginVertical(5f);

        var possibleTypes = EnumValues.GetEnum<EEquipmentType>();
        int count = possibleTypes.Length;
        var values = stealthClass.ItemStealthValues;
        var defaults = stealthClass.Defaults;

        for (int i = 0; i < count; i++)
        {
            var type = possibleTypes[i];
            if (values.TryGetValue(type, out var list))
            {
                if (!ExpandableList(EditorText.Value(type), string.Empty, _defaultEntryConfig.EntryHeight + 5, 0, _defaultEntryConfig))
                {
                    continue;
                }
                EditStealthValueList(list, defaults);
            }
        }

        EndVertical(5f);
    }

    /// <summary>zzap fork (2026-10-18): the stealth rows of one equipment type (the tab picks the type from a list now).</summary>
    public static void EditStealthType(GearStealthValuesClass stealthClass, EEquipmentType type)
    {
        if (stealthClass.ItemStealthValues.TryGetValue(type, out var list))
        {
            EditStealthValueList(list, stealthClass.Defaults);
        }
    }

    private static void EditStealthValueList(List<ItemStealthValue> list, List<ItemStealthValue> defaults)
    {
        if (list.Count == 0)
        {
            return;
        }

        BeginVertical(10f);
        for (int i = 0; i < list.Count; i++)
        {
            ItemStealthValue value = list[i];
            ItemStealthValue defaultValue = GetDefault(value, defaults);
            EditStealthValue(value, defaultValue);
        }
        EndVertical(10f);
    }

    private static ItemStealthValue GetDefault(ItemStealthValue value, List<ItemStealthValue> defaults)
    {
        if (!defaults.Contains(value))
        {
            return null;
        }

        foreach (ItemStealthValue value2 in defaults)
        {
            if (value2.Name == value.Name)
            {
                return value2;
            }
        }
        return null;
    }

    private static void EditStealthValue(ItemStealthValue stealthValue, ItemStealthValue defaultValue)
    {
        BeginHorizontal(24f);
        string name = stealthValue.Name;
        string description = string.Format(EditorText.UI("The Stealth Value for {0}"), name);
        float fvalue = stealthValue.StealthValue;
        float min = 0.1f;
        float max = 2;

        fvalue = Slider(name, description, fvalue, min, max, 1000f);
        if (defaultValue != null && ResetButton())
        {
            fvalue = defaultValue.StealthValue;
        }

        if (fvalue != stealthValue.StealthValue)
        {
            stealthValue.StealthValue = fvalue;
            ConfigEditingTracker.Add(name, fvalue);
        }
        EndConfigEntry();
    }

    private static bool ExpandableList(ConfigInfoClass info, float height, int listDepth, GUIEntryConfig config)
    {
        return ExpandableList(info.Name, info.Description, height, listDepth, config);
    }

    private static bool ExpandableList(string name, string description, float height, int listDepth, GUIEntryConfig config)
    {
        BeginHorizontal(ROW_INDENT + listDepth * DEPTH_INDENT);

        if (!_listOpen.ContainsKey(name))
        {
            _listOpen.Add(name, false);
        }
        bool isOpen = _listOpen[name];
        isOpen = BuilderClass.ExpandableMenu(name, isOpen, description, height);
        _listOpen[name] = isOpen;

        EndHorizontal(ROW_INDENT);
        return isOpen;
    }

    public static void EditBoolDictionary<T>(object dictValue, ConfigInfoClass info, out bool edited)
        where T : Enum
    {
        edited = false;

        BeginVertical(5f);

        var defaultDictionary = info.DefaultDictionary as Dictionary<T, bool>;
        var dictionary = dictValue as Dictionary<T, bool>;
        List<T> list = dictionary.Keys.ToList();

        CreateLabelStyle();

        for (int i = 0; i < list.Count; i++)
        {
            BeginHorizontal(24f);

            var item = list[i];
            var name = item.ToString();
            _rowNameWidth = ZzapUI.NAME_WIDTH;
            RowLabel(new GUIContent(EditorText.Value(item)));
            bool switchedOn = ZzapUI.Switch(dictionary[item], RowHeight);
            FlexibleSpace();
            if (switchedOn)
            {
                // Option was selected, set all other values to false, other than the 1 selected
                for (int j = 0; j < list.Count; j++)
                {
                    var item2 = list[j];
                    bool selected = item2.ToString() == name;

                    // Set all other options to false
                    if (!selected && dictionary[item2] != false)
                    {
                        dictionary[item2] = false;
                        edited = true;
                    }

                    // Set the selected option to true
                    if (selected && dictionary[item2] != true)
                    {
                        dictionary[item2] = true;
                        edited = true;
                    }
                }
            }
            // Option was set to true, but is now set to false
            else if (dictionary[item] != false)
            {
                // Option deselected
                dictionary[item] = false;
                edited = true;
            }
            EndHorizontal(ROW_INDENT);
        }

        list.Clear();
        EndVertical(5f);
    }

    public static void EditDispersionDictionary(
        Dictionary<ESoundDispersionType, DispersionValues> dictionary,
        object settingsObject,
        ConfigInfoClass info,
        out bool wasEdited
    )
    {
        BeginVertical(5f);

        var defaultDictionary = info.GetDefault(settingsObject) as Dictionary<ESoundDispersionType, DispersionValues>;
        ESoundDispersionType[] array = EnumValues.GetEnum<ESoundDispersionType>();
        wasEdited = false;

        for (int i = 0; i < array.Length; i++)
        {
            var soundType = array[i];
            if (!dictionary.TryGetValue(soundType, out DispersionValues values))
            {
                continue;
            }
            EditDispStruct(values, soundType, defaultDictionary, out bool newEdit);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        EndVertical(5f);
    }

    private static void EditLocationDict(
        Dictionary<ELocation, DifficultySettings> dictionary,
        object settingsObject,
        ConfigInfoClass info,
        int listDepth,
        GUIEntryConfig config,
        out bool wasEdited,
        string search = null
    )
    {
        BeginVertical(5f);

        var defaultDictionary = info.GetDefault(settingsObject) as Dictionary<ELocation, DifficultySettings>;
        ELocation[] array = EnumValues.GetEnum<ELocation>();
        wasEdited = false;

        for (int i = 0; i < array.Length; i++)
        {
            var location = array[i];
            if (!dictionary.TryGetValue(location, out DifficultySettings originalValue))
            {
                continue;
            }
            string name = EditorText.Value(location);

            if (!ExpandableList(name, string.Empty, PresetHandler.EditorDefaults.ConfigEntryHeight + 3, listDepth, config))
            {
                continue;
            }

            BeginHorizontal(ROW_INDENT + listDepth * DEPTH_INDENT);
            Label(name, Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
            EndHorizontal(ROW_INDENT);

            int subListDepth = listDepth + 1;
            EditAllValuesInObj(originalValue, out bool newEdit, search, config, subListDepth);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        EndVertical(5f);
    }

    public static void EditAILimitDictionary(
        Dictionary<AILimitSetting, float> dictionary,
        object settingsObject,
        ConfigInfoClass info,
        out bool wasEdited
    )
    {
        BeginVertical(5f);

        var defaultDictionary = info.GetDefault(settingsObject) as Dictionary<AILimitSetting, float>;
        AILimitSetting[] array = EnumValues.GetEnum<AILimitSetting>();
        wasEdited = false;

        for (int i = 0; i < array.Length; i++)
        {
            var limitSetting = array[i];
            if (!dictionary.TryGetValue(limitSetting, out float originalValue))
            {
                continue;
            }
            BeginHorizontal(24f);

            string name = EditorText.Value(limitSetting);
            string description = "";
            float min = 5f;
            float max = 800f;

            float newValue = Slider(name, description, originalValue, min, max, 10f);
            if (ResetButton())
            {
                newValue = defaultDictionary[limitSetting];
                dictionary[limitSetting] = newValue;
                //ConfigEditingTracker.Remove(attributes);
            }

            if (dictionary[limitSetting] != newValue)
            {
                dictionary[limitSetting] = newValue;
                wasEdited = true;
            }
            EndHorizontal(ROW_INDENT);
        }
        EndVertical(5f);
    }

    private static void EditDispStruct(
        DispersionValues values,
        ESoundDispersionType soundType,
        Dictionary<ESoundDispersionType, DispersionValues> defaultDictionary,
        out bool wasEdited
    )
    {
        wasEdited = false;

        BeginVertical(2f);
        BeginHorizontal(24f);

        Label(EditorText.Value(soundType), ZzapUI.Section, Height(RowHeight));

        EndHorizontal(ROW_INDENT);
        BeginHorizontal(24f);

        string name = EditorText.UI(nameof(values.DistanceModifier));
        string description = EditorText.UI("How much to randomize the distance that a bot thinks a sound originated from.");
        float fvalue = values.DistanceModifier;
        float min = 0f;
        float max = 20f;

        fvalue = Slider(name, description, fvalue, min, max, 100f);
        if (ResetButton())
        {
            fvalue = defaultDictionary[soundType].DistanceModifier;
        }

        if (fvalue != values.DistanceModifier)
        {
            values.DistanceModifier = fvalue;
            wasEdited = true;
        }

        EndHorizontal(ROW_INDENT);
        BeginHorizontal(24f);

        name = EditorText.UI(nameof(values.MinAngle));
        description = "";
        fvalue = values.MinAngle;
        min = 0f;
        max = 180;

        fvalue = Slider(name, description, fvalue, min, max, 100f);
        if (ResetButton())
        {
            fvalue = defaultDictionary[soundType].MinAngle;
        }

        if (fvalue != values.MinAngle)
        {
            values.MinAngle = fvalue;
            wasEdited = true;
        }

        EndHorizontal(ROW_INDENT);
        BeginHorizontal(24f);

        name = EditorText.UI(nameof(values.MaxAngle));
        description = "";
        fvalue = values.MaxAngle;
        min = 0f;
        max = 180;

        fvalue = Slider(name, description, fvalue, min, max, 100f);
        if (ResetButton())
        {
            fvalue = defaultDictionary[soundType].MaxAngle;
        }

        if (fvalue != values.MaxAngle)
        {
            values.MaxAngle = fvalue;
            wasEdited = true;
        }

        EndHorizontal(ROW_INDENT);
        BeginHorizontal(24f);

        name = EditorText.UI(nameof(values.VerticalModifier));
        description = "";
        fvalue = values.VerticalModifier;
        min = 0f;
        max = 0.5f;

        fvalue = Slider(name, description, fvalue, min, max, 100f);
        if (ResetButton())
        {
            fvalue = defaultDictionary[soundType].VerticalModifier;
        }

        if (fvalue != values.VerticalModifier)
        {
            values.VerticalModifier = fvalue;
            wasEdited = true;
        }

        EndHorizontal(ROW_INDENT);

        EndVertical(2f);
    }

    private static bool ResetButton()
    {
        return Button(new GUIContent(EditorText.UI("Reset"), EditorText.UI("Reset To Default Value")), ZzapUI.Button, EUISoundType.ButtonClick, Width(ZzapUI.RESET_WIDTH), Height(RowHeight - 4f));
    }

    private static float Slider(string name, string description, float value, float min, float max, float rounding)
    {
        _rowNameWidth = ZzapUI.NAME_WIDTH;
        RowLabel(new GUIContent(name, description));
        value = BuilderClass.CreateSlider(value, min, max, rounding, Height(RowHeight), GUILayout.MinWidth(160f), GUILayout.ExpandWidth(true)).Round(100f);
        Label(value.Round(rounding).ToString(), ZzapUI.Value, Width(ZzapUI.VALUE_WIDTH), Height(RowHeight));
        return value;
    }

    public static void EditFloatDictionary<T>(object dictValue, ConfigInfoClass info, out bool wasEdited)
    {
        BeginVertical(5f);

        float min = info.Min;
        float max = info.Max;
        float rounding = info.Rounding;

        var defaultDictionary = info.DefaultDictionary as Dictionary<T, float>;
        var dictionary = dictValue as Dictionary<T, float>;

        List<T> list = new();
        foreach (var entry in dictionary)
        {
            if (entry.Key.ToString() == "Default")
            {
                continue;
            }
            list.Add(entry.Key);
        }

        CreateLabelStyle();

        wasEdited = false;
        for (int i = 0; i < list.Count; i++)
        {
            BeginHorizontal(24f);

            var item = list[i];
            float originalValue = dictionary[item];
            float floatValue = originalValue;

            floatValue = Slider(EditorText.Value(item), string.Empty, floatValue, min, max, rounding);

            if (ResetButton())
            {
                floatValue = defaultDictionary[item];
            }

            if (floatValue != originalValue)
            {
                wasEdited = true;
                dictionary[item] = floatValue;
            }
            EndHorizontal(ROW_INDENT);
        }
        list.Clear();
        EndVertical(5f);
    }

    public static void EditAllValuesInObj(
        object obj,
        out bool wasEdited,
        string search = null,
        GUIEntryConfig entryConfig = null,
        int listDepth = 0
    )
    {
        ConfigParams configParams = new()
        {
            SettingsObject = obj,
            Search = search,
            EntryConfig = entryConfig,
            ListDepth = listDepth,
        };
        EditAllValuesInObj(configParams, out wasEdited);
    }

    public static void EditAllValuesInObj(ConfigParams configParams, out bool wasEdited)
    {
        float indent = GetIndentValue(configParams.EntryConfig);
        BeginVertical(0f);
        if (!configParams.Name.IsNullOrEmpty())
        {
            Box(new GUIContent(configParams.Name), _labelStyle, Height(PresetHandler.EditorDefaults.ConfigEntryHeight));
        }
        List<ConfigInfoClass> attributeInfos = [];
        GetAllAttributeInfos(configParams.SettingsObject, attributeInfos, configParams.Search);
        DisplayOptionsByCategory(configParams, attributeInfos, out wasEdited);
        attributeInfos.Clear();
        EndVertical(0f);
    }

    private static float GetIndentValue(GUIEntryConfig entryConfig)
    {
        const float defaultIndent = 5f;
        float indent;
        if (entryConfig != null)
        {
            indent = entryConfig.SubList_Indent_Vertical;
        }
        else
        {
            indent = defaultIndent;
        }
        return indent;
    }

    private static void DisplayCategory(
        ConfigParams configParams,
        List<ConfigInfoClass> attributeInfos,
        string category,
        out bool wasEdited
    )
    {
        wasEdited = false;
        bool categoryDrawn = false;

        int count = 0;

        // Display Non-Advanced Settings first, thats why there are 3 loops here. Probably a better way to do this.
        foreach (ConfigInfoClass attributes in attributeInfos)
        {
            if (attributes.AdvancedOption || attributes.DeveloperOption)
            {
                continue;
            }
            if (attributes.DoNotShowGUI)
            {
                continue;
            }
            if (attributes.Category != category)
            {
                continue;
            }
            if (!categoryDrawn)
            {
                categoryDrawn = true;
                DrawCategory(configParams, attributes, category);
            }
            DisplayConfigGUI(attributes, configParams, count++, out bool newEdit);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        foreach (ConfigInfoClass attributes in attributeInfos)
        {
            if (attributes.AdvancedOption == false)
            {
                continue;
            }
            if (attributes.DoNotShowGUI)
            {
                continue;
            }
            if (attributes.Category != category)
            {
                continue;
            }
            if (!categoryDrawn)
            {
                categoryDrawn = true;
                DrawCategory(configParams, attributes, category);
            }
            DisplayConfigGUI(attributes, configParams, count++, out bool newEdit);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        foreach (ConfigInfoClass attributes in attributeInfos)
        {
            if (attributes.DeveloperOption == false)
            {
                continue;
            }
            if (attributes.DoNotShowGUI)
            {
                continue;
            }
            if (attributes.Category != category)
            {
                continue;
            }
            if (!categoryDrawn)
            {
                categoryDrawn = true;
                DrawCategory(configParams, attributes, category);
            }
            DisplayConfigGUI(attributes, configParams, count++, out bool newEdit);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        if (count > 0)
        {
            Space(10f);
        }
    }

    // zzap fork (2026-10-18, mockup 5): a small yellow heading ("Start chances") instead of a grey "Category: X" box.
    private static void DrawCategory(ConfigParams configParams, ConfigInfoClass configInfo, string category)
    {
        if (category == "None")
        {
            return;
        }
        ZzapUI.EnsureStyles();
        Space(6f);
        BeginHorizontal(ROW_INDENT + configParams.ListDepth * DEPTH_INDENT);
        Label(EditorText.Setting(category), ZzapUI.Section, Height(22f));
        FlexibleSpace();
        EndHorizontal();
    }

    private static void DisplayOptionsByCategory(ConfigParams configParams, List<ConfigInfoClass> configInfos, out bool wasEdited)
    {
        wasEdited = false;
        List<string> categoriesList = new();
        GetCategories(configInfos, categoriesList);
        for (int i = 0; i < categoriesList.Count; i++)
        {
            DisplayCategory(configParams, configInfos, categoriesList[i], out bool newEdit);
            if (newEdit)
            {
                wasEdited = true;
            }
        }
        categoriesList.Clear();
    }

    private static void GetCategories(List<ConfigInfoClass> configInfos, List<string> outputList)
    {
        outputList.Clear();
        // Get all categories that exist on this settings page, populate list with unique ones.
        for (int i = 0; i < configInfos.Count; i++)
        {
            ConfigInfoClass configInfo = configInfos[i];
            string category = configInfo.Category;
            if (category.IsNullOrEmpty() || outputList.Contains(category))
            {
                continue;
            }
            outputList.Add(category);
        }
    }

    public struct ConfigParams
    {
        public object SettingsObject;
        public string Search;
        public GUIEntryConfig EntryConfig;
        public int ListDepth;
        public string Name;
    }

    private static void DisplayConfigGUI(ConfigInfoClass configInfo, ConfigParams configParams, int count, out bool edited)
    {
        object oldValue = GetConfigValue(configInfo, configParams.SettingsObject);
        object newValue = EditValue(
            ref oldValue,
            configParams.SettingsObject,
            configInfo,
            out bool newEdit,
            configParams.ListDepth,
            configParams.EntryConfig,
            configParams.Search
        );
        if (newEdit)
        {
            SetConfigValue(newValue, configInfo.MemberInfo, configParams.SettingsObject);
            edited = true;
            return;
        }
        edited = false;
    }

    private static object GetConfigValue(ConfigInfoClass configInfo, object obj)
    {
        MemberInfo memberInfo = configInfo.MemberInfo;
        switch (memberInfo.MemberType)
        {
            case MemberTypes.Field:
                return (memberInfo as FieldInfo).GetValue(obj);

            case MemberTypes.Property:
                return (memberInfo as PropertyInfo).GetValue(obj);

            default:
                return null;
        }
    }

    private static void SetConfigValue(object value, MemberInfo memberInfo, object obj)
    {
        switch (memberInfo.MemberType)
        {
            case MemberTypes.Field:
                (memberInfo as FieldInfo).SetValue(obj, value);
                return;

            case MemberTypes.Property:
                (memberInfo as PropertyInfo).SetValue(obj, value);
                return;

            default:
                return;
        }
    }

    private static void GetAllAttributeInfos(object obj, List<ConfigInfoClass> outputList, string search)
    {
        outputList.Clear();
        FieldInfo[] fieldInfos = obj.GetType().GetFields();
        foreach (FieldInfo field in fieldInfos)
        {
            ConfigInfoClass configInfo = GetAttributeInfo(field);
            if (SkipForSearch(configInfo, search))
            {
                continue;
            }
            outputList.Add(configInfo);
        }
    }

    public static void EditAllValuesInObj(Category category, object categoryObject, out bool wasEdited, string search = null)
    {
        EditAllValuesInObj(categoryObject, out wasEdited, search);
        //BeginVertical(5);
        //wasEdited = false;
        //foreach (var fieldAtt in category.FieldAttributesList) {
        //    if (SkipForSearch(fieldAtt, search) || fieldAtt.Advanced) {
        //        continue;
        //    }
        //    object value = fieldAtt.GetValue(categoryObject);
        //    object newValue = EditValue(ref value, categoryObject, fieldAtt, out bool newEdit, 0, null, search);
        //    if (newEdit) {
        //        fieldAtt.SetValue(categoryObject, newValue);
        //        wasEdited = true;
        //    }
        //}
        //
        //foreach (var fieldAtt in category.FieldAttributesList) {
        //    if (SkipForSearch(fieldAtt, search) || !fieldAtt.Advanced) {
        //        continue;
        //    }
        //    object value = fieldAtt.GetValue(categoryObject);
        //    object newValue = EditValue(ref value, categoryObject, fieldAtt, out bool newEdit, 0, null, search);
        //    if (newEdit) {
        //        fieldAtt.SetValue(categoryObject, newValue);
        //        wasEdited = true;
        //    }
        //}
        //
        //EndVertical(5);
    }

    public static bool SkipForSearch(ConfigInfoClass attributes, string searchQuerry)
    {
        return !string.IsNullOrEmpty(searchQuerry)
            && (
                attributes.Name?.ToLower().Contains(searchQuerry) == false
                && attributes.Description?.ToLower().Contains(searchQuerry) == false
                && attributes.Category?.ToLower().Contains(searchQuerry) == false
                && EditorText.Setting(attributes.Category)?.ToLower().Contains(searchQuerry) == false
                && attributes.EnglishName?.ToLower().Contains(searchQuerry) == false
                && attributes.EnglishDescription?.ToLower().Contains(searchQuerry) == false
            );
    }

    private static readonly Dictionary<string, bool> _listOpen = new();
    private static readonly List<string> _failedAdds = new();
    private static readonly GUIEntryConfig _defaultEntryConfig = new();
    private static GUIStyle _labelStyle;
    private static readonly Dictionary<string, ConfigInfoClass> _attributeClasses = new();
}
