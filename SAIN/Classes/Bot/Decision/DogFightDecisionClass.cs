using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Decision;

public class DogFightDecisionClass : BotBase
{
    public bool DogFightActive
    {
        get { return _lastDogFightTarget != null; }
    }

    public DogFightDecisionClass(BotComponent bot)
        : base(bot) { }

    public override void Init()
    {
        Bot.EnemyController.Events.OnEnemyRemoved += checkClear;
        base.Init();
    }

    public override void Dispose()
    {
        Bot.EnemyController.Events.OnEnemyRemoved -= checkClear;
        base.Dispose();
    }

    public bool CheckShallDogFight(EnemyList KnownEnemies, out Enemy result)
    {
        BotWeaponManager weaponManager = BotOwner?.WeaponManager;
        if (weaponManager == null || !weaponManager.HaveBullets || weaponManager.Reload.Reloading)
        {
            _lastDogFightTarget = null;
            result = null;
            return false;
        }
        var decision = Bot.Decision.CurrentCombatDecision;
        switch (decision)
        {
            case ECombatDecision.RushEnemy:
                // zzap (SAIN 5.0.0 RC5.2): DogFightActive reads this, so a stale target pulled the bot back into the close fight.
                _lastDogFightTarget = null;
                result = null;
                return false;

            case ECombatDecision.Retreat:
            case ECombatDecision.SeekCover:
                if (decision == ECombatDecision.SeekCover && !Bot.Cover.SprintingToCover)
                {
                    break;
                }
                if (Bot.Decision.SelfActionDecisions.LowOnAmmo(0.3f))
                {
                    _lastDogFightTarget = null;
                    result = null;
                    return false;
                }
                break;

            default:
                break;
        }

        if (!KnownEnemies.Contains(_lastDogFightTarget))
        {
            _lastDogFightTarget = null;
        }

        if (_lastDogFightTarget != null)
        {
            if (ShallDogfightEnemy(_lastDogFightTarget))
            {
                // zzap (user 2026-10-02: "busy with another target, it ignores me walking up unless I shoot"): the
                // close-fight target was locked until it left range. A different enemy in sight and clearly closer takes it.
                Enemy closer = CloserVisible(KnownEnemies, _lastDogFightTarget);
                if (closer != null)
                {
                    _lastDogFightTarget = closer;
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("dogfight.switchCloser");
                }
                result = _lastDogFightTarget;
                return true;
            }
            if (shallClearDogfightTarget(_lastDogFightTarget))
            {
                _lastDogFightTarget = null;
            }
        }

        if (_changeDFTargetTime < Time.time)
        {
            // zzap (10/2 21:37 raid: corner contacts went StandAndShoot -> DogFight 0.1-0.5s later, restarting the action
            // and its aim each time): with an enemy in sight, look again every 0.1s instead of 0.5s.
            _changeDFTargetTime = Time.time + (Bot.GoalEnemy?.IsVisible == true ? 0.1f : 0.5f);
            KnownEnemies.Sort((x, y) => x.Path.PathLength.CompareTo(y.Path.PathLength));
            for (int i = 0; i < KnownEnemies.Count; i++)
            {
                Enemy enemy = KnownEnemies[i];
                if (ShallDogfightEnemy(enemy))
                {
                    _lastDogFightTarget = enemy;
                    result = enemy;
                    return true;
                }
            }
        }
        result = _lastDogFightTarget;
        return _lastDogFightTarget != null;
    }

    private float _nextCloserCheck;

    private Enemy CloserVisible(EnemyList known, Enemy current)
    {
        if (Time.time < _nextCloserCheck)
        {
            return null;
        }
        _nextCloserCheck = Time.time + 0.25f;
        float limit = current.Path.PathLength * 0.6f;
        Enemy best = null;
        for (int i = 0; i < known.Count; i++)
        {
            Enemy e = known[i];
            if (e == null || ReferenceEquals(e, current) || !e.IsVisible || e.Path.PathLength >= limit || !ShallDogfightEnemy(e))
            {
                continue;
            }
            if (best == null || e.Path.PathLength < best.Path.PathLength)
            {
                best = e;
            }
        }
        return best;
    }

    private bool ShallDogfightEnemy(Enemy enemy)
    {
        return enemy.EnemyKnown
            && enemy.LastKnownPosition != null
            && enemy.Path.PathLength <= Bot.Info.PersonalitySettings.General.DOGFIGHT_PATH_DIST_START
            && (
                (enemy.Seen && enemy.TimeSinceSeen < Bot.Info.PersonalitySettings.General.DOGFIGHT_TIMESINCESEEN_START)
                || enemy.Status.ShotMeRecently
            );
    }

    private bool shallClearDogfightTarget(Enemy enemy)
    {
        if (!enemy.EnemyKnown || enemy.LastKnownPosition == null)
        {
            return true;
        }
        float pathDist = enemy.Path.PathLength;
        var settings = Bot.Info.PersonalitySettings.General;
        if (pathDist > settings.DOGFIGHT_PATH_DIST_END)
        {
            return true;
        }
        return !enemy.IsVisible && enemy.TimeSinceSeenOrKnown > settings.DOGFIGHT_TIMESINCESEEN_END;
    }

    private float _changeDFTargetTime;

    private Enemy _lastDogFightTarget;

    private void checkClear(string profileID, Enemy enemy)
    {
        if (_lastDogFightTarget != null && _lastDogFightTarget.EnemyProfileId == profileID)
        {
            _lastDogFightTarget = null;
        }
    }
}
