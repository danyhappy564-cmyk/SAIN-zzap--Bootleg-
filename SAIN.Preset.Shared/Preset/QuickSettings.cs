using System;
using System.Collections.Generic;
using System.Linq;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;

namespace SAIN.Preset.Shared.Preset;

/// <summary>A preset seen by the quick settings: its global settings and its bot types (by WildSpawnType name).</summary>
public sealed class QuickPresetView
{
    public GlobalSettingsClass Global;
    public IEnumerable<KeyValuePair<string, SAINSettingsGroupClass>> Bots = Array.Empty<KeyValuePair<string, SAINSettingsGroupClass>>();

    public QuickPresetView(GlobalSettingsClass global, IEnumerable<KeyValuePair<string, SAINSettingsGroupClass>> bots)
    {
        Global = global;
        Bots = bots ?? Array.Empty<KeyValuePair<string, SAINSettingsGroupClass>>();
    }
}

public enum QuickKind
{
    Number,
    Toggle,
}

/// <summary>One quick setting: a value (toggles are 0/1) that may write to several preset fields at once.</summary>
public sealed class QuickSetting
{
    public string Id;
    public string Group;
    public string NameKo;
    public string NameEn;
    public string HelpKo;
    public string HelpEn;
    public QuickKind Kind;
    public float Min;
    public float Max = 1f;
    public float Step = 0.05f;
    public Func<QuickPresetView, float> Get;
    public Action<QuickPresetView, float> Set;
    /// <summary>The bundled zzap preset's value (reference tick, "x of zzap" text).</summary>
    public float ZzapValue;
    /// <summary>False when a bigger number makes bots weaker (recoil, aim time, scatter): sliders are drawn reversed so that
    /// right always means "stronger bots" (user 2026-10-18: "the numbers are too hard to read").</summary>
    public bool HigherIsStronger = true;
    /// <summary>The value in plain words, measured against SAIN's default where there is one (user's tester 2026-10-18: "'same as
    /// zzap' only helps if you know zzap's value - fire rate and scatter are hard to judge").</summary>
    public Func<float, bool, string> Describe;
    /// <summary>Unit after a number ("초", "°", "%", "배"); empty = plain number.</summary>
    public string UnitKo = string.Empty;
    public string UnitEn = string.Empty;
    /// <summary>How far the value moved from a reference in its own unit, without direction ("25% slower", "0.3 s slower").</summary>
    public Func<float, float, bool, string> Change;

    public string Format(float value, bool korean)
    {
        string unit = korean ? UnitKo : UnitEn;
        return Math.Round(value, 2).ToString("0.##") + unit;
    }

    /// <summary>+1 = bots stronger than the reference, -1 = weaker, 0 = the same.</summary>
    public int Direction(float value, float reference)
    {
        if (Math.Abs(value - reference) < 0.001f)
        {
            return 0;
        }
        return (value > reference) == HigherIsStronger ? 1 : -1;
    }

    /// <summary>"▼ 약하게 · 25% 느림" / "▲ 강하게 · 15%p 더" / "변화 없음" (user 2026-10-18, slider mockup 7).</summary>
    public string DeltaText(float value, float reference, bool korean)
    {
        int direction = Direction(value, reference);
        if (direction == 0)
        {
            return korean ? "변화 없음" : "no change";
        }
        string head = direction > 0 ? (korean ? "▲ 강하게" : "▲ stronger") : (korean ? "▼ 약하게" : "▼ weaker");
        string change = Change?.Invoke(value, reference, korean);
        return string.IsNullOrEmpty(change) ? head : head + " · " + change;
    }

    public string Name(bool korean) => korean ? NameKo : NameEn;

    /// <summary>Slider position for a value: reversed for "lower = stronger" settings.</summary>
    public float ToSlider(float value) => HigherIsStronger ? value : Min + Max - value;

    public float FromSlider(float position) => HigherIsStronger ? position : Min + Max - position;

    public float Round(float value)
    {
        if (Step <= 0f)
        {
            return value;
        }
        return (float)Math.Round(Math.Round(value / Step) * Step, 3);
    }

    public string Text(float value, bool korean)
    {
        return Describe != null ? Describe(value, korean) : value.ToString("0.##");
    }

    public string Help(bool korean) => korean ? HelpKo : HelpEn;
}

/// <summary>A bundled zzap preset as shown on the web page and in F6: difficulty level (1-3), a tag and a one-line summary.</summary>
public sealed class ZzapPresetCard
{
    public string Name;
    public int Level;
    public string TagKo;
    public string TagEn;
    public string Ko;
    public string En;
    /// <summary>Kept for whoever picked it, but replaced by the quick "Low-spec PC" switch (shown greyed).</summary>
    public bool Legacy;

    public string Tag(bool korean) => korean ? TagKo : TagEn;

    public string Summary(bool korean) => korean ? Ko : En;
}

