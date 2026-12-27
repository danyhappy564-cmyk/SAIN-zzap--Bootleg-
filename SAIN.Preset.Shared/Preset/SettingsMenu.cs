using System;
using System.Collections.Generic;
using System.Linq;

namespace SAIN.Preset.Shared.Preset;

/// <summary>One entry of the settings menu: a heading with the global settings listed under it.</summary>
public sealed class SettingsGroup
{
    public string Id;
    public string Page;
    public string NameKo;
    public string NameEn;
    public string HintKo;
    public string HintEn;
    /// <summary>Setting paths from the global settings. A name covers itself and everything below it; a trailing * covers names that start with it.</summary>
    public string[] Paths;

    public string Name(bool korean) => korean ? NameKo : NameEn;

    public string Hint(bool korean) => korean ? HintKo : HintEn;
}

/// <summary>A tab above the settings menu: some of a page's groups under one word, so that a page doesn't list all of them at once.</summary>
public sealed class SettingsTopic
{
    public string Id;
    public string Page;
    public string NameKo;
    public string NameEn;
    /// <summary>Ids of the groups, in the order they are listed. Empty for the tactics page's plain switches.</summary>
    public string[] Groups;

    public string Name(bool korean) => korean ? NameKo : NameEn;
}

/// <summary>
/// Where every global setting is shown, for the web page and F6 alike (user 2026-12-26: only our own tactics on the ZZAP page,
/// everything that came from COMET / SAIN itself in the global settings, simulation and diagnostics away from normal users).
/// Only the place on screen: the saved path of a setting never changes, so old presets and share codes keep working.
/// </summary>
public static class SettingsMenu
{
    public const string PageGlobal = "global";
    public const string PageTactics = "tactics";
    public const string PageDeveloper = "developer";

    private const string CC = "General.CloseCombat.";
    private const string SC = "General.SquadCombat.";

