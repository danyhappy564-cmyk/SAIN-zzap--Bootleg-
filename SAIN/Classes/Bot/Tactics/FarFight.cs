using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap 1.1.3 (idea from SAIN 5.0.0-rc4 by Chazut): two bots fighting each other far from every human player do not start door, squad or
/// reposition tactics, whose door, path and cover searches nobody can see. Shooting, cover, search, healing and grenades stay as they are,
/// and so do sight and hearing. Only asked when a tactic would start: one that is running always finishes, so a bot at the edge of the
/// range does not drop it halfway.
/// </summary>
internal static class FarFight
{
    /// <summary>True = do not start. A bot that knows a human enemy always reads AILimitSetting.None (SAINAILimit).</summary>
    public static bool SkipStart(BotComponent bot, Enemy enemy, string tactic)
    {
        if (enemy == null || !enemy.IsAI || GlobalSettingsClass.Instance?.General?.AILimit?.SkipTacticsFarFromPlayers != true)
        {
            return false;
        }
        var limit = bot.AILimit;
        if (limit == null || limit.CurrentAILimit == AILimitSetting.None)
        {
            return false;
        }
        if (TacticDiagnostics.CountOn)
        {
            TacticDiagnostics.Count($"far.skip.{tactic}");
        }
        return true;
    }
}
