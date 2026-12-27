using System.Collections.Generic;
using EFT.UI;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Preset;
using UnityEngine;

namespace SAIN.Editor;

/// <summary>
/// zzap fork (2026-10-18): the look of mockup 5 for the whole F6 editor - one palette, one set of styles and the few widgets
/// IMGUI lacks (an on/off switch, a visible slider, list rows, a search box). User after the first in-game test: "text is cut,
/// sliders are invisible, and only Quick settings looks like the mockup". Every tab draws through this.
/// Textures are made with HideAndDontSave so EFT's unused-asset cleanup between scenes cannot take them away.
/// </summary>
public static class ZzapUI
{
    // Neutral greys: the same for every colour theme and the same as the web pages (UiThemes.cs).
    public static readonly Color Bg = Hex(UiTheme.Background);
    public static readonly Color Panel = Hex(UiTheme.Surface);
    public static readonly Color PanelHover = Hex(UiTheme.Raised);
    public static readonly Color Field = Hex(UiTheme.Field);
    public static readonly Color Line = Hex(UiTheme.Line);
    public static readonly Color Control = Hex(UiTheme.Raised);
    public static readonly Color ControlHover = Hex(UiTheme.Border);
    public static readonly Color Text = Hex(UiTheme.Text);
    public static readonly Color Muted = Hex(UiTheme.Muted);
    public static readonly Color Dim = Hex(UiTheme.Dim);
    public static readonly Color Track = Hex(UiTheme.Border);
    public static readonly Color Good = Hex(UiTheme.Good);

    // The chosen colour theme.
    public static Color Accent { get; private set; }
    public static Color AccentLight { get; private set; }
    public static Color AccentTint { get; private set; }
    public static Color AccentPanel { get; private set; }
    public static Color Harder { get; private set; }
    public static Color Easier { get; private set; }

    /// <summary>The same colours for rich text: put the tag in front and "&lt;/color&gt;" behind.</summary>
    public static string AccentHex { get; private set; }
    public static string AccentTag { get; private set; }
    public static string HarderHex { get; private set; }
    public static string EasierHex { get; private set; }
    public const string DimHex = "#989ba2";
    public const string MutedHex = "#b3b5ba";

    /// <summary>Goes up when the theme changes; whoever keeps a style or a text with a colour in it rebuilds on a new number.</summary>
    public static int ThemeVersion { get; private set; }

    private static UiTheme _theme;
    private static Texture2D _accentBar;

    static ZzapUI() => UseTheme(UiTheme.All[0]);

    /// <summary>Follows the saved theme. Returns true when it changed. Call it only where styles may change (Layout).</summary>
    public static bool SyncTheme(string id)
    {
        UiTheme theme = UiTheme.Find(id);
        if (ReferenceEquals(theme, _theme))
        {
            return false;
        }
        UseTheme(theme);
        return true;
    }

    private static void UseTheme(UiTheme theme)
    {
        _theme = theme;
        Accent = Hex(theme.Accent);
        AccentLight = Hex(theme.AccentLight);
        AccentTint = Mix(Accent, Panel, 0.2f);
        AccentPanel = Mix(Accent, Panel, 0.08f);
        Harder = Hex(theme.Harder);
        Easier = Hex(theme.Easier);
        AccentHex = UiTheme.Hex(theme.Accent);
        AccentTag = "<color=" + AccentHex + ">";
        HarderHex = UiTheme.Hex(theme.Harder);
        EasierHex = UiTheme.Hex(theme.Easier);
        _ready = false;
        ThemeVersion++;
    }

    private static Color Mix(Color color, Color over, float amount) => Color.Lerp(over, color, amount);