/// <summary>One part of the low-spec bundle (user 2026-10-18: "replace the low-spec preset with a performance switch, so any
/// difficulty can be turned low-spec quickly"). Same values the old "zzap 저사양 [테스트]" preset wrote.</summary>
public sealed class LowSpecItem
{
    public string NameKo;
    public string NameEn;
    public Func<QuickPresetView, bool> IsLowSpec;
    public Action<QuickPresetView> Apply;
    public Action<QuickPresetView, QuickPresetView> Restore;
    /// <summary>The normal (not low-spec) zzap values, used when the reference is itself low-spec.</summary>
    public Action<QuickPresetView> Off;

    public string Name(bool korean) => korean ? NameKo : NameEn;
}

/// <summary>
/// zzap fork: the handful of values people change most, shared by the web preset page and the F6 editor
/// (user 2026-10-18: "make preset settings easier to read and set"). Each one maps onto the normal preset fields,
/// so the full editors still show the same values.
/// </summary>
public static class QuickSettings
{
    /// <summary>Bot types that count as PMC-like for the per-bot aim / fire-rate rows (same list as tools/presets/make_variants.py).</summary>
    public static readonly HashSet<string> PmcLike = new(StringComparer.OrdinalIgnoreCase)
    {
        "pmcUSEC", "pmcBEAR", "exUsec", "pmcBot", "arenaFighter", "arenaFighterEvent",
    };

    public static readonly string[] Groups = { "aim", "sense", "behavior" };

    /// <summary>The bundled zzap presets in difficulty order (same list as PresetHandler's ordering and tools/presets/make_variants.py).</summary>
    public static readonly ZzapPresetCard[] ZzapPresets =
    {
        new() { Name = "zzap 쉬움", Level = 1, Ko = "처음 하거나 편하게. 조준 2초 · 시야 SAIN의 ½ · 반동 큼", En = "New or relaxed. Aim 2 s · sight ½ of SAIN · heavy recoil" },
        new() { Name = "zzap 보통", Level = 2, Ko = "쉬움과 zzap의 중간. 조준 0.6초 · 시야 1.4배 · 연사 zzap의 75%", En = "Halfway to zzap. Aim 0.6 s · sight 1.4x · 75% of zzap's fire rate" },
        new() { Name = "zzap", Level = 3, TagKo = "추천", TagEn = "pick", Ko = "하드코어. 조준 0.3초 · 시야 2배 · 반동 거의 없음 · 전술 전부", En = "Hardcore. Aim 0.3 s · sight 2x · almost no recoil · every tactic" },
        new() { Name = "zzap TEST [시뮬 전용]", Level = 3, TagKo = "시뮬 전용", TagEn = "sim only", Ko = "봇끼리 시뮬레이션용. 실제 플레이엔 쓰지 마세요", En = "For bot-vs-bot simulation. Not for real raids" },
    };

    /// <summary>The preset for bot-vs-bot simulation. Lists leave it out unless the developer menu is on or it is the one in use.</summary>
    public const string SimPreset = "zzap TEST [시뮬 전용]";

    public static ZzapPresetCard FindZzap(string name) => ZzapPresets.FirstOrDefault(z => z.Name == name);

    // zzap (user 2026-11-04 "English UI shows the preset names in Korean"): the shipped file names stay Korean - they are
    // the key players' saved picks and "[Modified]" copies point at - and only what the English UI shows is translated.
    private static readonly (string Ko, string En)[] _displayNames =
    {
        ("zzap TEST [시뮬 전용]", "zzap TEST [sim only]"),
        ("zzap 쉬움", "zzap Easy"),
        ("zzap 보통", "zzap Normal"),
    };

    /// <summary>"Compare with" choices, easiest first (user 2026-11-04: Easy / Normal / zzap (Hard) / Saved). "" = the state the
    /// preset was opened or last saved in. F6 and the web both use this order and <see cref="ReferenceLabel"/>.</summary>
    public static readonly string[] ReferenceOrder = { "zzap 쉬움", "zzap 보통", "zzap", "" };

    public static string ReferenceLabel(string name, bool korean)
    {
        return name switch
        {
            "" => korean ? "저장된 값" : "Saved",
            "zzap 쉬움" => korean ? "쉬움" : "Easy",
            "zzap 보통" => korean ? "보통" : "Normal",
            "zzap" => korean ? "zzap (어려움)" : "zzap (Hard)",
            _ => DisplayName(name, korean),
        };
    }

    /// <summary>The preset name as shown: the stored name in Korean, the English wording of a bundled name (and of its
    /// "[Modified]" copies) otherwise. Never use the result as a key.</summary>
    public static string DisplayName(string name, bool korean)
    {
        if (korean || string.IsNullOrEmpty(name))
        {
            return name;
        }
        foreach (var (ko, en) in _displayNames)
        {
            if (name.StartsWith(ko, StringComparison.Ordinal))
            {
                return en + name.Substring(ko.Length);
            }
        }
        return name;
    }

