using System;
using System.Linq;

namespace SAIN.Preset.Shared.Preset;

/// <summary>
/// The help of a setting in two parts, for F6 and the web alike (user 2026-12-28: "the pages are cluttered"): the first sentence is
/// always shown, the rest opens with "Details". Short texts and texts of one sentence stay whole.
/// </summary>
public static class SettingHelp
{
    private const int WHOLE = 60;
    private const int SHORTEST_REST = 12;
    private static readonly string[] Abbreviations = { "e.g.", "i.e.", "vs.", "etc.", "approx." };

    /// <summary>More is empty when there is nothing to fold away.</summary>
    public static (string First, string More) Split(string text)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length <= WHOLE)
        {
            return (text, string.Empty);
        }
        // "Default EFT Config." says nothing alone: a first part this short takes the next sentence with it.
        int shortest = text.Any(c => c >= '가' && c <= '힣') ? 18 : 28;
        int depth = 0;
        for (int i = 0; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c == '(' || c == '[')
            {
                depth++;
            }
            else if ((c == ')' || c == ']') && depth > 0)
            {
                depth--;
            }
            bool end = c == '\n' || (depth == 0 && (c == '.' || c == '!' || c == '?') && char.IsWhiteSpace(text[i + 1]));
            if (!end)
            {
                continue;
            }
            string first = text.Substring(0, i + 1).Trim();
            if (first.Length < shortest || Abbreviations.Any(a => first.EndsWith(a, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            string rest = text.Substring(i + 1).Trim();
            return rest.Length < SHORTEST_REST ? (text, string.Empty) : (first, rest);
        }
        return (text, string.Empty);
    }
}