    public static readonly SettingsGroup[] Groups =
    {
        // Global settings
        G("difficulty", "난이도 배율", "Difficulty multipliers", "모든 봇에 곱해지는 값", "Multiplied into every bot", "Difficulty"),
        G("aim", "조준·맞았을 때", "Aiming and hit reaction", "조준 속도, 맞으면 흔들림, 탄이 퍼지는 정도", "Aim speed, flinch, spread", "Aiming"),
        G("shoot", "사격·반동", "Shooting and recoil", "연사 속도, 반동, 총마다 쏘는 거리", "Fire rate, recoil, ranges per gun", "Shoot"),
        G("look", "시야·빛", "Sight and light", "시간·날씨·자세에 따라 보는 거리, 섬광, 손전등", "Sight by time, weather and pose, flashbangs, flashlights", "Look", "General.Senses.SceneLight", "General.Flashlight"),
        G("hear", "듣기", "Hearing", "소리마다 들리는 거리와 반응 시간", "Range and reaction time per sound", "Hearing"),
        G("talk", "대사", "Voice", "도발, 잡담, 분대 콜아웃", "Taunts, chatter, squad callouts", "Talk", "SquadTalk"),
        G("decide", "교전 판단", "Fight decisions", "엄폐, 수류탄, 제압, 건물 포위, 첫 발", "Cover, grenades, suppression, sieges, first shot", "Mind", "General.Cover", "General.BotsUseGrenades",
            "General.BotVsBotGrenade", "General.PmcsFightCultists", "General.RaidersFightScourge", "General.Senses.CalmFirstShot", SC + "SquadGrenadeSuppression", SC + "SquadSiege*", CC + "RecoverDroppedMagazine", CC + "MagazineRecoveryDistance",
            CC + "RepeatedPeekHold", CC + "RespectGroupRoles", CC + "IndoorRifleOverBolt"),
        G("avoid", "철수·교전 피하기", "Withdrawing and avoiding fights", "불리하거나 귀한 짐이 있을 때 물러나는 확률", "Chance to back off when losing or carrying loot", "General.ContactAvoidance"),
        G("move", "이동·문", "Movement and doors", "기울이기, 점프, 엎드리기, 관성, 문 열기", "Leaning, jumping, prone, inertia, doors", "Move", "Steering", "General.BOT_INERTIA_TOGGLE", "General.Doors"),
        G("maps", "맵별 보정", "Per-map multipliers", "맵마다 따로 곱하는 값", "Multipliers for each map", "Location"),
        G("vanilla", "게임 AI로 둘 봇", "Bots left on the game's AI", "켜면 그 묶음은 SAIN을 쓰지 않습니다", "On: that group doesn't use SAIN", "General.VanillaBots"),
        G("performance", "성능", "Performance", "멀리 있는 봇끼리의 계산 줄이기, 시체 자국 비우기", "Fewer calculations between far bots, corpse decals", "General.Performance", "General.AILimit"),
        G("extract", "탈출·전리품", "Extracting and loot", "봇이 언제 탈출하는지", "When bots leave the raid", "General.Extract", "General.LootingBots"),
        G("power", "전력 점수", "Power score", "장비를 보고 상대가 센지 재는 점수", "How gear adds up to an opponent's strength", "PowerCalc"),
        G("jokes", "장난", "Jokes", "재미로 넣은 것. 기본 꺼짐", "Just for fun. Off by default", "General.Jokes"),

        // Tactics (ZZAP): made in this fork
        T("door", "문 전술", "Door tactics", "문 앞 매복, 점프 피킹, 가짜 소리, 방 정리, 문 박차기", "Door ambush, jump peek, fake sounds, room clearing, ramming", "General.DoorTactics"),
        T("ambush", "멈춰서 기다리기", "Freeze ambush", "소리를 죽이고 다가오는 적을 기다림", "Goes quiet and waits for whoever is coming", "General.FreezeAmbush"),
        T("squad", "분대 교전", "Squad combat", "교차 사격, 엄호, 트레이드, 약한 적 돌격", "Crossfire, covering, trading, storming a weak enemy", "General.SquadCombat"),
        T("diamond", "다이아몬드 스텝", "Diamond step", "쏘면서 W/A/S/D로 짧게 움직이기", "Short W/A/S/D taps while shooting", CC + "DiamondStep*"),
        T("lean", "기울이기 사격(QEQE)", "Lean shooting (QEQE)", "쏘면서 좌우로 기울이기", "Leaning left and right while shooting", CC + "Lean*"),
        T("corner", "모서리 싸움", "Corner fights", "흔들기 피킹, 미리 조준, 모퉁이로 숨은 적 추격", "Jiggle peek, pre-aim, chasing round a corner", CC + "Corner*", CC + "HoldStep*"),
        T("close", "가까운 교전", "Close fights", "붙으면 물러서지 않기, 제압 사격 아끼기, 수류탄 판단", "Standing and fighting, saving ammo, grenade judgment", "General.CloseCombat"),
        T("choices", "사람 같은 판단", "Human-like choices", "장전·치료 때를 고르고, 겁먹고, 가끔 실수함", "Picks when to reload and heal, gets scared, makes mistakes", CC + "Utility*", CC + "Fear*", CC + "ThreatTarget*"),
        T("retreat", "도망치는 움직임", "Retreat moves", "고개 숙이고 좌우로 흔들며 달리기", "Head down, weaving, landing jumps", CC + "Retreat*", CC + "JumpAirShotChance"),
        T("weapon", "무기 바꾸기·장전", "Weapon swaps and reloads", "비면 권총, 빠른 장전, 먼 거리엔 저격총", "Pistol when empty, quick reload, long-range swap", CC + "Pistol*", CC + "QuickReload*", CC + "SniperSwap*"),
        T("reposition", "위치 바꾸기", "Reposition", "들킨 자리 떠나기, 미끼 피킹, 가짜 장전", "Leaving a spotted spot, bait peek, fake reload", "General.Reposition"),
        T("style", "내 스타일에 적응", "Adapting to you", "지난 판의 내 습관을 보고 봇이 대응", "Bots answer how you played past raids", "General.PlayerStyle"),
        T("advmove", "슬라이드·다이브", "Slides and dives", "Advanced Movement를 깔았을 때만 씀", "Only with Advanced Movement installed", "General.AdvancedMovement"),

        // Developer: hidden until "Show the developer menu" is on
        D("simlab", "시뮬레이션 랩", "Simulation lab", "봇끼리 레이드를 자동으로 돌리는 시험", "Unattended bot-only raids", "General.SimLab", "General.Performance.Sim*"),
        D("records", "기록·진단", "Records and diagnostics", "레이드 일지와 진단 기록", "Raid journals and diagnostic logs", "General.PlayerStyle.RecordKeys", "General.PlayerStyle.KeyTimeline", "General.PlayerStyle.RaidJournal",
            "General.PlayerStyle.AdaptUseTestRaids", "General.PlayerStyle.LogEveryMinutes", "General.DoorTactics.DiagnosticLogs", "General.FreezeAmbush.DiagnosticLogs", SC + "DiagnosticLogs", "General.Reposition.DiagnosticLogs"),
        D("test", "시험 스위치", "Test switches", "전술을 억지로 하게 만드는 시험용. 실제 플레이에는 끄세요", "Force tactics for testing. Keep off when playing", "General.DoorTactics.TestMode*", "General.Reposition.TestMode",
            CC + "DiamondStepTestMode", "General.AdvancedMovement.TestMode*"),
        D("debug", "디버그", "Debug", "화면 표시와 계산 기록", "On-screen drawing and calculation logs", "General.Debug"),
    };

