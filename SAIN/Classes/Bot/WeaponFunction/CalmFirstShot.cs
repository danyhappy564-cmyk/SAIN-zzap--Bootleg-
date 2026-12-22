using System.Runtime.CompilerServices;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// zzap Rebuild (SAIN rc2 OpeningShot, by Archangel, MIT): a PMC bot that has just spotted a bot looking elsewhere steadies its aim
/// before the first shot. One try per contact. It only ever holds the trigger back, and never past the deadline.
/// </summary>
public sealed class CalmFirstShot
{
    private const float FRESH = 1.5f;
    private const float FACING = 0.75f;
    private const float ALIGNED = 0.997f;

    private sealed class Contact
    {
        public float SightStart;
        public float Settle;
        public float Deadline;
        public float ReadySince = -1f;
        public bool Done;
    }

    // Goes with the Enemy object, so a forgotten contact or a finished raid leaves nothing behind
    private readonly ConditionalWeakTable<Enemy, Contact> _contacts = new();

    /// <summary>May the bot pull the trigger now? <paramref name="aimReady"/> is the answer without this tactic.</summary>
    public bool Allow(BotComponent bot, Enemy enemy, bool aimReady)
    {
        if (!enemy.IsAI || bot.BotOwner.ShootData.Shooting)
        {
            return aimReady;
        }
        float now = Time.time;
        if (!_contacts.TryGetValue(enemy, out Contact contact))
        {
            if (!enemy.Seen || now - enemy.Vision.TimeFirstSeen > FRESH || enemy.EnemyInfo.PersonalLastShootTime >= 0f || !Eligible(bot, enemy))
            {
                return aimReady;
            }
            // One second up close, two at 100 m and beyond
            float settle = 1f + Mathf.Clamp01((enemy.RealDistance - 10f) / 90f);
            contact = new Contact { SightStart = enemy.Vision.VisibleStartTime, Settle = settle, Deadline = now + FRESH + settle };
            _contacts.Add(enemy, contact);
            TacticDiagnostics.Count("firstShot.start");
        }
        if (contact.Done)
        {
            return aimReady;
        }
        if (now > contact.Deadline || contact.SightStart != enemy.Vision.VisibleStartTime || !Eligible(bot, enemy))
        {
            contact.Done = true;
            TacticDiagnostics.Count(now > contact.Deadline ? "firstShot.timeout" : contact.SightStart != enemy.Vision.VisibleStartTime ? "firstShot.lostSight" : "firstShot.pressure");
            return aimReady;
        }
        if (!aimReady)
        {
            contact.ReadySince = -1f;
            return false;
        }
        if (contact.ReadySince < 0f)
        {
            contact.ReadySince = now;
        }
        if (now - contact.ReadySince < contact.Settle || !Aligned(bot))
        {
            return false;
        }
        contact.Done = true;
        TacticDiagnostics.Count("firstShot.fired");
        return true;
    }

    private static bool Aligned(BotComponent bot)
    {
        Vector3 toAim = bot.BotOwner.AimingManager.CurrentAiming.EndTargetPoint - bot.Transform.WeaponData.WeaponRoot;
        return Vector3.Dot(bot.PlayerComponent.CharacterController.CurrentControlLookDirection, toAim.normalized) >= ALIGNED;
    }

    private static bool Eligible(BotComponent bot, Enemy enemy)
    {
        if (
            GlobalSettingsClass.Instance?.General?.Senses?.CalmFirstShot != true
            || !bot.Info.Profile.IsPMC
            || !bot.SAINLayersActive
            || !ReferenceEquals(bot.GoalEnemy, enemy)
            || !enemy.IsVisible
            || bot.BotOwner.Memory.IsUnderFire
            || bot.Suppression.IsSuppressed
            || enemy.Status.ShotAtMeRecently
            || enemy.Status.ShotMeRecently
            || bot.EnemyController.VisibleEnemies.Count > 1
            || bot.Player.IsSprintEnabled
            || (bot.Medical.TimeLastShot > 0f && bot.Medical.TimeSinceShot < 3f)
        )
        {
            return false;
        }
        Vector3 toBot = bot.Position - enemy.EnemyPosition;
        toBot.y = 0f;
        Vector3 look = enemy.EnemyTransform.LookDirection;
        look.y = 0f;
        return toBot.sqrMagnitude > 0.001f && look.sqrMagnitude > 0.001f && Vector3.Dot(toBot.normalized, look.normalized) < FACING;
    }
}
