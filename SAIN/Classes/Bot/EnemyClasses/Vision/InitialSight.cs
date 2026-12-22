namespace SAIN.SAINComponent.Classes.EnemyClasses;

/// <summary>
/// RC2 fix (0e7bc6c2) adapted for zzap. The old look clock credited only part of the time an enemy stood in view, less at
/// higher frame rates (60 fps: about 31% for a new enemy, 51% for the bot's current one; 144 fps: 21% / 33%), and every zzap
/// value was tuned on top of that. EnemyLookClock now credits all of it, so these rates keep the 60 fps feel at any frame
/// rate, for every role (RC2: PMCs only). Scale the rate, never the elapsed time.
/// </summary>
internal static class InitialSight
{
    internal const float UnawareRate = 0.35f;
    internal const float AlertedRate = 0.5f;

    internal static float AdjustDelay(float delay, bool alerted)
    {
        return delay / (alerted ? AlertedRate : UnawareRate);
    }
}