    // How the shipped descriptions begin. A copy keeps the shipped text under whatever name the player gives it, so the text is
    // matched and not the name.
    private static readonly (string Ko, string Preset)[] _shippedDescriptions =
    {
        ("[시뮬 전용]", SimPreset),
        ("zzap 난이도 1/3", "zzap 쉬움"),
        ("zzap 난이도 2/3", "zzap 보통"),
        ("SAIN zzap 포크 전용", "zzap"),
    };

    /// <summary>The preset description as shown: the shipped text is Korean, so the English UI gets the English card line instead
    /// (also for "[Modified]" copies and copies under another name). Anything the player wrote stays. Never store the result.</summary>
    public static string DisplayDescription(string description, bool korean)
    {
        const string modified = "[Modified] ";
        if (korean || string.IsNullOrEmpty(description))
        {
            return description;
        }
        string text = description;
        while (text.StartsWith(modified, StringComparison.Ordinal))
        {
            text = text.Substring(modified.Length);
        }
        foreach (var (ko, preset) in _shippedDescriptions)
        {
            if (text.StartsWith(ko, StringComparison.Ordinal))
            {
                return (text.Length < description.Length ? modified : "") + FindZzap(preset).En;
            }
        }
        return description;
    }

    /// <summary>
    /// zzap (user 2026-10-18 "make a copy"): saving a bundled zzap preset writes "name [Modified]" instead of the file itself -
    /// a mod update replaces the bundled files, which used to wipe the player's changes. Next free name: [Modified], [Modified 2] ... [Modified 99].
    /// Web and F6 both use this so the copy gets the same name either way.
    /// </summary>
    public static string ModifiedCopyName(string name, Func<string, bool> taken)
    {
        string first = name + " [Modified]";
        if (!taken(first))
        {
            return first;
        }
        for (int i = 2; i < 100; i++)
        {
            string next = name + $" [Modified {i}]";
            if (!taken(next))
            {
                return next;
            }
        }
        return name + " [Modified " + DateTime.Now.ToString("MMdd-HHmmss") + "]";
    }

    public static string GroupName(string group, bool korean)
    {
        return group switch
        {
            "aim" => korean ? "조준과 사격" : "Aiming and shooting",
            "sense" => korean ? "보고 듣기" : "Sight and hearing",
            "behavior" => korean ? "행동" : "Behaviour",
            _ => group,
        };
    }

    private static IEnumerable<SAINSettingsClass> Settings(QuickPresetView v, bool pmcOnly)
    {
        foreach (var kv in v.Bots)
        {
            if (kv.Value?.Settings == null || (pmcOnly && !PmcLike.Contains(kv.Key)))
            {
                continue;
            }
            foreach (var s in kv.Value.Settings.Values)
            {
                if (s != null)
                {
                    yield return s;
                }
            }
        }
    }

    // Per-bot rows show the first PMC's value (zzap presets give every PMC the same one) and write to all of them.
    private static float FirstPmc(QuickPresetView v, Func<SAINSettingsClass, float> get, float fallback)
    {
        var first = v.Bots.Where(kv => string.Equals(kv.Key, "pmcUSEC", StringComparison.OrdinalIgnoreCase)).Concat(v.Bots.Where(kv => PmcLike.Contains(kv.Key)))
            .Select(kv => kv.Value?.Settings?.Values.FirstOrDefault(s => s != null)).FirstOrDefault(s => s != null);
        return first == null ? fallback : get(first);
    }

    private static bool On(float value) => value >= 0.5f;

    private static string Num(float v) => Math.Round(v, 2).ToString("0.##");

    private static string Pct(float ratio) => Math.Round(ratio * 100f).ToString("0");

    /// <summary>Change of a multiplier: "25% 느림" / "30% 김" / "8배" (from 2x up the ratio reads better than a percent).</summary>
    internal static Func<float, float, bool, string> Ratio(string moreKo, string lessKo, string moreEn, string lessEn, string nounKo = "", string nounEn = "")
    {
        return (v, r, k) =>
        {
            if (r <= 0.0001f)
            {
                return (k ? "기준 0에서 " : "from 0 to ") + Num(v);
            }
            float ratio = v / r;
            if (ratio >= 1.95f)
            {
                return k ? $"{nounKo} {Num(ratio)}배".Trim() : $"{Num(ratio)}x {nounEn}".Trim();
            }
            return ratio >= 1f
                ? (k ? $"{Pct(ratio - 1f)}% {moreKo}" : $"{Pct(ratio - 1f)}% {moreEn}")
                : (k ? $"{Pct(1f - ratio)}% {lessKo}" : $"{Pct(1f - ratio)}% {lessEn}");
        };
    }

    /// <summary>Change in the setting's own unit: "0.3초 느림", "20° 좁음", "15%p 더".</summary>
    internal static Func<float, float, bool, string> Diff(string unitKo, string unitEn, string moreKo, string lessKo, string moreEn, string lessEn)
    {
        return (v, r, k) =>
        {
            float d = v - r;
            string amount = Num(Math.Abs(d));
            return d > 0f ? (k ? $"{amount}{unitKo} {moreKo}" : $"{amount}{unitEn} {moreEn}") : (k ? $"{amount}{unitKo} {lessKo}" : $"{amount}{unitEn} {lessEn}");
        };
    }

