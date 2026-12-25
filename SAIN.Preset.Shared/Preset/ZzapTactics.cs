using System;
using SAIN.Preset.Shared.GlobalSettings;

namespace SAIN.Preset.Shared.Preset;

/// <summary>One zzap tactic as an on/off line in plain words (the ZZAP tab's "at a glance" list).</summary>
public sealed class ZzapTactic
{
    public string Id;
    /// <summary>Which heading the switch sits under on the "at a glance" page (ZzapTactics.GroupTactics / GroupSound).</summary>
    public string Group = ZzapTactics.GroupTactics;
    public string NameKo;
    public string NameEn;
    public string HelpKo;
    public string HelpEn;
    public Func<GlobalSettingsClass, bool> Get;
    public Action<GlobalSettingsClass, bool> Set;

    public string Name(bool korean) => korean ? NameKo : NameEn;

    public string Help(bool korean) => korean ? HelpKo : HelpEn;
}

/// <summary>
/// zzap (user 2026-11-04: "ZZAP settings in the global settings are too hard - make it simple: can it QEQE, does it diamond step...").
/// The global settings sections that belong to the ZZAP and Simulation tabs (F6 and web), and the main switches of the zzap
/// tactics shown first on the ZZAP tab. The switches only read and write the existing settings - nothing new is saved.
/// </summary>
public static class ZzapTactics
{
    /// <summary>GeneralSettings fields shown on the ZZAP tab instead of "Global settings (all)".</summary>
    public static readonly string[] ZzapSections = { "DoorTactics", "FreezeAmbush", "SquadCombat", "CloseCombat", "ContactAvoidance", "Senses", "Reposition", "PlayerStyle", "AdvancedMovement" };

    /// <summary>GeneralSettings fields shown on the Simulation tab.</summary>
    public static readonly string[] SimSections = { "SimLab" };

    public static bool IsZzapSection(string field) => Array.IndexOf(ZzapSections, field) >= 0;

    public static bool IsSimSection(string field) => Array.IndexOf(SimSections, field) >= 0;

    public const string GroupTactics = "tactics";
    public const string GroupSound = "sound";
    public const string GroupAdvMove = "advmove";

    public static string GroupName(string group, bool korean) => group == GroupSound
        ? (korean ? "소리·대사 고침" : "Sound and voice fixes")
        : group == GroupAdvMove
        ? (korean ? "슬라이딩·다이빙 (Advanced Movement 필요)" : "Slides and dives (needs Advanced Movement)")
        : (korean ? "전술" : "Tactics");

    public const string TabAll = "all";
    public const string TabZzap = "zzap";
    public const string TabSim = "sim";

    /// <summary>Which tab a setting belongs to, by its path from the global settings ("General.DoorTactics.Enabled" -> zzap). The list is <see cref="SettingsMenu"/>.</summary>
    public static string TabOf(string globalPath) => SettingsMenu.PageOf(globalPath) switch
    {
        SettingsMenu.PageTactics => TabZzap,
        SettingsMenu.PageDeveloper => TabSim,
        _ => TabAll,
    };

    // Switches whose settings are on the global page (they came with the original mod or COMET, or are about sound).
    private static readonly string[] _onGlobal = { "withdraw", "calmshot", "scenelight" };

    /// <summary>The page whose "at a glance" list shows this switch (SettingsMenu.PageTactics / PageGlobal).</summary>
    public static string PageOf(ZzapTactic tactic) => tactic.Group == GroupSound || Array.IndexOf(_onGlobal, tactic.Id) >= 0 ? SettingsMenu.PageGlobal : SettingsMenu.PageTactics;

