using System;
using System.Linq;
using SAIN.Preset.Shared.BotSettings.SAINSettings;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;

namespace SAIN.Preset.Shared.Preset;

public enum BotAiMode { Sain, PerBotVanilla, GlobalVanilla, AlwaysVanilla, ExternalVanilla }

/// <summary>Effective AI and the edit permissions both settings screens display.</summary>
public readonly struct BotAiState
{
    public BotAiMode Mode { get; }
    public string Reason { get; }
    public bool UsesVanilla => Mode != BotAiMode.Sain;
    public bool CanEditSain => Mode == BotAiMode.Sain;
    public bool CanChooseAI => Mode == BotAiMode.Sain || Mode == BotAiMode.PerBotVanilla;
    public BotAiState(BotAiMode mode, string reason = null) { Mode = mode; Reason = reason; }
}

public static class BotAiPolicy
{
    public static readonly ESainWildSpawnType[] AlwaysVanillaRoles =
    [
        ESainWildSpawnType.bossZryachiy, ESainWildSpawnType.followerZryachiy,
        ESainWildSpawnType.peacefullZryachiyEvent, ESainWildSpawnType.ravangeZryachiyEvent,
        ESainWildSpawnType.shooterBTR, ESainWildSpawnType.marksman,
        ESainWildSpawnType.infectedAssault, ESainWildSpawnType.infectedCivil,
        ESainWildSpawnType.infectedLaborant, ESainWildSpawnType.infectedPmc,
        ESainWildSpawnType.infectedScreamer, ESainWildSpawnType.civilian,
        ESainWildSpawnType.sentry, ESainWildSpawnType.assaultTutorial,
        ESainWildSpawnType.bossPovadyr, ESainWildSpawnType.followerPovadyr, ESainWildSpawnType.followerPovadyrPhantom,
    ];
    /// <summary>Why a bot type is fixed on the game's own AI, or why it starts there; null for every other type.</summary>
    public static string VanillaReason(ESainWildSpawnType role, bool korean) => role switch
    {
        ESainWildSpawnType.bossZryachiy or ESainWildSpawnType.followerZryachiy or ESainWildSpawnType.peacefullZryachiyEvent
            or ESainWildSpawnType.ravangeZryachiyEvent => korean
            ? "섬을 지키는 장거리 사격은 게임 AI가 더 정확합니다." : "The game's AI is the better long-range shot from the island.",
        ESainWildSpawnType.marksman or ESainWildSpawnType.vsRFSniper => korean
            ? "정해진 저격 자리를 지키는 봇입니다." : "Holds a fixed sniper perch.",
        ESainWildSpawnType.shooterBTR => korean ? "BTR 사수라 걸어 다니지 않습니다." : "The BTR gunner never leaves the vehicle.",
        ESainWildSpawnType.infectedAssault or ESainWildSpawnType.infectedCivil or ESainWildSpawnType.infectedLaborant
            or ESainWildSpawnType.infectedPmc or ESainWildSpawnType.infectedScreamer => korean
            ? "감염자는 엄폐와 총격전을 하지 않습니다." : "Infected don't take cover or hold a firefight.",
        ESainWildSpawnType.civilian => korean ? "싸우지 않는 민간인입니다." : "A civilian who doesn't fight.",
        ESainWildSpawnType.sentry => korean ? "초소를 지키는 역할이라 자리를 옮기면 안 됩니다." : "Has to stay at the checkpoint.",
        ESainWildSpawnType.assaultTutorial => korean ? "튜토리얼 전용 봇입니다." : "Only used in the tutorial.",
        ESainWildSpawnType.bossPovadyr or ESainWildSpawnType.followerPovadyr or ESainWildSpawnType.followerPovadyrPhantom => korean
            ? "순간 이동과 환영이 있는 전용 보스전이라 게임 AI에 맡깁니다." : "Has a boss fight of its own, with teleports and phantoms.",
        _ when RoleFactions.StartsOnGameAI(role) => korean
            ? "방 구조를 아는 전용 전투 AI가 있어 게임 AI로 시작합니다." : "Starts on the game's AI, which knows the rooms this boss fights in.",
        _ => null,
    };