    /// <summary>A multiplier against SAIN's default: "SAIN 기본의 80%" / "SAIN 기본의 2.25배" / "SAIN 기본과 같음".</summary>
    private static string VsSain(float v, bool k)
    {
        if (Math.Abs(v - 1f) < 0.03f)
        {
            return k ? "SAIN 기본과 같음" : "same as SAIN default";
        }
        return v >= 1f ? (k ? $"SAIN 기본의 {Num(v)}배" : $"{Num(v)}x SAIN default") : (k ? $"SAIN 기본의 {Pct(v)}%" : $"{Pct(v)}% of SAIN default");
    }

    private static string Recoil(float v, bool k)
    {
        string word = v <= 0.15f ? (k ? "거의 안 튐" : "barely kicks")
            : v <= 0.5f ? (k ? "조금 튐" : "slight kick")
            : v <= 1.2f ? (k ? "꽤 튐" : "noticeable kick")
            : v <= 2f ? (k ? "많이 튐" : "strong kick")
            : (k ? "아주 많이 튐" : "very strong kick");
        return word + (k ? " — 반동이 " : " - recoil is ") + VsSain(v, k) + (k ? " (zzap 0.1 = 거의 안 튐)" : " (zzap 0.1 = barely kicks)");
    }

    private static string Scatter(float v, bool k)
    {
        if (Math.Abs(v - 1f) < 0.03f)
        {
            return k ? "SAIN 기본만큼 퍼짐 — 숫자가 작을수록 탄이 좁게 모임 (zzap 1)" : "SAIN default spread - lower numbers group shots tighter (zzap 1)";
        }
        return v > 1f
            ? (k ? $"SAIN 기본보다 {Num(v)}배 넓게 퍼짐 — 덜 맞음 (zzap 1)" : $"{Num(v)}x wider than SAIN default - fewer hits (zzap 1)")
            : (k ? $"SAIN 기본의 {Pct(v)}% 범위로 모임 — 더 잘 맞음 (zzap 1)" : $"groups in {Pct(v)}% of SAIN default spread - more hits (zzap 1)");
    }

    private static string FireRate(float v, bool k)
    {
        if (Math.Abs(v - 1f) < 0.03f)
        {
            return k ? "SAIN 기본 속도로 쏨 (zzap 3배)" : "fires at SAIN default speed (zzap 3x)";
        }
        return v > 1f
            ? (k ? $"SAIN 기본보다 {Num(v)}배 빨리 방아쇠를 당김 — 점사 간격이 짧음 (zzap 3배)" : $"pulls the trigger {Num(v)}x faster than SAIN default - shorter gaps (zzap 3x)")
            : (k ? $"SAIN 기본의 {Pct(v)}% 속도로 쏨 (zzap 3배)" : $"fires at {Pct(v)}% of SAIN default speed (zzap 3x)");
    }

    private static string Spotting(float v, bool k)
    {
        if (Math.Abs(v - 1f) < 0.03f)
        {
            return k ? "시야에 들어온 적을 SAIN 기본 속도로 알아챔 (zzap = SAIN 기본)" : "notices a visible enemy at SAIN default speed (zzap = SAIN default)";
        }
        return v < 1f
            ? (k ? $"시야에 들어온 적을 SAIN 기본보다 {Pct(1f - v)}% 늦게 알아챔 (zzap = SAIN 기본)" : $"notices a visible enemy {Pct(1f - v)}% later than SAIN default (zzap = SAIN default)")
            : (k ? $"시야에 들어온 적을 SAIN 기본보다 {Pct(v - 1f)}% 빨리 알아챔 (zzap = SAIN 기본)" : $"notices a visible enemy {Pct(v - 1f)}% sooner than SAIN default (zzap = SAIN default)");
    }

    // Chances the "tactic use" slider scales, each with zzap's own value (the code default) as 100%.
    private static readonly (Func<GeneralSettings, float> Get, Action<GeneralSettings, float> Set)[] _tacticChances =
    {
        (g => g.DoorTactics.DoorModRamChance, (g, x) => g.DoorTactics.DoorModRamChance = x),
        (g => g.CloseCombat.CornerJiggleChance, (g, x) => g.CloseCombat.CornerJiggleChance = x),
        (g => g.CloseCombat.LeanSpamChance, (g, x) => g.CloseCombat.LeanSpamChance = x),
        (g => g.CloseCombat.CornerChasePrefireChance, (g, x) => g.CloseCombat.CornerChasePrefireChance = x),
        (g => g.SquadCombat.ManeuverChance, (g, x) => g.SquadCombat.ManeuverChance = x),
        (g => g.Reposition.RelocateChance, (g, x) => g.Reposition.RelocateChance = x),
        (g => g.Reposition.BaitPeekChance, (g, x) => g.Reposition.BaitPeekChance = x),
        (g => g.Reposition.FakeReloadChance, (g, x) => g.Reposition.FakeReloadChance = x),
    };

