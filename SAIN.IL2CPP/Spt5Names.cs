// SPT 5.0은 SPT.* 이름이 SPTushonka.*로 바뀜. 4.1 원본의 "using SPT.…;" 줄은 빈 네임스페이스로 살리고 전역 using으로 5.0 형식을 넣는다.
// 5.0에서 없어진 4.1 도우미(Json, RaidChangesUtil/RaidTimeUtil, Chainloader)는 같은 이름·같은 동작으로 여기 둔다 — 원본 소스는 그대로.
global using SPTushonka.Reflection.Patching;
global using SPTushonka.Common.Http;
global using SPTushonka.Common.Utils;
global using SPTushonka.Reflection.Il2Cpp;
using System.Collections.Generic;

namespace SPT.Reflection.Patching { }

namespace SPT.Common.Http { }

namespace SPT.Common.Utils
{
    /// <summary>4.1 SPT.Common.Utils.Json (spt-common.dll) as it was: plain Newtonsoft calls. SPT 5.0 dropped it (System.Text.Json inside).</summary>
    public static class Json
    {
        public static string Serialize<T>(T data) => Newtonsoft.Json.JsonConvert.SerializeObject(data);

        public static string SerializeIndented<T>(T data) => Newtonsoft.Json.JsonConvert.SerializeObject(data, Newtonsoft.Json.Formatting.Indented);

        public static T Deserialize<T>(string json) => Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json);
    }
}

namespace SPT.SinglePlayer.Utils.InRaid
{
    using Comfort.Common;
    using EFT;

    /// <summary>
    /// SPT 5.0 has no RaidChangesUtil: the late-start raid-time change is gone, so the "original" and the "new" escape time are
    /// both the game timer's session length (int.MaxValue before a raid, like 4.1's default).
    /// </summary>
    public static class RaidChangesUtil
    {
        public static int OriginalEscapeTimeSeconds
        {
            get
            {
                var timer = Singleton<AbstractGame>.Instance?.GameTimer;
                return timer == null ? int.MaxValue : GameTimerExtension.SessionSeconds(timer);
            }
        }

        public static int NewEscapeTimeSeconds => OriginalEscapeTimeSeconds;
    }

    /// <summary>4.1 RaidTimeUtil (spt-singleplayer.dll) with the same answers, over the 5.0 RaidChangesUtil above.</summary>
    public static class RaidTimeUtil
    {
        public static bool HasRaidLoaded() => Singleton<AbstractGame>.Instance?.GameTimer != null;

        public static bool HasRaidStarted() => GameTimerExtension.Started(Singleton<AbstractGame>.Instance.GameTimer);

        public static float GetRemainingRaidSeconds()
        {
            if (!HasRaidLoaded())
            {
                throw new System.InvalidOperationException("The raid-time remaining can only be calculated when a raid is in-progress");
            }
            if (!HasRaidStarted())
            {
                return RaidChangesUtil.NewEscapeTimeSeconds;
            }
            return System.Math.Min(GameTimerExtension.EscapeTimeSeconds(Singleton<AbstractGame>.Instance.GameTimer), RaidChangesUtil.NewEscapeTimeSeconds);
        }

        public static float GetRaidTimeRemainingFraction() => GetRemainingRaidSeconds() / (float)RaidChangesUtil.OriginalEscapeTimeSeconds;
    }
}

namespace BepInEx.Bootstrap
{
    /// <summary>BepInEx 5's Chainloader.PluginInfos for SAIN's "is mod X installed" checks; BepInEx 6 IL2CPP keeps them in IL2CPPChainloader.</summary>
    public static class Chainloader
    {
        public static Dictionary<string, PluginInfo> PluginInfos => BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins;
    }
}
