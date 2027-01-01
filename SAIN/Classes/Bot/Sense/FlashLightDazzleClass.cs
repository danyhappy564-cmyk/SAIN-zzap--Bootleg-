using EFT;
using SAIN.Components;
using SAIN.Helpers;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Sense;

public class FlashLightDazzleClass : BotBase
{
    private TemporaryStatModifiers Modifiers = new(1f, 1f, 1f, 1f, 1f);

    public FlashLightDazzleClass(BotComponent owner)
        : base(owner) { }

    public void CheckIfDazzleApplied(Enemy enemy)
    {
        if (enemy?.CheckValid() == true && enemy.IsVisible)
        {
            // If modifier is already applied, don't re-apply it
            if (Modifiers.Modifiers.IsApplyed)
            {
                return;
            }

            FlashLightClass flashlight = enemy?.EnemyPlayerComponent?.Flashlight;
            if (flashlight != null)
            {
                bool usingNVGs = BotOwner.NightVision.UsingNow;
                if ((flashlight.WhiteLight || (usingNVGs && flashlight.IRLight)) && EnemyWithFlashlight(enemy))
                {
                    return;
                }
                else if ((flashlight.Laser || (usingNVGs && flashlight.IRLaser)) && EnemyWithLaser(enemy))
                {
                    return;
                }
            }
        }
        base.ManualUpdate();
    }

    private bool EnemyWithFlashlight(Enemy enemy)
    {
        float dist = enemy.RealDistance;
        if (dist < 80f && FlashlightVisionCheck(enemy.EnemyPlayer))
        {
            if (LineOfSightClear(enemy))
            {
                float gainSight = 1.33f;
                ApplyDazzle(GetDazzleStrength(enemy), gainSight);
            }
            return true;
        }
        return false;
    }

    private bool LineOfSightClear(Enemy enemy)
    {
        Vector3 botPos = BotOwner.MyHead.position;
        Vector3 weaponRoot = enemy.EnemyPlayer.WeaponRoot.position;
        Vector3 toBot = botPos - weaponRoot;
        return !Physics.Raycast(weaponRoot, toBot.normalized, toBot.magnitude, LayersMaskController.HighPolyWithTerrainMask);
    }

    /// <summary>
    /// Applies dazzle to the enemy if they are within the Max dazzle range and the raycast between the BotOwner and the enemy is not blocked.
    /// </summary>
    private bool EnemyWithLaser(Enemy enemy)
    {
        float dist = enemy.RealDistance;
        if (dist < 100f && LaserVisionCheck(enemy.EnemyPlayer))
        {
            if (LineOfSightClear(enemy))
            {
                float gainSight = 1.33f;
                ApplyDazzle(GetDazzleStrength(enemy), gainSight);
            }
            return true;
        }
        return false;
    }

    private static float MaxDazzleRange
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.General.Flashlight.MaxDazzleRange; }
    }

    private static float Effectiveness
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.General.Flashlight.DazzleEffectiveness; }
    }

    /// <summary>
    /// zzap (from SAIN 5.0.0 RC5.2, MIT): strength 1 is a light in the face, 0 is too far away to dazzle. Before, every light within 80 m
    /// worked at full strength, and a low Dazzle Effectiveness made a dazzled bot aim better.
    /// </summary>
    private void ApplyDazzle(float strength, float gainSightModif)
    {
        float coef = CombatModifiers.DazzleCoef(strength, Effectiveness);
        Modifiers.Modifiers.PrecicingSpeedCoef = coef;
        Modifiers.Modifiers.AccuratySpeedCoef = coef;
        Modifiers.Modifiers.RuntimeVisionEffectK = gainSightModif;
        Modifiers.Modifiers.ScatteringCoef = CombatModifiers.DazzleCoef(strength, Effectiveness * 3f);
        Modifiers.Modifiers.PriorityScatteringCoef = coef;

        BotOwner.Settings.Current.Apply(Modifiers.Modifiers, 0.1f);
    }

    private bool FlashlightVisionCheck(IPlayer person)
    {
        float flashAngle = 0.9770526f;
        return EnemyLookAtMe(person, flashAngle);
    }

    private bool LaserVisionCheck(IPlayer person)
    {
        float laserAngle = 0.990f;
        return EnemyLookAtMe(person, laserAngle);
    }

    private bool EnemyLookAtMe(IPlayer person, float num)
    {
        Vector3 position = BotOwner.MyHead.position;
        Vector3 weaponRoot = person.WeaponRoot.position;
        bool enemylookatme = Vector.IsAngLessNormalized(Vector.NormalizeFastSelf(position - weaponRoot), person.LookDirection, num);
        return enemylookatme;
    }

    private float GetDazzleStrength(Enemy enemy)
    {
        var light = enemy.EnemyPlayerComponent.Flashlight;
        return CombatModifiers.DazzleStrength(
            enemy.RealDistance,
            MaxDazzleRange,
            BotOwner.NightVision.UsingNow && (light.WhiteLight || light.Laser)
        );
    }
}