    private static void SetTacticUse(QuickPresetView v, float percent)
    {
        var defaults = new GeneralSettings();
        float factor = Math.Clamp(percent, 0f, 150f) / 100f;
        v.Global.General.DoorTactics.ChanceMultiplier = factor;
        foreach (var chance in _tacticChances)
        {
            chance.Set(v.Global.General, (float)Math.Round(Math.Min(chance.Get(defaults) * factor, 100f)));
        }
    }

    // Shown for PMCs like aim time and fire rate. An average over every type said 36% for a preset whose PMCs use 5%, because the types a
    // preset has no values for are filled in from the SAIN difficulty it is based on (66% for the hardest one).
    private static float HeadAim(QuickPresetView v)
    {
        return FirstPmc(v, s => s.Aiming.AimForHead ? s.Aiming.AimForHeadChance : 0f, 0f);
    }

    private static void SetHeadAim(QuickPresetView v, float percent)
    {
        var all = Settings(v, false).ToList();
        bool nobody = all.All(s => !s.Aiming.AimForHead);
        foreach (var s in all)
        {
            if (nobody && percent > 0f)
            {
                s.Aiming.AimForHead = true;
            }
            if (s.Aiming.AimForHead)
            {
                s.Aiming.AimForHeadChance = percent;
            }
        }
    }