    // The filled part of a slider: the accent getting slightly lighter to the right.
    private static void AccentBar(Rect rect)
    {
        if (_accentBar == null)
        {
            _accentBar = new Texture2D(16, 1, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _accentBarVersion = -1;
        }
        if (_accentBarVersion != ThemeVersion)
        {
            _accentBarVersion = ThemeVersion;
            for (int x = 0; x < 16; x++) _accentBar.SetPixel(x, 0, Color.Lerp(Accent, AccentLight, x / 15f));
            _accentBar.Apply();
        }
        GUI.DrawTexture(rect, _accentBar, ScaleMode.StretchToFill, true, 0, Color.white, 0, 0);
    }

    private static int _accentBarVersion;

    /// <summary>One dot per colour theme, like the web pages. Returns the id that was clicked, or null.</summary>
    public static string ThemeDots(Rect area)
    {
        string clicked = null;
        float cell = area.width / UiTheme.All.Length;
        for (int i = 0; i < UiTheme.All.Length; i++)
        {
            UiTheme theme = UiTheme.All[i];
            var rect = new Rect(area.x + cell * i, area.y, cell, area.height);
            if (GUI.Button(rect, new GUIContent(string.Empty, EditorText.Korean ? "화면 색: " + theme.Korean : "Colour: " + theme.English), GUIStyle.none)) clicked = theme.Id;
            if (Event.current.type != EventType.Repaint) continue;
            if (ReferenceEquals(theme, _theme))
            {
                Disc(new Rect(rect.center.x - 12f, rect.center.y - 12f, 24f, 24f), Text);
                Disc(new Rect(rect.center.x - 10f, rect.center.y - 10f, 20f, 20f), Panel);
            }
            Disc(new Rect(rect.center.x - 7f, rect.center.y - 7f, 14f, 14f), Hex(theme.Accent));
        }
        return clicked;
    }

    public const float ROW_HEIGHT = 30f;
    public const float PANEL_HEIGHT = 900f;
    public const float SIDE_WIDTH = 320f;
    public const float NAME_WIDTH = 380f;
    public const float VALUE_WIDTH = 80f;
    public const float RESET_WIDTH = 72f;

    public static GUIStyle Title;
    public static GUIStyle Name;
    /// <summary>Name on one line: knob and step titles squeezed into wrapped stacks with the wrapping Name (in game, 2026-11-03).</summary>
    public static GUIStyle NameLine;
    public static GUIStyle SmallLine, QuietLeft;
    public static GUIStyle Small;
    public static GUIStyle Section;
    public static GUIStyle Value;
    public static GUIStyle Panel1;
    public static GUIStyle PanelAccent;
    public static GUIStyle ListText;
    public static GUIStyle ListTextSelected;
    public static GUIStyle Count;
    private static GUIStyle _listWrap;
    private static GUIStyle _listWrapSelected;
    private static GUIStyle _listDetail;
    public static GUIStyle FieldStyle;
    public static GUIStyle Placeholder;
    public static GUIStyle Button;
    public static GUIStyle ButtonPrimary;
    public static GUIStyle Pill;
    public static GUIStyle Badge;
    public static GUIStyle TabText;
    public static GUIStyle TabTextSelected;
    public static GUIStyle SwitchText;
    public static GUIStyle SwitchTextOn;
    public static GUIStyle Header;
    public static GUIStyle Frame, Notice, DarkFrame, Quiet, Level, LevelOn, Tag, NewTag, Modal, SelectedRow, NoticeText, Cell, CellOn, Link, Topic, TopicOn;

    private static readonly Dictionary<Color, Texture2D> _textures = new();
    private static readonly Dictionary<(Color, Color), Texture2D> _borders = new();
    private static Texture2D _circle;
    private static bool _ready;

    private static Color Hex(int rgb)
    {
        return new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
    }

    public static Texture2D Tex(Color color)
    {
        if (_textures.TryGetValue(color, out var texture) && texture != null)
        {
            return texture;
        }
        texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixel(0, 0, color);
        texture.Apply();
        _textures[color] = texture;
        return texture;
    }

    // A white anti-aliased disc, tinted when drawn (slider thumb, switch knob and the switch's round ends).
    private static Texture2D Circle
    {
        get
        {
            if (_circle != null)
            {
                return _circle;
            }
            const int size = 32;
            _circle = new Texture2D(size, size, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
            float radius = size / 2f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - radius;
                    float dy = y + 0.5f - radius;
                    float alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            _circle.SetPixels(pixels);
            _circle.Apply();
            return _circle;
        }
    }

    public static void Fill(Rect rect, Color color)
    {
        GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, 0);
    }

    public static void Disc(Rect rect, Color color)
    {
        GUI.DrawTexture(rect, Circle, ScaleMode.StretchToFill, true, 0, color, 0, 0);
    }

    /// <summary>
    /// The ○ / ● / ◐ selection button, drawn as shapes: EFT's font has no such glyphs (in game, 2026-11-03, ● came out as a
    /// tiny dot and ○ as a small "ɔ"). state 0 = empty ring, 1 = filled, 2 = left half filled (part of a faction).
    /// </summary>
    public static bool SelectMark(int state, string tooltip, float width, float height, bool tinted = false)
    {
        bool clicked = GUILayout.Button(new GUIContent(string.Empty, tooltip), tinted ? SelectedRow : Quiet, GUILayout.Width(width), GUILayout.Height(height));
        if (Event.current.type != EventType.Repaint)
        {
            return clicked;
        }
        Rect button = GUILayoutUtility.GetLastRect();
        const float size = 19f;
        var mark = new Rect(button.center.x - size / 2f, button.center.y - size / 2f, size, size);
        Color color = GUI.enabled ? (state == 0 ? Muted : Accent) : Track;
        Color inside = tinted ? AccentTint : Panel;
        Disc(mark, color);
        if (state != 1)
        {
            Disc(new Rect(mark.x + 2f, mark.y + 2f, size - 4f, size - 4f), inside);
        }
        if (state == 2)
        {
            GUI.BeginGroup(new Rect(mark.x, mark.y, size / 2f, size));
            Disc(new Rect(0f, 0f, size, size), color);
            GUI.EndGroup();
        }
        return clicked;
    }

    // Round-ended bar: two discs and the rectangle between them.
    public static void PillRect(Rect rect, Color color)
    {
        float h = rect.height;
        Disc(new Rect(rect.x, rect.y, h, h), color);
        Disc(new Rect(rect.xMax - h, rect.y, h, h), color);
        Fill(new Rect(rect.x + h / 2f, rect.y, Mathf.Max(0f, rect.width - h), h), color);
    }

    public static void EnsureStyles()
    {
        if (_ready && Panel1?.normal.background != null)
        {
            return;
        }
        _ready = true;

        Title = Label(15, Color.white, FontStyle.Bold);
        Name = Label(14, Text);
        Name.wordWrap = true;
        NameLine = new GUIStyle(Name) { wordWrap = false };
        Small = Label(12, Muted);
        Small.wordWrap = true;
        Small.alignment = TextAnchor.UpperLeft;
        Small.clipping = TextClipping.Overflow; // the measured height can be a pixel short on a scaled screen
        Section = Label(12, Accent, FontStyle.Bold);
        Value = Label(15, Color.white, FontStyle.Bold);
        Value.alignment = TextAnchor.MiddleRight;
        ListText = Label(14, Text);
        ListText.clipping = TextClipping.Clip;
        ListTextSelected = Label(14, Accent, FontStyle.Bold);
        ListTextSelected.clipping = TextClipping.Clip;
        Count = Label(12, Dim);
        Count.alignment = TextAnchor.MiddleRight;
        _listWrap = new GUIStyle(ListText) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        _listWrapSelected = new GUIStyle(ListTextSelected) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        _listDetail = new GUIStyle(Small) { wordWrap = true, clipping = TextClipping.Clip, alignment = TextAnchor.UpperLeft };
        Placeholder = Label(13, Dim);
        TabText = Label(14, Muted);
        TabText.alignment = TextAnchor.MiddleCenter;
        TabTextSelected = Label(14, Accent, FontStyle.Bold);
        TabTextSelected.alignment = TextAnchor.MiddleCenter;
        SwitchText = Label(13, Muted);
        SwitchTextOn = Label(13, Accent, FontStyle.Bold);
        Header = Label(14, Text);
        Header.padding = new RectOffset(12, 8, 0, 0);
        Header.clipping = TextClipping.Clip;

        Panel1 = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 12), margin = new RectOffset(0, 0, 0, 0) };
        Background(Panel1, Panel, Panel);
        PanelAccent = new GUIStyle(Panel1);
        Background(PanelAccent, AccentPanel, AccentPanel);

