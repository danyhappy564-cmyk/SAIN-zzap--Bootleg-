using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// zzap (SAIN 5.0.0-rc4 by Chazut and ArchangelWTF): a short burst into the bush a sound came from. Off by default: our bots do not
/// shoot through leaves and save their ammo (Suppression Discipline), and this is the one exception for whoever wants it.
/// The aim is a fixed, rough spot in the leaves, never the hidden player. F6: General > Close Combat (zzap) > Fire At Sounds In Bushes.
/// </summary>
public partial class SAINBotSuppressClass
{
    private const float BUSH_AIM_RADIUS = 1.1f;
    private const float BUSH_BURST_TIME = 0.26f;

    private Enemy _bushCue;
    private Vector3 _bushAim;
    private float _bushReady;
    private float _bushUntil;
    private float _nextBushCheck;
    private float _bushTurnUntil;
    private bool _firingAtBush;

    private static CloseCombatSettings BushSettings
    {
        get
        {
            var settings = GlobalSettingsClass.Instance?.General?.CloseCombat;
            return settings?.BushFire == true ? settings : null;
        }
    }

    /// <summary>The bot itself just heard a rustle or a shot; estimate is where it thinks that was.</summary>
    internal void HearBushSound(Enemy enemy, Vector3 estimate, float soundTime, bool gunshot)
    {
        var settings = BushSettings;
        float now = Time.time;
        if (settings == null || now < _nextBushCheck || _bushCue != null || SuppressingTarget
            || enemy == null || enemy.IsZombie || enemy.IsVisible || !enemy.EnemyKnown || now - soundTime > 1.5f
            || !ReferenceEquals(Bot.GoalEnemy, enemy)
            || enemy.LastKnownPosition is not Vector3 known || (known - estimate).sqrMagnitude > 36f)
        {
            return;
        }
        float distance = (Bot.Position - estimate).magnitude;
        float chance = gunshot ? settings.BushFireShotChance : settings.BushFireRustleChance;
        if (chance <= 0f || distance < 1.5f || distance > settings.BushFireMaxDistance || !BushFireAllowed(enemy))
        {
            return;
        }
        // One look per burst he fires, not one per shot
        _nextBushCheck = now + 0.45f;
        Vector3 center = estimate + Vector3.up * 0.9f;
        if (!Physics.CheckSphere(center, 0.85f, LayersMaskController.Foliage, QueryTriggerInteraction.Collide))
        {
            return;
        }
        _nextBushCheck = now + settings.BushFireCooldown;
        if (Random.Range(0f, 100f) >= chance)
        {
            TacticDiagnostics.Count("suppress.bush.rollFailed");
            return;
        }
        Vector2 scatter = Random.insideUnitCircle * BUSH_AIM_RADIUS;
        _bushAim = center + new Vector3(scatter.x, Random.Range(-0.3f, 0.25f), scatter.y);
        _bushReady = now + Random.Range(0.18f, 0.42f);
        _bushUntil = now + 1.25f;
        _bushCue = enemy;
        TacticDiagnostics.Count("suppress.bush.heard");
    }

    private bool BushFireAllowed(Enemy enemy) =>
        BushSettings != null
        && Bot.BotActive
        && Bot.Info.PersonalitySettings.General.TARGET_SUPPRESS_TOGGLE
        && Bot.Decision.CurrentSelfDecision == ESelfActionType.None
        && CanSuppressEnemy(enemy);

    private bool BushCueValid(Enemy enemy) =>
        Time.time <= _bushUntil && enemy.EnemyKnown && !enemy.IsVisible && ReferenceEquals(Bot.GoalEnemy, enemy)
        && Bot.ManualShoot.Reason == EShootReason.None && BushFireAllowed(enemy);

    /// <summary>True while it turns to the bush or fires at it.</summary>
    private bool TryBushBurst(Enemy enemy)
    {
        if (_bushCue == null || !ReferenceEquals(_bushCue, enemy) || Time.time < _bushReady)
        {
            return false;
        }
        if (!BushCueValid(enemy))
        {
            _bushCue = null;
            return false;
        }
        if (Bot.Steering.AngleToPointFromLookDir(_bushAim) > 10f || !BarrelOnBush())
        {
            _bushTurnUntil = Time.time + 0.12f;
            Bot.Steering.LookToPoint(_bushAim);
            return true;
        }
        _bushCue = null;
        if (!ClearLineToBush() || !SuppressPosition(_bushAim, enemy))
        {
            TacticDiagnostics.Count("suppress.bush.blocked");
            return false;
        }
        _firingAtBush = true;
        _suppressTime = Time.time + BUSH_BURST_TIME;
        TacticDiagnostics.Count("suppress.bush.fired");
        return true;
    }

    internal bool TurningToBush(Enemy enemy, out Vector3 point)
    {
        point = _bushAim;
        return _bushCue != null && Time.time <= _bushTurnUntil && ReferenceEquals(enemy, _bushCue) && BushCueValid(enemy);
    }

    private bool BarrelOnBush()
    {
        var weapon = Bot.Transform.WeaponData;
        return Vector3.Angle(weapon.PointDirection, _bushAim - weapon.FirePort) <= 15f;
    }

    // Leaves may be in the way, walls and ground may not
    private bool ClearLineToBush()
    {
        Vector3 muzzle = Bot.Transform.WeaponData.FirePort;
        Vector3 line = _bushAim - muzzle;
        float distance = line.magnitude;
        return distance >= 1f && !Physics.Raycast(muzzle, line / distance, distance, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
    }

    private bool MayKeepFiringAtBush(Enemy enemy) =>
        !enemy.IsVisible && ReferenceEquals(Bot.GoalEnemy, enemy) && BarrelOnBush() && BushFireAllowed(enemy);

    private void TickBushCue()
    {
        if (_bushCue != null && (Time.time > _bushUntil || _bushCue.IsVisible || !_bushCue.EnemyKnown))
        {
            _bushCue = null;
        }
    }
}