    public static readonly QuickSetting[] All =
    {
        new()
        {
            Id = "aimTime", Group = "aim", Kind = QuickKind.Number, Min = 0.1f, Max = 3f, Step = 0.05f,
            ZzapValue = 0.3f, HigherIsStronger = false, UnitKo = "초", UnitEn = " s",
            Describe = (v, k) => k ? $"적을 보고 {Num(v)}초 뒤 조준을 끝내고 쏘기 시작 (zzap 0.3초)" : $"settles its aim {Num(v)} s after seeing you, then fires (zzap 0.3 s)",
            Change = Diff("초", " s", "느림", "빠름", "slower", "faster"),
            NameKo = "조준 시간 (PMC)", NameEn = "Aim time (PMC)",
            HelpKo = "PMC가 조준을 끝내는 최대 시간. 작을수록 빨리 맞힘 — 모든 PMC 종류·난이도에 같이 적용", HelpEn = "Longest time a PMC takes to settle its aim. Lower = hits sooner - written to every PMC type and difficulty",
            Get = v => FirstPmc(v, s => s.Aiming.MAX_AIM_TIME, 1f),
            Set = (v, x) => { foreach (var s in Settings(v, true)) { s.Aiming.MAX_AIM_TIME = x; } },
        },
        new()
        {
            Id = "scatter", Group = "aim", Kind = QuickKind.Number, Min = 0.1f, Max = 3f, Step = 0.05f,
            ZzapValue = 1f, HigherIsStronger = false, Describe = Scatter,
            Change = Ratio("더 퍼짐", "덜 퍼짐", "wider", "tighter", "퍼짐", "the spread"),
            NameKo = "탄 퍼짐", NameEn = "Bullet scatter",
            HelpKo = "전역 탄 퍼짐 배율. 클수록 빗나감", HelpEn = "Global scatter multiplier. Higher = more misses",
            Get = v => v.Global.Difficulty.ScatteringCoef, Set = (v, x) => v.Global.Difficulty.ScatteringCoef = x,
        },
        new()
        {
            Id = "fireRate", Group = "aim", Kind = QuickKind.Number, Min = 0.25f, Max = 3f, Step = 0.05f,
            ZzapValue = 3f, UnitKo = "배", UnitEn = "x", Describe = FireRate,
            Change = Ratio("빠름", "느림", "faster", "slower", "연사", "the fire rate"),
            NameKo = "연사 속도 (PMC)", NameEn = "Fire rate (PMC)",
            HelpKo = "PMC 발사 간격 배율(점사 길이도 같이). 클수록 빨리 쏨 — 모든 PMC 종류·난이도에 같이 적용", HelpEn = "PMC fire rate multiplier (burst length follows). Higher = faster - written to every PMC type and difficulty",
            Get = v => FirstPmc(v, s => s.Shoot.FireratMulti, 1.5f),
            Set = (v, x) => { foreach (var s in Settings(v, true)) { s.Shoot.FireratMulti = x; s.Shoot.BurstMulti = x; } },
        },
        new()
        {
            Id = "headAim", Group = "aim", Kind = QuickKind.Number, Min = 0f, Max = 100f, Step = 1f,
            ZzapValue = 5f, UnitKo = "%", UnitEn = "%",
            Describe = (v, k) => v < 0.5f
                ? (k ? "머리를 겨누지 않음 — 빗나간 탄이 맞을 수는 있음" : "never aims at the head - a stray shot can still hit it")
                : (k ? $"PMC가 조준할 때 {v:0}% 확률로 머리를 겨눔 (zzap 5%)" : $"a PMC aims at the head {v:0}% of the time (zzap 5%)"),
            Change = Diff("%p", " pts", "더", "덜", "more", "less"),
            NameKo = "머리 노리기", NameEn = "Head aiming",
            HelpKo = "봇이 몸 대신 머리를 겨눌 확률. 지금 값은 PMC 기준이고, 바꾸면 머리를 노리는 모든 봇에 같은 값이 들어감. SAIN을 쓰는 봇에만 적용", HelpEn = "Chance that a bot aims at the head instead of the body. The value shown is the PMCs'; changing it writes one value to every bot that aims at heads. Only bots that use SAIN",
            Get = HeadAim, Set = SetHeadAim,
        },
        new()
        {
            Id = "sight", Group = "sense", Kind = QuickKind.Number, Min = 0.25f, Max = 3f, Step = 0.05f,
            ZzapValue = 2f, UnitKo = "배", UnitEn = "x",
            Describe = (v, k) => (k ? "보는 거리: " : "sight range: ") + VsSain(v, k) + (k ? " (zzap 2배)" : " (zzap 2x)"),
            Change = Ratio("김", "짧음", "farther", "shorter", "거리", "the range"),
            NameKo = "시야 거리", NameEn = "Sight distance",
            HelpKo = "봇이 볼 수 있는 거리 (SAIN 기본 1, zzap 2)", HelpEn = "How far bots can see (SAIN default 1, zzap 2)",
            Get = v => v.Global.Difficulty.VisibleDistCoef, Set = (v, x) => v.Global.Difficulty.VisibleDistCoef = x,
        },
        new()
        {
            Id = "gainSight", Group = "sense", Kind = QuickKind.Number, Min = 0.2f, Max = 2f, Step = 0.05f,
            ZzapValue = 1f, Describe = Spotting,
            Change = Ratio("빨리", "늦게", "sooner", "later", "발견 속도", "the spotting speed"),
            NameKo = "발견 속도", NameEn = "Spotting speed",
            HelpKo = "보인 적을 알아채는 속도. 작을수록 늦게 발견", HelpEn = "How fast a visible enemy is noticed. Lower = later",
            Get = v => v.Global.Difficulty.GainSightCoef, Set = (v, x) => v.Global.Difficulty.GainSightCoef = x,
        },
        new()
        {
            Id = "hearing", Group = "sense", Kind = QuickKind.Number, Min = 0.2f, Max = 2f, Step = 0.05f,
            ZzapValue = 1f,
            Describe = (v, k) => (k ? "발소리·총소리를 듣는 거리: " : "hears steps and shots at ") + VsSain(v, k) + (k ? " (zzap = SAIN 기본)" : " (zzap = SAIN default)"),
            Change = Ratio("김", "짧음", "farther", "shorter", "청각 거리", "the hearing range"),
            NameKo = "듣는 거리", NameEn = "Hearing distance",
            HelpKo = "발소리·총소리를 듣는 거리", HelpEn = "How far footsteps and shots are heard",
            Get = v => v.Global.Difficulty.HearingDistanceCoef, Set = (v, x) => v.Global.Difficulty.HearingDistanceCoef = x,
        },
        new()
        {
            Id = "tactics", Group = "behavior", Kind = QuickKind.Number, Min = 0f, Max = 150f, Step = 5f,
            ZzapValue = 100f, UnitKo = "%", UnitEn = "%",
            Describe = (v, k) => v < 0.5f ? (k ? "특별한 전술을 거의 안 씀" : "hardly any special tactics")
                : v < 62f ? (k ? "가끔 씀 — 쉬움 프리셋은 50%" : "now and then - the Easy preset uses 50%")
                : v < 90f ? (k ? "보통 — 보통 프리셋은 75%" : "a moderate amount - the Normal preset uses 75%")
                : v <= 110f ? (k ? "자주 씀 — zzap 기본" : "often - zzap's default")
                : (k ? "아주 자주 씀 — 기본보다 많음" : "very often - more than zzap's default"),
            Change = Diff("%p", " pts", "더", "덜", "more", "less"),
            NameKo = "전술 사용량", NameEn = "Tactic use",
            HelpKo = "문 진입, 코너 피킹·미리 쏘기, 분대 우회, 자리 옮기기를 시도할 확률을 한꺼번에 조절. 100%가 zzap 기본이며, 하나씩 바꾸려면 '전술 (ZZAP)'에서", HelpEn = "One slider for the chance of door entries, corner peeks and prefire, squad flanks and changing position. 100% is zzap's default; set them one by one under Tactics (ZZAP)",
            Get = v => v.Global.General.DoorTactics.ChanceMultiplier * 100f, Set = SetTacticUse,
        },
        new()
        {
            Id = "talk", Group = "behavior", Kind = QuickKind.Toggle,
            ZzapValue = 1f,
            NameKo = "봇 대사", NameEn = "Bot voices",
            HelpKo = "봇이 말하고 소리치게 함. 끄면 모두 조용해짐", HelpEn = "Bots talk and shout. Off keeps all of them quiet",
            Get = v => v.Global.Talk.AllBotsTalk ? 1f : 0f, Set = (v, x) => v.Global.Talk.AllBotsTalk = On(x),
        },
    };

