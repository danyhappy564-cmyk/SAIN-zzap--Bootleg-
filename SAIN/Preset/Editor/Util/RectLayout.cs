using SAIN.Plugin;
using UnityEngine;

namespace SAIN.Editor;

public static class RectLayout
{
    public static Vector2 ScaledPivot
    {
        get { return GetScaling(); }
    }

    private static float ReferenceResX
    {
        get { return 1920 * PresetHandler.EditorDefaults.ConfigScaling; }
    }

    private static float ReferenceResY
    {
        get { return 1080 * PresetHandler.EditorDefaults.ConfigScaling; }
    }

    private static Vector2 GetScaling()
    {
        float scaling = Mathf.Min(Screen.width / ReferenceResX, Screen.height / ReferenceResY);
        return new Vector2(scaling, scaling);
    }

    public static Rect MainWindow = new(0, 0, 1920, 1080);

    // zzap fork (2026-12-23): the window was always 16:9, so a wider or taller game window left a strip uncovered. The scale still
    // follows the tighter side; the window takes the rest of the screen (its share of it, when Config Scaling makes it smaller).
    public static void FitToScreen()
    {
        float scale = GetScaling().x * PresetHandler.EditorDefaults.ConfigScaling;
        if (scale <= 0f) return;
        float width = Mathf.Max(1920f, Screen.width / scale);
        float height = Mathf.Max(1080f, Screen.height / scale);
        if (Mathf.Abs(width - MainWindow.width) < 0.5f && Mathf.Abs(height - MainWindow.height) < 0.5f) return;
        MainWindow = new Rect(MainWindow.x, MainWindow.y, width, height);
        PlaceHeader(width);
    }

    private static void PlaceHeader(float width)
    {
        float x = width - ExitWidth - 12f;
        ExitRect = new Rect(x, ButtonY, ExitWidth, ButtonHeight);
        x -= SaveAllWidth + Gap;
        SaveAllRect = new Rect(x, ButtonY, SaveAllWidth, ButtonHeight);
        x -= AdvWidth + Gap;
        AdvRect = new Rect(x, ButtonY, AdvWidth, ButtonHeight);
        x -= LangWidth + Gap;
        LangRect = new Rect(x, ButtonY, LangWidth, ButtonHeight);
        x -= ThemeWidth + Gap;
        ThemeRect = new Rect(x, ButtonY, ThemeWidth, ButtonHeight);
        DragRect = new Rect(0, 0, x - Gap, RectHeight);
        HeaderRect = new Rect(0, 0, width, RectHeight);
    }

    // zzap fork (2026-10-18, mockup 5): a taller header, the buttons inset from the edges with gaps, a wide Save button.
    private const float RectHeight = 44f;
    private const float ButtonHeight = 32f;
    private const float ButtonY = (RectHeight - ButtonHeight) / 2f;
    private const float Gap = 8f;
    private const float ExitWidth = 40f;
    private const float SaveAllWidth = 260f;
    private const float AdvWidth = 170f;
    private const float LangWidth = 84f;
    private const float ThemeWidth = 84f;

    public static Rect ExitRect;
    public static Rect DragRect;
    public static Rect SaveAllRect;
    public static Rect AdvRect;
    public static Rect LangRect;
    public static Rect ThemeRect;
    public static Rect HeaderRect;

    static RectLayout() => PlaceHeader(MainWindow.width);
}
