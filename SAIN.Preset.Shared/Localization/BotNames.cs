using System;
using System.Collections.Generic;

namespace SAIN.Editor;

/// <summary>
/// The name a bot type is shown by in F6 and on the web page. Presets keep the English name they were saved with; only the display
/// changes. The key is the WildSpawnType name, which is the same in the game and in ESainWildSpawnType.
/// </summary>
public static class BotNames
{
    public static string Show(string type, string english, bool korean)
    {
        if (korean && type != null && _korean.TryGetValue(type, out string name))
        {
            return name;
        }
        // Presets saved before the spelling was fixed still carry the old one.
        return (english ?? type ?? string.Empty).Replace("Kollantay", "Kollontay");
    }

    /// <summary>Finds a bot by its Korean name, English name or type name, whatever language is on.</summary>
    public static bool Matches(string type, string english, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }
        search = search.Trim();
        return Has(Show(type, english, true), search) || Has(Show(type, english, false), search) || Has(type, search);
    }

    private static bool Has(string text, string search) => text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

    public static bool HasKorean(string type) => _korean.ContainsKey(type);

    private static readonly Dictionary<string, string> _korean = new()
    {
        { "assault", "스캐브" },
        { "assaultGroup", "스캐브 무리" },
        { "crazyAssaultEvent", "광란 스캐브 (이벤트)" },
        { "marksman", "스캐브 저격수" },
        { "cursedAssault", "저주받은 스캐브" },
        { "pmcUSEC", "USEC" },
        { "pmcBEAR", "BEAR" },
        { "bossKnight", "나이트" },
        { "followerBigPipe", "빅파이프" },
        { "followerBirdEye", "버드아이" },
        { "exUsec", "로그" },
        { "exUsecFree", "로그 (정수장 밖)" },
        { "pmcBot", "레이더" },
        { "arenaFighterEvent", "블러드하운드" },
        { "sectantPriest", "컬티스트 사제" },
        { "sectantWarrior", "컬티스트" },
        { "bossKilla", "킬라" },
        { "bossKillaAgro", "복수의 킬라" },
        { "bossBully", "레샬라" },
        { "followerBully", "레샬라 호위병" },
        { "bossBullyBlackDiv", "레샬라 (쇄빙선)" },
        { "followerBullyBlackDiv", "레샬라 호위병 (쇄빙선)" },
        { "bossKojaniy", "슈트르만" },
        { "followerKojaniy", "슈트르만 호위병" },
        { "bossTagilla", "타길라" },
        { "infectedTagilla", "좀비 타길라" },
        { "followerTagilla", "타길라 호위병" },
        { "bossTagillaAgro", "타길라의 그림자" },
        { "tagillaHelperAgro", "타길라의 그림자 호위병" },
        { "bossSanitar", "사니타르" },
        { "followerSanitar", "사니타르 호위병" },
        { "bossGluhar", "글루하" },
        { "followerGluharSnipe", "글루하 호위병 (저격)" },
        { "followerGluharScout", "글루하 호위병 (정찰)" },
        { "followerGluharSecurity", "글루하 호위병 (경비)" },
        { "followerGluharAssault", "글루하 호위병 (돌격)" },
        { "bossZryachiy", "즈랴치" },
        { "followerZryachiy", "즈랴치 호위병" },
        { "bossBoar", "카반" },
        { "followerBoar", "카반 호위병" },
        { "followerBoarClose1", "바스마치 (카반 측근)" },
        { "followerBoarClose2", "구스 (카반 측근)" },
        { "bossBoarSniper", "카반 저격수" },
        { "bossKolontay", "콜론타이" },
        { "followerKolontayAssault", "콜론타이 호위병 (돌격)" },
        { "followerKolontaySecurity", "콜론타이 호위병 (경비)" },
        { "bossPartisan", "파르티잔" },
        { "shooterBTR", "BTR 사수" },
        { "gifter", "산타" },
        { "infectedAssault", "좀비 스캐브" },
        { "infectedPmc", "좀비 PMC" },
        { "infectedCivil", "좀비 민간인" },
        { "infectedLaborant", "좀비 연구원" },
        { "infectedScreamer", "좀비 비명꾼" },
        { "civilian", "민간인" },
        { "sentry", "보초" },
        { "blackDivision", "블랙 디비전" },
        { "pmcBotBlackDiv", "블랙 디비전 레이더" },
        { "pmcBotBlackDivSeason", "블랙 디비전 레이더 (시즌)" },
        { "bossWedge", "웨지" },
        { "bossWedgeLab", "웨지 (연구소)" },
        { "followerWedgeLab", "웨지 호위병 (연구소)" },
        { "vsRF", "러시아군" },
        { "vsRFFight", "러시아군 (돌격)" },
        { "vsRFSniper", "러시아군 저격수" },
        { "peacemaker", "평화유지군 (UNTAR)" },
        { "bossScourgeEventLab", "스커지" },
        { "followerScourgeEventLab", "스커지 호위병" },
        { "bossPovadyr", "포보디르" },
        { "followerPovadyr", "포보디르 부하" },
        { "followerPovadyrPhantom", "포보디르 환영" },
    };
}