    /// <summary>Values left out of the quick page (they are on the full pages) but still worth a line when presets are compared.</summary>
    public static readonly QuickSetting[] More =
    {
        new()
        {
            Id = "recoil", Group = "aim", Kind = QuickKind.Number, Min = 0.01f, Max = 3f, Step = 0.05f,
            ZzapValue = 0.1f, HigherIsStronger = false, Describe = Recoil,
            Change = (v, r, k) => r <= 0.0001f ? Num(v) : (k ? $"반동 {Num(v / r)}배" : $"{Num(v / r)}x the recoil"),
            NameKo = "반동 크기", NameEn = "Recoil",
            HelpKo = "전역 반동 배율. 클수록 봇 총이 많이 튐 (zzap 0.1, 쉬움 3.0)", HelpEn = "Global recoil multiplier. Higher = bots' guns kick more (zzap 0.1, easy 3.0)",
            Get = v => v.Global.Shoot.BOT_RECOIL_COEF, Set = (v, x) => v.Global.Shoot.BOT_RECOIL_COEF = x,
        },
        new()
        {
            Id = "fov", Group = "sense", Kind = QuickKind.Number, Min = 90f, Max = 180f, Step = 5f,
            ZzapValue = 180f, UnitKo = "°", UnitEn = "°",
            Describe = (v, k) => v >= 179.5f
                ? (k ? "좌우 180°를 봄 — 바로 옆까지 (zzap 180°)" : "sees 180° - right up to its sides (zzap 180°)")
                : (k ? $"좌우 {v:0}°를 봄 — 바로 옆(어깨 너머)은 못 봄 (zzap 180°)" : $"sees {v:0}° - misses what is right beside it (zzap 180°)"),
            Change = Diff("°", "°", "넓음", "좁음", "wider", "narrower"),
            NameKo = "시야각 (도)", NameEn = "Field of view (deg)",
            HelpKo = "봇이 보는 좌우 범위 — 모든 봇 종류·난이도에 같이 적용", HelpEn = "Bots' left-right view - written to every bot type and difficulty",
            Get = v => FirstPmc(v, s => s.Core.VisibleAngle, 160f),
            Set = (v, x) => { foreach (var s in Settings(v, false)) { s.Core.VisibleAngle = x; } },
        },
        new()
        {
            Id = "ramClear", Group = "behavior", Kind = QuickKind.Number, Min = 0f, Max = 100f, Step = 5f,
            ZzapValue = 50f, UnitKo = "%", UnitEn = "%",
            Describe = (v, k) => k ? $"방에 들어갈 때 {v:0}% 확률로 문을 박차 엶 (zzap 50%)" : $"rams the door on {v:0}% of room entries (zzap 50%)",
            Change = Diff("%p", " pts", "더", "덜", "more", "less"),
            NameKo = "문 박치기 (방 진입 %)", NameEn = "Door ram (room clear %)",
            HelpKo = "방에 들어갈 때 닫힌 문을 달려서 박차 열 확률", HelpEn = "Chance to sprint-ram a closed door when clearing a room",
            Get = v => v.Global.General.DoorTactics.DoorModRamChance, Set = (v, x) => v.Global.General.DoorTactics.DoorModRamChance = x,
        },
        new()
        {
            Id = "prefire", Group = "behavior", Kind = QuickKind.Number, Min = 0f, Max = 100f, Step = 5f,
            ZzapValue = 60f, UnitKo = "%", UnitEn = "%",
            Describe = (v, k) => k ? $"코너 돌기 전 {v:0}% 확률로 미리 쏨 (zzap 60%)" : $"fires before the corner {v:0}% of the time (zzap 60%)",
            Change = Diff("%p", " pts", "더", "덜", "more", "less"),
            NameKo = "코너 프리파이어 %", NameEn = "Corner prefire %",
            HelpKo = "코너를 돌기 전에 미리 쏠 확률", HelpEn = "Chance to fire before rounding a corner",
            Get = v => v.Global.General.CloseCombat.CornerChasePrefireChance, Set = (v, x) => v.Global.General.CloseCombat.CornerChasePrefireChance = x,
        },
        new()
        {
            Id = "squadStorm", Group = "behavior", Kind = QuickKind.Toggle,
            ZzapValue = 1f,
            NameKo = "분대 일제 돌격", NameEn = "Squad storm",
            HelpKo = "적이 약해 보이면 분대가 한꺼번에 밀고 들어감", HelpEn = "The squad rushes together when the enemy looks weak",
            Get = v => v.Global.General.SquadCombat.SquadStorm ? 1f : 0f, Set = (v, x) => v.Global.General.SquadCombat.SquadStorm = On(x),
        },
    };

    public static IEnumerable<QuickSetting> Compared => All.Concat(More);

    public static QuickSetting Find(string id) => Compared.FirstOrDefault(q => q.Id == id);