        FieldStyle = new GUIStyle(GUI.skin.textField)
        {
            fontSize = 14,
            alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(8, 8, 4, 4),
            margin = new RectOffset(4, 4, 2, 2),
        };
        Background(FieldStyle, Field, Field);
        TextColor(FieldStyle, Color.white);

        Button = new GUIStyle(GUI.skin.button)
        {
            fontSize = 13,
            alignment = TextAnchor.MiddleCenter,
            padding = new RectOffset(10, 10, 4, 4),
            margin = new RectOffset(4, 4, 2, 2),
        };
        Background(Button, Control, ControlHover);
        TextColor(Button, Text);

        ButtonPrimary = new GUIStyle(Button) { fontStyle = FontStyle.Bold };
        Background(ButtonPrimary, Accent, AccentLight);
        TextColor(ButtonPrimary, Hex(UiTheme.OnAccent));

        Pill = new GUIStyle(Button) { fontSize = 12, fontStyle = FontStyle.Bold, padding = new RectOffset(10, 10, 2, 2) };
        Background(Pill, AccentTint, AccentTint);
        TextColor(Pill, Accent);

        Badge = new GUIStyle(Pill) { fontSize = 11, padding = new RectOffset(6, 6, 1, 1), margin = new RectOffset(2, 6, 6, 6) };
        Frame = Bordered(Panel1, Panel, Line);
        Notice = Bordered(Panel1, AccentTint, Mix(Accent, Panel, 0.36f));
        NoticeText = new GUIStyle(Section) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        DarkFrame = Bordered(Panel1, Field, Line);
        Quiet = new GUIStyle(Button);
        Background(Quiet, Panel, PanelHover);
        QuietLeft = new GUIStyle(Quiet) { alignment = TextAnchor.MiddleLeft };
        SmallLine = new GUIStyle(Small) { wordWrap = false, clipping = TextClipping.Clip };
        Level = Bordered(Button, Control, Track);
        Level.richText = true;
        Level.wordWrap = true;
        LevelOn = Bordered(Level, AccentTint, Accent);
        TextColor(LevelOn, Accent);
        Cell = new GUIStyle(Button) { richText = true, wordWrap = false, padding = new RectOffset(4, 4, 4, 4), margin = new RectOffset(0, 0, 0, 0) };
        CellOn = Bordered(Cell, AccentTint, Accent);
        TextColor(CellOn, Accent);
        Topic = new GUIStyle(Button) { fontSize = 14, padding = new RectOffset(18, 18, 4, 4), margin = new RectOffset(0, 6, 0, 0) };
        TopicOn = Bordered(Topic, AccentTint, Accent);
        TextColor(TopicOn, Accent);
        Link = new GUIStyle(Small) { wordWrap = false, alignment = TextAnchor.UpperRight };
        TextColor(Link, Dim);
        Link.hover.textColor = Link.active.textColor = Accent;
        Tag = new GUIStyle(Badge) { margin = new RectOffset(4, 4, 2, 2) };
        Background(Tag, Control, Control);
        TextColor(Tag, Muted);
        NewTag = new GUIStyle(Tag);
        Background(NewTag, Mix(Good, Panel, 0.16f), Mix(Good, Panel, 0.16f));
        TextColor(NewTag, Good);
        Modal = Bordered(Panel1, Panel, Hex(UiTheme.Border));
        Modal.padding = new RectOffset(24, 24, 22, 22);
        SelectedRow = new GUIStyle(GUIStyle.none);
        Background(SelectedRow, AccentTint, AccentTint);
    }

    private static GUIStyle Bordered(GUIStyle source, Color fill, Color border)
    {
        var style = new GUIStyle(source) { border = new RectOffset(1, 1, 1, 1) };
        if (!_borders.TryGetValue((fill, border), out var texture) || texture == null)
        {
            texture = new Texture2D(3, 3) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++) texture.SetPixel(x, y, x == 1 && y == 1 ? fill : border);
            texture.Apply();
            _borders[(fill, border)] = texture;
        }
        style.normal.background = style.hover.background = style.active.background = texture;
        style.onNormal.background = style.onHover.background = style.onActive.background = texture;
        return style;
    }

    /// <summary>
    /// A setting's name as wide as its text. One line when it fits in <paramref name="room"/>, wrapped at that width when it does not:
    /// a wrapping style that is only as wide as its text breaks in two on a scaled screen and loses the top and bottom of the letters.
    /// </summary>
    public static void NameLabel(GUIContent content, float room)
    {
        EnsureStyles();
        bool fits = NameLine.CalcSize(content).x <= room;
        GUILayout.Label(content, fits ? NameLine : Name, fits ? GUILayout.ExpandWidth(false) : GUILayout.Width(room));
    }

    public static void ChangeMark(bool changed, float height = 22f)
    {
        Rect rect = GUILayoutUtility.GetRect(12f, height, GUILayout.Width(12f), GUILayout.Height(height));
        if (changed && Event.current.type == EventType.Repaint)
            Disc(new Rect(rect.x + 2f, rect.center.y - 4f, 8f, 8f), Accent);
    }

    public static void StepHeading(string title, string help = null, bool referenceMark = false)
    {
        GUILayout.Space(12f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("<b>" + title + "</b>", NameLine, GUILayout.ExpandWidth(false));
        GUILayout.FlexibleSpace();
        if (referenceMark)
        {
            Rect tick = GUILayoutUtility.GetRect(8f, 22f, GUILayout.Width(8f), GUILayout.Height(22f));
            if (Event.current.type == EventType.Repaint) Fill(new Rect(tick.center.x, tick.center.y - 5f, 2f, 10f), Text);
        }
        if (help != null) GUILayout.Label(help, Small, GUILayout.ExpandWidth(false));
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
    }

    public static bool FoldHeading(string title, string tag, bool open)
    {
        GUILayout.Space(14f);
        GUILayout.BeginHorizontal(Frame);
        bool clicked = GUILayout.Button(open ? "▾" : "▸", Quiet, GUILayout.Width(24f));
        clicked |= GUILayout.Button(title, QuietLeft, GUILayout.ExpandWidth(true));
        if (tag != null) GUILayout.Label(tag, NewTag, GUILayout.ExpandWidth(false));
        GUILayout.EndHorizontal();
        return clicked;
    }

    public static void BeginModal(float width, float height)
    {
        var bounds = RectLayout.MainWindow;
        Fill(new Rect(0, 0, bounds.width, bounds.height), new Color(0, 0, 0, .78f));
        // No full-window catch button here: drawn first, it took every click and the dialog's own buttons never fired
        // (in game, 2026-11-03). SAINEditor already hides input from everything behind an open dialog.
        GUILayout.BeginArea(new Rect((bounds.width - width) / 2f, (bounds.height - height) / 2f, width, height), Modal);
    }

    public static void EndModal() => GUILayout.EndArea();

    private static GUIStyle Label(int size, Color color, FontStyle fontStyle = FontStyle.Normal)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            richText = true,
            fontSize = size,
            fontStyle = fontStyle,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            padding = new RectOffset(2, 2, 1, 1),
            margin = new RectOffset(2, 2, 1, 1),
        };
        style.normal.background = null;
        style.hover.background = null;
        TextColor(style, color);
        return style;
    }

    public static void Background(GUIStyle style, Color normal, Color hover)
    {
        var normalTexture = Tex(normal);
        var hoverTexture = Tex(hover);
        style.normal.background = normalTexture;
        style.onNormal.background = normalTexture;
        style.focused.background = normalTexture;
        style.onFocused.background = normalTexture;
        style.hover.background = hoverTexture;
        style.onHover.background = hoverTexture;
        style.active.background = hoverTexture;
        style.onActive.background = hoverTexture;
    }

    public static void TextColor(GUIStyle style, Color color)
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

    // ---------------------------------------------------------------- deferred clicks

    private static System.Action _deferred;

    /// <summary>
    /// Run a click that changes what is drawn (another group, another preset, a folded list) at the start of the next frame.
    /// IMGUI lays a frame out first and draws it after; if the controls change in between it logs errors and can draw garbage.
    /// </summary>
    public static void Defer(System.Action action)
    {
        _deferred += action;
    }

    public static void RunDeferred()
    {
        if (_deferred == null || Event.current.type != EventType.Layout)
        {
            return;
        }
        var actions = _deferred;
        _deferred = null;
        try
        {
            actions();
        }
        catch (System.Exception ex)
        {
            Logger.LogError(ex);
        }
    }

    // ---------------------------------------------------------------- widgets

    /// <summary>An on/off switch (accent when on) with "On"/"Off" next to it. Rows pass their height so it sits centred.</summary>
    public static bool Switch(bool value, float height = ROW_HEIGHT, string onText = null, string offText = null, bool showState = true)
    {
        EnsureStyles();
        Rect rect = GUILayoutUtility.GetRect(44f, height, GUILayout.Width(44f), GUILayout.Height(height));
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            var track = new Rect(rect.x + 2f, rect.center.y - 10f, 40f, 20f);
            PillRect(track, value ? (hover ? AccentLight : Accent) : hover ? ControlHover : Track);
            float knobX = value ? track.xMax - 18f : track.x + 2f;
            Disc(new Rect(knobX, track.y + 2f, 16f, 16f), value ? Color.white : Hex(0xd4d4d8));
        }
        bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        string text = value ? onText ?? EditorText.UI("On") : offText ?? EditorText.UI("Off");
        if (showState) GUILayout.Label(text, value ? SwitchTextOn : SwitchText, GUILayout.Height(height), GUILayout.ExpandWidth(false));
        if (clicked)
        {
            Sounds.PlaySound(EUISoundType.MenuCheckBox);
            return !value;
        }
        return value;
    }

    /// <summary>A slider with a visible track: grey line, accent fill, round thumb. Same input handling as SAIN's slider.</summary>
    public static float Slider(float value, float min, float max, params GUILayoutOption[] options)
    {
        float newValue = SAINLayout.HorizontalSlider(value, min, max, null, options);
        DrawSlider(GUILayoutUtility.GetLastRect(), max > min ? Mathf.InverseLerp(min, max, newValue) : 0f);
        return newValue;
    }

    public static void DrawSlider(Rect rect, float progress)
    {
        if (Event.current.type != EventType.Repaint)
        {
            return;
        }
        progress = Mathf.Clamp01(progress);
        bool hover = rect.Contains(Event.current.mousePosition);
        const float thumb = 16f;
        float left = rect.x + thumb / 2f;
        float width = Mathf.Max(1f, rect.width - thumb);
        var track = new Rect(left, rect.center.y - 2f, width, 4f);
        Fill(track, Track);
        AccentBar(new Rect(track.x, track.y, width * progress, track.height));
        float size = hover ? thumb + 2f : thumb;
        Disc(new Rect(left + width * progress - size / 2f, rect.center.y - size / 2f, size, size), hover ? Color.white : Accent);
    }

    /// <summary>
    /// Quick settings slider (user 2026-10-18, mockup 7): the accent up to the lower of reference/value, the stretch between them in
    /// the "harder" (bots stronger than the reference) or "easier" colour, a light line at the reference and a ring at the value.
    /// Positions are 0..1 along the slider (right = stronger bots).
    /// </summary>
    public static float DiffSlider(float position, float min, float max, float referencePosition, int direction, params GUILayoutOption[] options)
    {
        float newPosition = SAINLayout.HorizontalSlider(position, min, max, null, options);
        if (Event.current.type != EventType.Repaint)
        {
            return newPosition;
        }
        Rect rect = GUILayoutUtility.GetLastRect();
        const float thumb = 16f;
        float left = rect.x + thumb / 2f;
        float width = Mathf.Max(1f, rect.width - thumb);
        float t = max > min ? Mathf.Clamp01(Mathf.InverseLerp(min, max, newPosition)) : 0f;
        float r = max > min ? Mathf.Clamp01(Mathf.InverseLerp(min, max, referencePosition)) : 0f;
        float y = rect.center.y;
        Fill(new Rect(left, y - 2f, width, 4f), Track);
        AccentBar(new Rect(left, y - 2f, width * Mathf.Min(t, r), 4f));
        if (direction != 0)
        {
            float from = Mathf.Min(t, r);
            float to = Mathf.Max(t, r);
            Fill(new Rect(left + width * from, y - 3f, width * (to - from), 6f), direction > 0 ? Harder : Easier);
        }
        Fill(new Rect(left + width * r - 1f, y - 10f, 2f, 20f), Text);
        bool hover = rect.Contains(Event.current.mousePosition);
        float size = hover ? thumb + 2f : thumb;
        var ring = new Rect(left + width * t - size / 2f, y - size / 2f, size, size);
        Disc(ring, Color.white);
        Disc(new Rect(ring.x + 2.5f, ring.y + 2.5f, ring.width - 5f, ring.height - 5f), Panel);
        return newPosition;
    }

    /// <summary>A thin mark on a slider (the zzap value on Quick settings).</summary>
    public static void DrawTick(Rect sliderRect, float progress, Color color)
    {
        if (Event.current.type != EventType.Repaint)
        {
            return;
        }
        const float thumb = 16f;
        float x = sliderRect.x + thumb / 2f + Mathf.Max(1f, sliderRect.width - thumb) * Mathf.Clamp01(progress);
        Fill(new Rect(x - 1f, sliderRect.center.y - 8f, 2f, 16f), color);
    }

    /// <summary>One row of a left-hand list: accent bar and tint when selected, a count on the right.</summary>
    public static bool ListItem(string text, string right, bool selected, string tooltip = null, float indent = 0f, float height = 30f, bool detailOnNewLine = false, bool inSelection = false, bool joined = false)
    {
        EnsureStyles();
        float measuredRight = string.IsNullOrEmpty(right) ? 0f : Count.CalcSize(new GUIContent(right)).x + 8f;
        float estimatedWidth = Mathf.Max(100f, SIDE_WIDTH - 66f - indent);
        float textHeight = (selected ? _listWrapSelected : _listWrap).CalcHeight(new GUIContent(text), detailOnNewLine ? estimatedWidth : Mathf.Max(70f, estimatedWidth - measuredRight));
        float detailHeight = detailOnNewLine && !string.IsNullOrEmpty(right) ? _listDetail.CalcHeight(new GUIContent(right), estimatedWidth) + 4f : 0f;
        height = Mathf.Max(height, textHeight + detailHeight + 8f);
        Rect rect = GUILayoutUtility.GetRect(10f, height, GUILayout.Height(height), GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint)
        {
            if (selected || inSelection)
            {
                Fill(rect, AccentTint);
                if (selected && !joined) Fill(new Rect(rect.x, rect.y, 3f, rect.height), Accent);
            }
            else if (rect.Contains(Event.current.mousePosition))
            {
                Fill(rect, PanelHover);
            }
        }
        float rightWidth = detailOnNewLine ? 0f : Mathf.Min(measuredRight, Mathf.Max(0f, rect.width * .45f));
        var labelStyle = selected ? _listWrapSelected : _listWrap;
        var labelRect = new Rect(rect.x + 10f + indent, rect.y + 4f, Mathf.Max(1f, rect.width - 20f - indent - rightWidth), rect.height - 8f - detailHeight);
        GUI.Label(labelRect, text, labelStyle);
        if (detailOnNewLine && !string.IsNullOrEmpty(right))
            GUI.Label(new Rect(labelRect.x, labelRect.yMax + 2f, labelRect.width, detailHeight), right, _listDetail);
        else if (rightWidth > 0f)
            GUI.Label(new Rect(rect.xMax - rightWidth - 6f, rect.y, rightWidth, rect.height), right, Count);
        bool clicked = GUI.Button(rect, new GUIContent(string.Empty, tooltip), GUIStyle.none);
        if (clicked)
        {
            Sounds.PlaySound(EUISoundType.MenuDropdown);
        }
        return clicked;
    }

    public static void BeginListRow(bool highlighted) => GUILayout.BeginHorizontal(highlighted ? SelectedRow : GUIStyle.none);

    public static void EndListRow(bool active)
    {
        GUILayout.EndHorizontal();
        if (active && Event.current.type == EventType.Repaint)
        {
            Rect row = GUILayoutUtility.GetLastRect();
            Fill(new Rect(row.x, row.y, 3f, row.height), Accent);
        }
    }

    /// <summary>A search box with a grey hint while empty and a clear button (always drawn, so typing never changes the layout).</summary>
    public static string Search(string value, string placeholder, float height = 32f)
    {
        EnsureStyles();
        GUILayout.BeginHorizontal();
        value = GUILayout.TextField(value ?? string.Empty, FieldStyle, GUILayout.Height(height), GUILayout.ExpandWidth(true));
        if (string.IsNullOrEmpty(value) && Event.current.type == EventType.Repaint)
        {
            Rect rect = GUILayoutUtility.GetLastRect();
            GUI.Label(new Rect(rect.x + 10f, rect.y, rect.width - 12f, rect.height), placeholder, Placeholder);
        }
        if (GUILayout.Button(new GUIContent("×", EditorText.UI("Clear")), Button, GUILayout.Width(32f), GUILayout.Height(height)))
        {
            Sounds.PlaySound(EUISoundType.MenuContextMenu);
            value = string.Empty;
        }
        GUILayout.EndHorizontal();
        return value;
    }

    public static void Separator(float space = 0f)
    {
        Rect rect = GUILayoutUtility.GetRect(1f, 1f + space, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint)
        {
            Fill(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), Line);
        }
    }

    // ---------------------------------------------------------------- columns

    private static readonly Dictionary<string, float> _widths = new();
    private static float _widthsFor;

    /// <summary>
    /// The width of one of <paramref name="columns"/> equal columns where it is called. Measured on the drawing pass and used from
    /// the next one on, a scroll bar's width short of the full room so that a bar coming up never pushes the page sideways.
    /// </summary>
    public static float ColumnWidth(string key, int columns, float gap)
    {
        if (Event.current.type == EventType.Layout && _widthsFor != RectLayout.MainWindow.width)
        {
            _widthsFor = RectLayout.MainWindow.width;
            _widths.Clear();
        }
        _widths.TryGetValue(key, out float room);
        Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint) _measured[key] = rect.width;
        if (Event.current.type == EventType.Layout && _measured.TryGetValue(key, out float measured) && measured > 1f) _widths[key] = room = measured;
        if (room <= 0f) room = 900f;
        return Mathf.Floor((room - 18f - gap * (columns - 1)) / columns);
    }

    private static readonly Dictionary<string, float> _measured = new();

    /// <summary>Items side by side, two in a row, a line under every row.</summary>
    public static void TwoColumns<TItem>(string key, IReadOnlyList<TItem> items, System.Action<TItem> draw)
    {
        const float gap = 32f;
        float width = ColumnWidth(key, 2, gap);
        for (int i = 0; i < items.Count; i += 2)
        {
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(width));
            draw(items[i]);
            GUILayout.EndVertical();
            GUILayout.Space(gap);
            GUILayout.BeginVertical(GUILayout.Width(width));
            if (i + 1 < items.Count) draw(items[i + 1]);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            Separator(6f);
        }
    }

    // ---------------------------------------------------------------- help text

    private static readonly HashSet<string> _openHelp = new();
    private static readonly Dictionary<string, (string First, string More)> _splitHelp = new();

    /// <summary>First sentence of a setting's help, with "Details" when there is more. Returns the rest while it is open.</summary>
    public static string HelpLine(string key, string text)
    {
        text ??= string.Empty;
        if (!_splitHelp.TryGetValue(text, out var help)) _splitHelp[text] = help = SettingHelp.Split(text);
        if (help.More.Length == 0)
        {
            GUILayout.Label(help.First, Small);
            return null;
        }
        bool open = _openHelp.Contains(key);
        GUILayout.BeginHorizontal();
        GUILayout.Label(help.First, Small, GUILayout.ExpandWidth(true));
        if (GUILayout.Button(open ? (EditorText.Korean ? "접기" : "Less") : EditorText.Korean ? "자세히" : "Details", Link, GUILayout.Width(52f)))
        {
            Defer(() => { if (!_openHelp.Remove(key)) _openHelp.Add(key); });
        }
        GUILayout.EndHorizontal();
        return open ? help.More : null;
    }

    /// <summary>The same with the rest right under it.</summary>
    public static void Help(string key, string text)
    {
        string rest = HelpLine(key, text);
        if (rest != null) GUILayout.Label(rest, Small);
    }

    /// <summary>Panel heading: title, optional description under it in grey.</summary>
    public static void PanelHeading(string title, string description = null)
    {
        EnsureStyles();
        GUILayout.Label(title, Title);
        if (!string.IsNullOrEmpty(description))
        {
            GUILayout.Label(description, Small);
        }
        GUILayout.Space(4f);
        Separator(4f);
        GUILayout.Space(4f);
    }
}