    public static readonly ZzapTactic[] All =
    {
        new()
        {
            Id = "door", NameKo = "문 전술", NameEn = "Door tactics",
            HelpKo = "문 앞 매복·점프 피킹·가짜 수류탄·방 정리·문 박차기", HelpEn = "Door ambush, jump peek, fake grenade, room clearing, door ramming",
            Get = g => g.General.DoorTactics.Enabled, Set = (g, v) => g.General.DoorTactics.Enabled = v,
        },
        new()
        {
            Id = "squad", NameKo = "분대 교전", NameEn = "Squad combat",
            HelpKo = "교차 사격·동료 엄호·트레이드·분대 돌격", HelpEn = "Crossfire, covering a mate, trading, squad storm",
            Get = g => g.General.SquadCombat.Enabled, Set = (g, v) => g.General.SquadCombat.Enabled = v,
        },
        new()
        {
            Id = "reposition", NameKo = "위치 바꾸기", NameEn = "Reposition",
            HelpKo = "들킨 자리에서 옮기기·미끼 피킹·가짜 장전", HelpEn = "Leave a spotted spot, bait peek, fake reload",
            Get = g => g.General.Reposition.Enabled, Set = (g, v) => g.General.Reposition.Enabled = v,
        },
        new()
        {
            Id = "diamond", NameKo = "다이아몬드 스텝", NameEn = "Diamond step",
            HelpKo = "쏘면서 W/A/S/D로 짧게 춤추듯 움직이기", HelpEn = "Short W/A/S/D taps while shooting",
            Get = g => g.General.CloseCombat.DiamondStep, Set = (g, v) => g.General.CloseCombat.DiamondStep = v,
        },
        new()
        {
            Id = "qeqe", NameKo = "QEQE 기울이기 사격", NameEn = "QEQE lean shooting",
            HelpKo = "쏘면서 Q/E로 좌우 기울이기 (다이아몬드 스텝과 따로도, 같이도)", HelpEn = "Q/E leaning while shooting (on its own or with the diamond step)",
            Get = g => g.General.CloseCombat.LeanSpam, Set = (g, v) => g.General.CloseCombat.LeanSpam = v,
        },
        new()
        {
            Id = "jiggle", NameKo = "모서리 흔들기 피킹", NameEn = "Corner jiggle peek",
            HelpKo = "모서리·문틀에서 나왔다 숨었다 하며 쏘기", HelpEn = "Peek in and out from a corner or door frame",
            Get = g => g.General.CloseCombat.CornerJiggle, Set = (g, v) => g.General.CloseCombat.CornerJiggle = v,
        },
        new()
        {
            Id = "closefight", NameKo = "붙으면 엄폐 대신 싸우기", NameEn = "Fight close instead of cover",
            HelpKo = "가까운 적이 보이면 엄폐물로 걸어가지 않고 계속 쏨", HelpEn = "A close visible enemy is fought, not walked away from",
            Get = g => g.General.CloseCombat.CloseFight, Set = (g, v) => g.General.CloseCombat.CloseFight = v,
        },
        new()
        {
            Id = "chase", NameKo = "모서리 추격", NameEn = "Corner chase",
            HelpKo = "가까운 모서리로 숨은 적을 바로 쫓아감", HelpEn = "Chase an enemy who just broke sight around a close corner",
            Get = g => g.General.CloseCombat.CornerChase, Set = (g, v) => g.General.CloseCombat.CornerChase = v,
        },
        new()
        {
            Id = "pistol", NameKo = "탄 떨어지면 권총", NameEn = "Pistol when empty",
            HelpKo = "가까운 교전 중 탄창이 비면 장전 대신 권총", HelpEn = "Draw the pistol instead of reloading in a close fight",
            Get = g => g.General.CloseCombat.PistolSwap, Set = (g, v) => g.General.CloseCombat.PistolSwap = v,
        },
        new()
        {
            Id = "quickreload", NameKo = "빠른 장전", NameEn = "Quick reload",
            HelpKo = "교전 중엔 탄창을 버리고 빠르게 장전 (R 두 번)", HelpEn = "Drop the magazine and reload fast in a fight (double R)",
            Get = g => g.General.CloseCombat.QuickReload, Set = (g, v) => g.General.CloseCombat.QuickReload = v,
        },
        new()
        {
            Id = "mistakes", NameKo = "사람 같은 실수", NameEn = "Human mistakes",
            HelpKo = "가끔 최선이 아닌 두 번째 선택 (성격별 확률)", HelpEn = "Now and then the second best choice (by personality)",
            Get = g => g.General.CloseCombat.UtilityMistakes, Set = (g, v) => g.General.CloseCombat.UtilityMistakes = v,
        },
        new()
        {
            Id = "fear", NameKo = "두려움", NameEn = "Fear",
            HelpKo = "다치거나 밀리면 겁먹고 조심함 (성격별)", HelpEn = "Hurt or outgunned bots get careful (by personality)",
            Get = g => g.General.CloseCombat.Fear, Set = (g, v) => g.General.CloseCombat.Fear = v,
        },
        new()
        {
            Id = "adapt", NameKo = "내 플레이 스타일에 적응", NameEn = "Adapt to my play style",
            HelpKo = "지난 판의 내 스타일(돌격·존버 등)에 맞춰 봇이 대응", HelpEn = "Bots answer your style from past raids (rushing, camping...)",
            Get = g => g.General.PlayerStyle.AdaptEnabled, Set = (g, v) => g.General.PlayerStyle.AdaptEnabled = v,
        },
        new()
        {
            Id = "skipscavs", NameKo = "스캐브는 근접전 zzap 제외", NameEn = "Scavs skip close-combat zzap",
            HelpKo = "켜면 스캐브는 위 근접전 행동 대신 기본 행동 (봇 종류별로 따로 바꿀 수 있음)", HelpEn = "On: scavs keep the default behaviour instead of the close-combat moves (can be changed per bot type)",
            Get = g => g.General.CloseCombat.PmcOnly, Set = (g, v) => g.General.CloseCombat.PmcOnly = v,
        },
        new()
        {
            Id = "withdraw", NameKo = "불리하면 철수", NameEn = "Withdraw after a setback",
            HelpKo = "분대원 사망·수적 열세·탄 부족이면 성격별 확률로 엄폐까지 물러남", HelpEn = "Squadmate down, outnumbered or low on ammo: falls back to cover, by personality",
            Get = g => g.General.ContactAvoidance.Withdraw, Set = (g, v) => g.General.ContactAvoidance.Withdraw = v,
        },
        new()
        {
            Id = "calmshot", NameKo = "첫 발 침착하게", NameEn = "Calm first shot",
            HelpKo = "이쪽을 못 본 봇에게는 1~2초 조준을 가다듬고 첫 발 (플레이어에게는 안 씀)", HelpEn = "Steadies its aim for 1-2 s before the first shot at a bot that has not noticed it (never at players)",
            Get = g => g.General.Senses.CalmFirstShot, Set = (g, v) => g.General.Senses.CalmFirstShot = v,
        },
        new()
        {
            Id = "scenelight", NameKo = "어두운 곳은 늦게 알아챔", NameEn = "Darkness slows first contact",
            HelpKo = "그 자리의 조명과 햇빛을 재서 처음 알아채는 시간을 최대 35% 늘림. 기본 꺼짐", HelpEn = "Measures lamps and sun at the spot: up to 35% longer to first notice someone. Off by default",
            Get = g => g.General.Senses.SceneLight, Set = (g, v) => g.General.Senses.SceneLight = v,
        },
        new()
        {
            Id = "doorleaf", NameKo = "열린 문짝 돌아가기", NameEn = "Step around open door leaves",
            HelpKo = "문짝에 막힌 봇이 끝을 돌아서 지나가고, 두 번 실패하면 문을 닫음", HelpEn = "A bot stuck on an open leaf walks round it, and shuts it after two tries",
            Get = g => g.General.DoorTactics.WalkRoundOpenLeaves, Set = (g, v) => g.General.DoorTactics.WalkRoundOpenLeaves = v,
        },
        new()
        {
            Id = "talkfix", Group = GroupSound, NameKo = "대사 설정 적용 (고침)", NameEn = "Apply talk settings (fix)",
            HelpKo = "켜면 봇이 도발·분대 대사 설정을 따름. 끄면 원본처럼 모든 성격이 같게 도발 (새로 나오는 봇부터 적용)", HelpEn = "On: bots follow their taunt and squad talk settings. Off: as in original SAIN, every personality taunts alike (bots spawned after the change)",
            Get = g => g.Talk.ApplyTalkSettings, Set = (g, v) => g.Talk.ApplyTalkSettings = v,
        },
        new()
        {
            Id = "allvoice", Group = GroupSound, NameKo = "봇 말하기", NameEn = "Bots can talk",
            HelpKo = "끄면 어떤 봇도 말하지 않음 (숨소리·신음·사망 소리는 남음)", HelpEn = "Off: no bot says anything (breathing, pain and death sounds stay)",
            Get = g => g.Talk.AllBotsTalk, Set = (g, v) => g.Talk.AllBotsTalk = v,
        },
        new()
        {
            Id = "taunts", Group = GroupSound, NameKo = "도발·되받아치기", NameEn = "Taunts and yelling back",
            HelpKo = "끄면 적에게 소리치지 않음. 켜면 성격별 설정을 따름", HelpEn = "Off: bots don't yell at enemies. On: each personality's settings decide",
            Get = g => g.Talk.AllBotsTaunt, Set = (g, v) => g.Talk.AllBotsTaunt = v,
        },
        new()
        {
            Id = "pmcsquad", Group = GroupSound, NameKo = "PMC 분대 대사", NameEn = "PMC squad callouts",
            HelpKo = "PMC끼리 \"적이다!\" \"장전 중!\" 같은 콜아웃", HelpEn = "PMC squadmates calling out contact, reloading and so on",
            Get = g => g.General.SquadCombat.PmcSquadVoiceCallouts, Set = (g, v) => g.General.SquadCombat.PmcSquadVoiceCallouts = v,
        },
        new()
        {
            Id = "othersquad", Group = GroupSound, NameKo = "스캐브·보스 분대 대사", NameEn = "Scav and boss squad callouts",
            HelpKo = "스캐브·레이더·로그·보스·호위병끼리 하는 콜아웃", HelpEn = "Scavs, raiders, rogues, bosses and guards calling out to each other",
            Get = g => g.SquadTalk.NonPmcSquadCallouts, Set = (g, v) => g.SquadTalk.NonPmcSquadCallouts = v,
        },
        new()
        {
            Id = "pmcchat", Group = GroupSound, NameKo = "PMC 평상시 잡담", NameEn = "PMC idle chatter",
            HelpKo = "싸움이 없을 때 PMC끼리 떠듦 (위치가 드러남)", HelpEn = "PMCs chat when not fighting (gives away their position)",
            Get = g => g.Talk.TalkativePMCs, Set = (g, v) => g.Talk.TalkativePMCs = v,
        },
        new()
        {
            Id = "scavchat", Group = GroupSound, NameKo = "스캐브 평상시 잡담", NameEn = "Scav idle chatter",
            HelpKo = "싸움이 없을 때 스캐브끼리 떠듦 (위치가 드러남)", HelpEn = "Scavs chat when not fighting (gives away their position)",
            Get = g => g.Talk.TalkativeScavs, Set = (g, v) => g.Talk.TalkativeScavs = v,
        },
        new()
        {
            Id = "pain", Group = GroupSound, NameKo = "맞을 때 신음", NameEn = "Pain voice when hit",
            HelpKo = "맞을 때마다 신음·\"맞았다!\" (사망 소리는 항상 남)", HelpEn = "A groan or \"I'm hit\" on every hit (death sounds always stay)",
            Get = g => g.Talk.BotPainVoiceOnHit, Set = (g, v) => g.Talk.BotPainVoiceOnHit = v,
        },
        new()
        {
            Id = "fakedeath", Group = GroupSound, NameKo = "죽은 척 비명", NameEn = "Fake death scream",
            HelpKo = "많이 다친 봇(다칠 때마다 한 번 확률)이나 수류탄 근처 봇이 죽은 척 비명을 지름 (성격 설정을 따름). 끄면 진짜 사망 때만 남", HelpEn = "A badly hurt bot (one chance per wound) or one near a grenade blast may fake a death scream (by personality). Off: only real deaths",
            Get = g => g.Talk.FakeDeathVoice, Set = (g, v) => g.Talk.FakeDeathVoice = v,
        },
        new()
        {
            Id = "vanillavoice", Group = GroupSound, NameKo = "게임 원래 대사로 되돌리기", NameEn = "Back to the game's own voice lines",
            HelpKo = "켜면 위 대사 설정이 모두 무시되고 게임 대사가 전부 나와 더 시끄러움", HelpEn = "On: the talk settings above stop applying and all the game's lines come back, so bots get louder",
            Get = g => g.Talk.DisableBotTalkPatching, Set = (g, v) => g.Talk.DisableBotTalkPatching = v,
        },
        new()
        {
            Id = "footsteps", Group = GroupSound, NameKo = "봇끼리 발소리 듣기", NameEn = "Bots hear bots' footsteps",
            HelpKo = "끄면 원본처럼 봇의 움직임 소리를 다른 봇이 듣지 못함", HelpEn = "Off: as in original SAIN, bots don't hear other bots move",
            Get = g => g.Hearing.BotsHearBotFootsteps, Set = (g, v) => g.Hearing.BotsHearBotFootsteps = v,
        },
        new()
        {
            Id = "bait", Group = GroupSound, NameKo = "봇끼리 미끼 소리에 낚임", NameEn = "Bots take bots' sound bait",
            HelpKo = "다른 봇의 장전·치료·수류탄 소리를 빈틈으로 보고 돌진. 끄면 사람 소리만 해당", HelpEn = "Another bot's reload, heal or grenade sound counts as a moment to rush. Off: only a human's sounds count",
            Get = g => g.Hearing.BotsTakeBotBait, Set = (g, v) => g.Hearing.BotsTakeBotBait = v,
        },
        new()
        {
            Id = "amdive", Group = GroupAdvMove, NameKo = "수류탄 다이브 (Advanced Movement 필요)", NameEn = "Grenade dive (needs Advanced Movement)",
            HelpKo = "피하지 못할 수류탄에 엎드리는 대신 몸을 날려 피함 — Sage의 Advanced Movement를 깔았을 때만, 없으면 아무 변화 없음",
            HelpEn = "Dives away from a grenade it can't outrun instead of just dropping prone - only with Sage's Advanced Movement installed, nothing changes without it",
            Get = g => g.General.AdvancedMovement.GrenadeDive, Set = (g, v) => g.General.AdvancedMovement.GrenadeDive = v,
        },
        new()
        {
            Id = "amslide", Group = GroupAdvMove, NameKo = "엄폐 슬라이드 (Advanced Movement 필요)", NameEn = "Cover slide (needs Advanced Movement)",
            HelpKo = "총 맞으며 엄폐로 달릴 때 마지막 몇 m를 미끄러져 들어감 — Sage의 Advanced Movement를 깔았을 때만, 없으면 아무 변화 없음",
            HelpEn = "Sprinting to cover under fire, slides the last meters in - only with Sage's Advanced Movement installed, nothing changes without it",
            Get = g => g.General.AdvancedMovement.CoverSlide, Set = (g, v) => g.General.AdvancedMovement.CoverSlide = v,
        },
        new()
        {
            Id = "amrush", Group = GroupAdvMove, NameKo = "돌격 슬라이드 (Advanced Movement 필요)", NameEn = "Rush slide (needs Advanced Movement)",
            HelpKo = "공격적인 봇이 돌격하다 적이 보이면 적 쪽으로 미끄러지며 지향 사격",
            HelpEn = "An aggressive bot rushing in slides at the enemy it just saw, firing from the hip",
            Get = g => g.General.AdvancedMovement.RushSlide, Set = (g, v) => g.General.AdvancedMovement.RushSlide = v,
        },
        new()
        {
            Id = "amretreat", Group = GroupAdvMove, NameKo = "도주 슬라이드 (Advanced Movement 필요)", NameEn = "Retreat slide (needs Advanced Movement)",
            HelpKo = "총 맞으며 도망칠 때 좌우로 번갈아 미끄러짐(와리가리)",
            HelpEn = "Running away under fire, slides left and right in turn (zig-zag)",
            Get = g => g.General.AdvancedMovement.RetreatSlide, Set = (g, v) => g.General.AdvancedMovement.RetreatSlide = v,
        },
        new()
        {
            Id = "amdesperate", Group = GroupAdvMove, NameKo = "급박 다이브 (Advanced Movement 필요)", NameEn = "Desperate dive (needs Advanced Movement)",
            HelpKo = "빈사이거나 연달아 맞으며 엄폐로 뛸 때, 적 시야 밖으로 몸을 날려 엎드림",
            HelpEn = "Badly hurt or taking hits on the run to cover, dives out of the enemy's sight and goes prone",
            Get = g => g.General.AdvancedMovement.DesperateDive, Set = (g, v) => g.General.AdvancedMovement.DesperateDive = v,
        },
        new()
        {
            Id = "am_pmc", Group = GroupAdvMove, NameKo = "PMC", NameEn = "PMCs",
            HelpKo = "USEC·BEAR 봇", HelpEn = "USEC / BEAR bots",
            Get = g => g.General.AdvancedMovement.AllowPmc, Set = (g, v) => g.General.AdvancedMovement.AllowPmc = v,
        },
        new()
        {
            Id = "am_scav", Group = GroupAdvMove, NameKo = "스캐브", NameEn = "Scavs",
            HelpKo = "일반 스캐브 봇", HelpEn = "Regular Scav bots",
            Get = g => g.General.AdvancedMovement.AllowScav, Set = (g, v) => g.General.AdvancedMovement.AllowScav = v,
        },
        new()
        {
            Id = "am_raider", Group = GroupAdvMove, NameKo = "레이더", NameEn = "Raiders",
            HelpKo = "레이더 봇", HelpEn = "Raider bots",
            Get = g => g.General.AdvancedMovement.AllowRaider, Set = (g, v) => g.General.AdvancedMovement.AllowRaider = v,
        },
        new()
        {
            Id = "am_rogue", Group = GroupAdvMove, NameKo = "로그", NameEn = "Rogues",
            HelpKo = "로그 봇", HelpEn = "Rogue bots",
            Get = g => g.General.AdvancedMovement.AllowRogue, Set = (g, v) => g.General.AdvancedMovement.AllowRogue = v,
        },
        new()
        {
            Id = "am_follower", Group = GroupAdvMove, NameKo = "보스 호위병", NameEn = "Boss guards",
            HelpKo = "보스 호위병·부하", HelpEn = "Boss followers and guards",
            Get = g => g.General.AdvancedMovement.AllowFollowers, Set = (g, v) => g.General.AdvancedMovement.AllowFollowers = v,
        },
        new()
        {
            Id = "am_boss", Group = GroupAdvMove, NameKo = "보스", NameEn = "Bosses",
            HelpKo = "기본 꺼짐. 킬라·타길라는 전용 동작이 있어 켜도 안 함", HelpEn = "Off by default. Killa and Tagilla never do - own moves",
            Get = g => g.General.AdvancedMovement.AllowBosses, Set = (g, v) => g.General.AdvancedMovement.AllowBosses = v,
        },
        new()
        {
            Id = "am_cultist", Group = GroupAdvMove, NameKo = "컬티스트", NameEn = "Cultists",
            HelpKo = "기본 꺼짐", HelpEn = "Off by default",
            Get = g => g.General.AdvancedMovement.AllowCultists, Set = (g, v) => g.General.AdvancedMovement.AllowCultists = v,
        },
        new()
        {
            Id = "am_other", Group = GroupAdvMove, NameKo = "그 밖의 특수 봇", NameEn = "Other special bots",
            HelpKo = "기본 꺼짐. 산타·아레나·광란 스캐브 등. 감염자(좀비·좀비 타길라)는 켜도 안 함", HelpEn = "Off by default. Santa, arena, crazy Scavs... Infected (zombies, zombie Tagilla) never do",
            Get = g => g.General.AdvancedMovement.AllowOtherSpecial, Set = (g, v) => g.General.AdvancedMovement.AllowOtherSpecial = v,
        },
    };
}