    public static readonly LowSpecItem[] LowSpec =
    {
        new()
        {
            NameKo = "성능 모드 (봇 계산 주기를 늘림)", NameEn = "Performance mode (longer bot update intervals)",
            IsLowSpec = v => v.Global.General.Performance.PerformanceMode,
            Apply = v => v.Global.General.Performance.PerformanceMode = true,
            Restore = (v, r) => v.Global.General.Performance.PerformanceMode = r.Global.General.Performance.PerformanceMode,
            Off = v => v.Global.General.Performance.PerformanceMode = false,
        },
        new()
        {
            NameKo = "멀리 있는 봇끼리 시야·청각·업데이트 줄이기", NameEn = "Limit far-away bot vs bot sight / hearing / updates",
            IsLowSpec = v => v.Global.General.AILimit.LimitAIvsAIGlobal && v.Global.General.AILimit.LimitAIvsAIVision && v.Global.General.AILimit.LimitAIvsAIHearing,
            Apply = v =>
            {
                v.Global.General.AILimit.LimitAIvsAIGlobal = true;
                v.Global.General.AILimit.LimitAIvsAIVision = true;
                v.Global.General.AILimit.LimitAIvsAIHearing = true;
            },
            Restore = (v, r) =>
            {
                v.Global.General.AILimit.LimitAIvsAIGlobal = r.Global.General.AILimit.LimitAIvsAIGlobal;
                v.Global.General.AILimit.LimitAIvsAIVision = r.Global.General.AILimit.LimitAIvsAIVision;
                v.Global.General.AILimit.LimitAIvsAIHearing = r.Global.General.AILimit.LimitAIvsAIHearing;
            },
            Off = v =>
            {
                v.Global.General.AILimit.LimitAIvsAIGlobal = false;
                v.Global.General.AILimit.LimitAIvsAIVision = false;
                v.Global.General.AILimit.LimitAIvsAIHearing = false;
            },
        },
        new()
        {
            NameKo = "봇이 다른 봇 발소리 안 들음 (사람 발소리는 들음)", NameEn = "Bots ignore other bots' footsteps (players' still heard)",
            IsLowSpec = v => !v.Global.Hearing.BotsHearBotFootsteps,
            Apply = v => v.Global.Hearing.BotsHearBotFootsteps = false,
            Restore = (v, r) => v.Global.Hearing.BotsHearBotFootsteps = r.Global.Hearing.BotsHearBotFootsteps,
            Off = v => v.Global.Hearing.BotsHearBotFootsteps = true,
        },
        new()
        {
            NameKo = "봇끼리 장전·치료 소리 미끼 안 씀", NameEn = "Bots don't bait each other with reload / heal sounds",
            IsLowSpec = v => !v.Global.Hearing.BotsTakeBotBait,
            Apply = v => v.Global.Hearing.BotsTakeBotBait = false,
            Restore = (v, r) => v.Global.Hearing.BotsTakeBotBait = r.Global.Hearing.BotsTakeBotBait,
            Off = v => v.Global.Hearing.BotsTakeBotBait = true,
        },
        new()
        {
            NameKo = "조준선 자리 찾기 범위 축소", NameEn = "Smaller search for a spot with a firing line",
            IsLowSpec = v => v.Global.General.CloseCombat.HoldStepToOpenAngleMax <= 1f && v.Global.General.FreezeAmbush.PeekSpotMaxStep <= 1.5f,
            Apply = v =>
            {
                v.Global.General.CloseCombat.HoldStepToOpenAngleMax = Math.Min(v.Global.General.CloseCombat.HoldStepToOpenAngleMax, 1f);
                v.Global.General.FreezeAmbush.PeekSpotMaxStep = Math.Min(v.Global.General.FreezeAmbush.PeekSpotMaxStep, 1.5f);
            },
            Restore = (v, r) =>
            {
                v.Global.General.CloseCombat.HoldStepToOpenAngleMax = r.Global.General.CloseCombat.HoldStepToOpenAngleMax;
                v.Global.General.FreezeAmbush.PeekSpotMaxStep = r.Global.General.FreezeAmbush.PeekSpotMaxStep;
            },
            Off = v =>
            {
                v.Global.General.CloseCombat.HoldStepToOpenAngleMax = 1.5f;
                v.Global.General.FreezeAmbush.PeekSpotMaxStep = 2.5f;
            },
        },
    };

    public static int LowSpecCount(QuickPresetView v) => LowSpec.Count(i => i.IsLowSpec(v));

    public static void ApplyLowSpec(QuickPresetView v)
    {
        foreach (var item in LowSpec)
        {
            item.Apply(v);
        }
    }

    /// <summary>Puts the low-spec fields back to <paramref name="reference"/>'s values. A reference that is itself low-spec
    /// (e.g. a saved low-spec copy) gets the normal zzap values instead, so "off" really means off.</summary>
    public static void RestoreLowSpec(QuickPresetView v, QuickPresetView reference)
    {
        foreach (var item in LowSpec)
        {
            if (reference == null || item.IsLowSpec(reference))
            {
                item.Off(v);
            }
            else
            {
                item.Restore(v, reference);
            }
        }
    }
}
