using System;

namespace SAIN.Preset.Shared;

/// <summary>
/// The accent colours of the SAIN settings screens, shared by the web pages and the F6 window so both look the same.
/// Backgrounds and text are one neutral grey ramp for every theme (long pages of text read best that way); a theme only
/// changes the accent and the two "harder / easier" colours, which are picked to stay apart from that accent.
/// Colours are 0xRRGGBB.
/// </summary>
public sealed class UiTheme
{
    public string Id { get; }
    public string Korean { get; }
    public string English { get; }

    /// <summary>Selected, switched on, filled part of a slider.</summary>
    public int Accent { get; }

    /// <summary>The light end of the accent's own gradient, and its hover colour.</summary>
    public int AccentLight { get; }

    /// <summary>A value that makes bots stronger than the reference.</summary>
    public int Harder { get; }

    /// <summary>A value that makes bots weaker than the reference.</summary>
    public int Easier { get; }

    private UiTheme(string id, string korean, string english, int accent, int accentLight, int harder, int easier)
    {
        Id = id;
        Korean = korean;
        English = english;
        Accent = accent;
        AccentLight = accentLight;
        Harder = harder;
        Easier = easier;
    }

    public const int Background = 0x131417;
    public const int Surface = 0x1c1e22;
    public const int Raised = 0x26282e;
    public const int Field = 0x111215;
    public const int Line = 0x2b2e34;
    public const int Border = 0x3a3d45;
    public const int Text = 0xe6e6e4;
    public const int Muted = 0xb3b5ba;
    public const int Dim = 0x989ba2;
    /// <summary>Text on a button filled with the accent.</summary>
    public const int OnAccent = 0x17181b;
    public const int Good = 0x5fd4a6;
    public const int Bad = 0xf27f8c;
    public const int Warning = 0xf0c070;

    public static readonly UiTheme[] All =
    {
        new UiTheme("amber", "호박색", "Amber", 0xe2a945, 0xefc06a, 0xef6a86, 0x58c4d6),
        new UiTheme("celadon", "청자색", "Celadon", 0x56b3a6, 0x7bcdbf, 0xf08a6e, 0xb9d869),
        new UiTheme("lavender", "연보라", "Lavender", 0x9a8ce0, 0xb5a9f0, 0xf28b62, 0x5fd4a6),
    };

    /// <summary>The theme with this id, or the first one for an empty or unknown id.</summary>
    public static UiTheme Find(string id)
    {
        foreach (UiTheme theme in All)
        {
            if (string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return theme;
            }
        }
        return All[0];
    }

    public static string Hex(int rgb) => "#" + rgb.ToString("x6");
}
