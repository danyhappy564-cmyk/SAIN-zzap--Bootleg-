using EFT;
using SAIN.Components;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes;

public class SAINBotLookClass : BotBase
{
    public SAINBotLookClass(BotComponent component)
        : base(component)
    {
        LookData = new LookAllData();
    }

    public readonly LookAllData LookData;

    // This (And the methods it calls) mirrors a large part of BSG's LookSensor
    // Look at that for potential changes between versions
    public int UpdateLook(float currentTime)
    {
        var leave = BotOwner.LeaveData;
        if (leave == null || leave.LeaveComplete)
        {
            return 0;
        }

        int numUpdated = UpdateLookForEnemies(LookData, currentTime, Bot);
        UpdateLookData(LookData);
        return numUpdated;
    }

    public void UpdateLookData(LookAllData lookData)
    {
        var reports = lookData.ReportsData;
        int count = reports.Count;
        for (int i = 0; i < count; i++)
        {
            ReportAiData enemyVision = reports[i];
            BotOwner.BotsGroup.ReportAboutEnemy(enemyVision.Enemy, enemyVision.VisibleOnlyBySence, BotOwner);
            // A group report can change the pending reports.
            reports = lookData.ReportsData;
            count = reports.Count;
        }

        if (count > 0)
        {
            BotOwner.Memory.SetLastTimeSeeEnemy();
        }

        lookData.Reset();
    }

    private static int UpdateLookForEnemies(LookAllData lookAll, float currentTime, BotComponent bot)
    {
        int updated = 0;
        var lookSensor = bot.BotOwner.LookSensor;

        var transform = bot.Transform;
        Vector3 viewPosition = transform.EyePosition;
        var weaponRoot = transform.WeaponRoot;

        // Update look sensors fields since we are not calling the original botowner code that does this.
        // We should check for changes between tarkov updates.
        lookSensor._weaponRootPoint = weaponRoot;
        lookSensor._lookSensorShootPosition.UpdateShootPosition(weaponRoot);
        lookSensor.HeadPoint = viewPosition;

        lookAll.Reset();
        var enemies = bot.EnemyController.EnemiesArray;
        foreach (Enemy enemy in enemies)
        {
            if (enemy.ShallCheckLook(currentTime, out float deltaTime))
            {
#if SPT5
                // 4.1 adds this in VisionDistancePatch (GetAdditionalSensorDistance); here that call is compiled away. EFT compares
                // the distance with VisibleDist + that extra, so the extra goes on VisibleDist for the length of the check.
                float visibleDist = lookSensor.VisibleDist;
                lookSensor.VisibleDist = visibleDist + enemy.Vision._visionDistance.Value;
                try
                {
                    enemy.EnemyInfo.CheckLookEnemy(lookAll, deltaTime);
                }
                finally
                {
                    lookSensor.VisibleDist = visibleDist;
                }
#else
                enemy.EnemyInfo.CheckLookEnemy(lookAll, deltaTime);
#endif
                updated++;
            }
        }

        return updated;
    }
}