    private static readonly ESainWildSpawnType[] Scavs =
    [
        ESainWildSpawnType.assault,
        ESainWildSpawnType.assaultGroup,
        ESainWildSpawnType.crazyAssaultEvent,
        ESainWildSpawnType.cursedAssault,
        ESainWildSpawnType.marksman,
    ];
    private static readonly ESainWildSpawnType[] Goons =
    [
        ESainWildSpawnType.bossKnight,
        ESainWildSpawnType.followerBigPipe,
        ESainWildSpawnType.followerBirdEye,
    ];
    private static readonly ESainWildSpawnType[] NormalBosses =
    [
        ESainWildSpawnType.bossBully,
        ESainWildSpawnType.bossGluhar,
        ESainWildSpawnType.bossKojaniy,
        ESainWildSpawnType.bossSanitar,
        ESainWildSpawnType.bossTagilla,
        ESainWildSpawnType.infectedTagilla,
        ESainWildSpawnType.bossTest,
        ESainWildSpawnType.bossKilla,
        ESainWildSpawnType.bossBoar,
        ESainWildSpawnType.bossKolontay,
        ESainWildSpawnType.bossPartisan,
        ESainWildSpawnType.bossBullyBlackDiv,
        ESainWildSpawnType.bossWedge,
        ESainWildSpawnType.bossWedgeLab,
        ESainWildSpawnType.bossScourgeEventLab,
    ];
    private static readonly ESainWildSpawnType[] NormalFollowers =
    [
        ESainWildSpawnType.followerBully,
        ESainWildSpawnType.followerGluharAssault,
        ESainWildSpawnType.followerGluharSecurity,
        ESainWildSpawnType.followerGluharScout,
        ESainWildSpawnType.followerKojaniy,
        ESainWildSpawnType.followerSanitar,
        ESainWildSpawnType.followerTagilla,
        ESainWildSpawnType.followerBoar,
        ESainWildSpawnType.followerBoarClose1,
        ESainWildSpawnType.followerBoarClose2,
        ESainWildSpawnType.followerKolontayAssault,
        ESainWildSpawnType.followerKolontaySecurity,
        ESainWildSpawnType.followerBullyBlackDiv,
        ESainWildSpawnType.followerWedgeLab,
        ESainWildSpawnType.followerScourgeEventLab,
    ];
    private static readonly ESainWildSpawnType[] LabyrinthBots =
    [
        ESainWildSpawnType.bossTagillaAgro,
        ESainWildSpawnType.bossKillaAgro,
        ESainWildSpawnType.tagillaHelperAgro,
    ];
    private static readonly ESainWildSpawnType[] SpecialBots =
    [
        ESainWildSpawnType.crazyAssaultEvent,
        ESainWildSpawnType.gifter,
    ];

    public static BotAiState Resolve(ESainWildSpawnType role, VanillaBotSettings global, SAINSettingsGroupClass group, bool externallyExcluded = false)
    {
        if (AlwaysVanillaRoles.Contains(role)) return new(BotAiMode.AlwaysVanilla);
        if (externallyExcluded) return new(BotAiMode.ExternalVanilla);
        string setting = GroupSetting(role, global);
        if (setting != null) return new(BotAiMode.GlobalVanilla, setting);
        return new(group?.UseVanillaAI == true ? BotAiMode.PerBotVanilla : BotAiMode.Sain);
    }

    public static string GroupSetting(ESainWildSpawnType role, VanillaBotSettings global)
    {
        if (global == null) return null;
        if (global.VanillaScavs && Scavs.Contains(role)) return "Vanilla Scavs";
        if (global.VanillaBosses && NormalBosses.Contains(role)) return "Vanilla Bosses";
        if (global.VanillaFollowers && NormalFollowers.Contains(role)) return "Vanilla Boss Followers";
        if (global.VanillaGoons && Goons.Contains(role)) return "Vanilla Goons";
        if (global.VanillaCultists && role.ToString().StartsWith("sectant", StringComparison.OrdinalIgnoreCase)) return "Vanilla Cultists";
        if (global.VanillaRogues && RoleFactions.Of(role) == ERoleFaction.Rogue) return "Vanilla Rogues";
        if (global.VanillaRaiders && role == ESainWildSpawnType.pmcBot) return "Vanilla Raiders";
        if (global.VanillaBloodHounds && (role == ESainWildSpawnType.arenaFighter || role == ESainWildSpawnType.arenaFighterEvent)) return "Vanilla Bloodhounds";
        if (global.VanillaLabyrinthBots && LabyrinthBots.Contains(role)) return "Vanilla Labyrinth Bots";
        if (global.VanillaSpecialBots && SpecialBots.Contains(role)) return "Vanilla Special Bots";
        return null;
    }
}