    /// <summary>The tactics page's first tab: every tactic as one switch in plain words.</summary>
    public const string Overview = "overview";

    // User 2026-12-28 ("the pages are cluttered"): tabs by what the settings are about. The developer page is short and has none.
    public static readonly SettingsTopic[] Topics =
    {
        Topic(PageGlobal, "fight", "전투", "Fighting", "difficulty", "aim", "shoot", "decide", "avoid"),
        Topic(PageGlobal, "senses", "감각·대사", "Senses and voice", "look", "hear", "talk"),
        Topic(PageGlobal, "travel", "이동·맵", "Movement and maps", "move", "maps", "extract"),
        Topic(PageGlobal, "bots", "봇·성능", "Bots and performance", "vanilla", "performance", "power", "jokes"),
        Topic(PageTactics, Overview, "한눈에 켜고 끄기", "At a glance"),
        Topic(PageTactics, "doors", "문·모서리", "Doors and corners", "door", "ambush", "corner"),
        Topic(PageTactics, "combat", "교전", "Fights", "close", "weapon", "squad"),
        Topic(PageTactics, "motion", "움직임", "Movement", "diamond", "lean", "retreat", "reposition", "advmove"),
        Topic(PageTactics, "judgment", "판단", "Judgment", "choices", "style"),
    };

    public static IEnumerable<SettingsGroup> OnPage(string page) => Groups.Where(g => g.Page == page);

    public static IEnumerable<SettingsTopic> TopicsOn(string page) => Topics.Where(t => t.Page == page);

    public static IEnumerable<SettingsGroup> InTopic(SettingsTopic topic) => topic.Groups.Select(id => Groups.First(g => g.Id == id));

    /// <summary>The tab a group is under; the overview for its own id, null on a page without tabs.</summary>
    public static SettingsTopic TopicOf(string page, string group) =>
        Topics.FirstOrDefault(t => t.Page == page && (t.Groups.Contains(group) || (t.Id == Overview && group == Overview)));

    /// <summary>The most exact match wins, so a single setting can live on another page than the section it is saved in. Null when nothing covers it.</summary>
    public static SettingsGroup Find(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }
        lock (Found)
        {
            if (Found.TryGetValue(path, out var known))
            {
                return known;
            }
            SettingsGroup best = null;
            int length = -1;
            foreach (var group in Groups)
            {
                foreach (string rule in group.Paths)
                {
                    bool open = rule[rule.Length - 1] == '*';
                    string start = open ? rule.Substring(0, rule.Length - 1) : rule;
                    bool hit = path.StartsWith(start, StringComparison.Ordinal) && (open || path.Length == start.Length || path[start.Length] == '.');
                    if (hit && start.Length > length)
                    {
                        best = group;
                        length = start.Length;
                    }
                }
            }
            return Found[path] = best;
        }
    }

    public static string PageOf(string path) => Find(path)?.Page ?? PageGlobal;

    private static readonly Dictionary<string, SettingsGroup> Found = new(StringComparer.Ordinal);

    private static SettingsTopic Topic(string page, string id, string ko, string en, params string[] groups) => new() { Page = page, Id = id, NameKo = ko, NameEn = en, Groups = groups };

    private static SettingsGroup G(string id, string ko, string en, string hintKo, string hintEn, params string[] paths) => New(PageGlobal, id, ko, en, hintKo, hintEn, paths);

    private static SettingsGroup T(string id, string ko, string en, string hintKo, string hintEn, params string[] paths) => New(PageTactics, id, ko, en, hintKo, hintEn, paths);

    private static SettingsGroup D(string id, string ko, string en, string hintKo, string hintEn, params string[] paths) => New(PageDeveloper, id, ko, en, hintKo, hintEn, paths);

    private static SettingsGroup New(string page, string id, string ko, string en, string hintKo, string hintEn, string[] paths) =>
        new() { Page = page, Id = id, NameKo = ko, NameEn = en, HintKo = hintKo, HintEn = hintEn, Paths = paths };
}
