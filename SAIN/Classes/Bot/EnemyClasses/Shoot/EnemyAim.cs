using SAIN.Helpers;
using SAIN.Preset.Shared.GlobalSettings.Categories;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

// todo: set maxing aiming upgrade by time depending on weapon class and attachments,
// set bots who use boltys to take longe to aim, but be much more accurate
// setting each weapon class to have its own "base time to aim" would be good too
public class EnemyAim : EnemyBase
{
    private const float CALC_SCATTER_FREQ = 0.025f;
    private const float CALC_SCATTER_FREQ_AI = 0.1f;

    public EnemyAim(EnemyData enemyData)
        : base(enemyData, enemyData.Enemy.Bot) { }

    public float AimAndScatterMultiplier
    {
        get
        {
            if (_getModTime < Time.time)
            {
                _getModTime = Time.time + (Enemy.IsAI ? CALC_SCATTER_FREQ_AI : CALC_SCATTER_FREQ);
                _modifier = PoseFactor * VisibilityFactor * OpticFactor * InjuryFactor * VelocityFactor;
            }
            return _modifier;
        }
    }

    private float _modifier = 1;
    private float _getModTime;

    private float InjuryFactor
    {
        // zzap (SAIN 5.0.0 RC5.2): this is a penalty of 1 or more and the aim time is divided by it, so hurt arms made a bot aim faster.
        get { return CombatModifiers.InjuryAim(Bot.Info.WeaponInfo.Recoil.ArmInjuryModifier); }
    }

    private static AimSettings AimSettings
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.Aiming; }
    }

    private float OpticFactor
    {
        get
        {
            var weapon = Enemy.Bot.PlayerComponent.Equipment.CurrentWeaponInfo;
            if (weapon == null)
            {
                return 1f;
            }

            float enemyDistance = Enemy.RealDistance;

            if (weapon.HasOptic)
            {
                if (enemyDistance >= AimSettings.OpticFarDistance)
                {
                    return AimSettings.OpticFarMulti;
                }
                else if (enemyDistance <= AimSettings.OpticCloseDistance)
                {
                    return AimSettings.OpticCloseMulti;
                }
            }

            if (weapon.HasRedDot)
            {
                if (enemyDistance <= AimSettings.RedDotCloseDistance)
                {
                    return AimSettings.RedDotCloseMulti;
                }
                else if (enemyDistance >= AimSettings.RedDotFarDistance)
                {
                    return AimSettings.RedDotFarMulti;
                }
            }

            if (!weapon.HasRedDot && !weapon.HasOptic)
            {
                float min = AimSettings.IronSightScaleDistanceStart;
                if (enemyDistance < min)
                {
                    return 1f;
                }

                float multi = AimSettings.IronSightFarMulti;
                float max = AimSettings.IronSightScaleDistanceEnd;
                if (enemyDistance > max)
                {
                    return multi;
                }
                float num = max - min;
                float num2 = enemyDistance - min;
                float scaled = 1f - num2 / num;
                float result = Mathf.Lerp(multi, 1f, scaled);
                //Logger.LogInfo($"{result} : Dist: {enemyDistance}");
                return result;
            }
            return 1f;
        }
    }

    private float PoseFactor
    {
        get
        {
            // zzap (SAIN 5.0.0 RC5.2): the bot's own stance, as the setting says, not the target's.
            return CombatModifiers.PoseAim(Player.IsInPronePose, Player.PoseLevel, AimSettings.ScatterMulti_Prone, AimSettings.ScatterMulti_PoseLevel);
        }
    }

    private float VisibilityFactor
    {
        get
        {
            if (_checkVisTime < Time.time)
            {
                _checkVisTime = Time.time + _checkVisFreq;
                _visFactor = CalcVisFactor();
            }
            return _visFactor;
        }
    }

    private float VelocityFactor
    {
        get
        {
            // zzap Rebuild (SAIN rc2 9342ca02): Enemy.Player is the bot itself
            if (EnemyPlayer.IsSprintEnabled)
            {
                return AimSettings.EnemySprintingScatterMulti;
            }
            return Mathf.Lerp(
                AimSettings.EnemyVelocityMaxDebuff,
                AimSettings.EnemyVelocityMaxBuff,
                1f - Enemy.EnemyTransform.VelocityData.VelocityMagnitudeNormal
            );
        }
    }

    private float CalcVisFactor()
    {
        var parts = Enemy.Vision.EnemyParts.PartsArray;
        if (parts.Length == 0)
        {
            return 1f;
        }

        int visCount = 0;
        foreach (var part in parts)
        {
            if (part.CanBeSeen)
            {
                visCount++;
            }
        }

        return Mathf.Lerp(1f, AimSettings.ScatterMulti_PartVis, (float)visCount / parts.Length);
    }

    private float _visFactor;
    private float _checkVisTime;
    private float _checkVisFreq = 0.1f;
}
