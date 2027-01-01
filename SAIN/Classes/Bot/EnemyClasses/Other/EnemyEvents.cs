using SAIN.Helpers;
using System;
using EFT;
using EFT.Ballistics;
using SAIN.Helpers.Events;
using SAIN.Preset.Shared.Enums;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyEvents
{
    public EnemyToggleEventTimeTracked OnEnemyLineOfSightChanged { get; }
    public EnemyToggleEventTimeTracked OnEnemyKnownChanged { get; }
    public EnemyToggleEventTimeTracked OnActiveThreatChanged { get; }
    public EnemyToggleEventTimeTracked OnVisionChange { get; }
    public EnemyToggleEventTimeTracked OnSearch { get; }
    public EnemyToggleEventTimeTracked OnEnemyCanShootChanged { get; }

    public event Action<Enemy> OnEnemyLocationsSearched;
    public event Action<Enemy> OnFirstSeen;
    public event Action<Enemy> OnEnemyShot;
    public event Action<Enemy> OnBeingShotByEnemy;
    public event Action<Enemy, EnemyPlace> OnPositionUpdated;
    public event Action<Enemy, SAINSoundType, bool, EnemyPlace> OnEnemyHeard;
    public event Action<Enemy, ETagStatus> OnHealthStatusChanged;

    public EnemyEvents(EnemyData enemy)
    {
        Enemy = enemy.Enemy;
        OnEnemyLineOfSightChanged = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
        OnEnemyKnownChanged = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
        OnActiveThreatChanged = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
        OnVisionChange = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
        OnSearch = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
        OnEnemyCanShootChanged = new EnemyToggleEventTimeTracked(enemy.Enemy, false);
    }

    private readonly Enemy Enemy;

    public void Init(Player enemyPlayer)
    {
#if SPT5
        NativeEvents.Add<Il2CppSystem.Action<DamageInfo, EBodyPart, float>>(enemyPlayer, "BeingHitAction", enemyPlayer.add_BeingHitAction, enemyHit);
#else
        enemyPlayer.BeingHitAction += enemyHit;
#endif
    }

    public void Dispose(Player enemyPlayer)
    {
        if (enemyPlayer != null)
        {
#if SPT5
            NativeEvents.Remove<Il2CppSystem.Action<DamageInfo, EBodyPart, float>>(enemyPlayer, "BeingHitAction", enemyPlayer.remove_BeingHitAction, enemyHit);
#else
            enemyPlayer.BeingHitAction -= enemyHit;
#endif
        }
    }

    public void EnemyLocationsSearched()
    {
        OnEnemyLocationsSearched?.Invoke(Enemy);
    }

    public void LastKnownUpdated(EnemyPlace place, float currentTime)
    {
        OnPositionUpdated?.Invoke(Enemy, place);
        // zzap (SAIN 5.0.0 RC5.2): an enemy given up as too far away stays given up, or the next distant sound flips him on and off.
        if (!Enemy.FarGivenUp)
        {
            OnEnemyKnownChanged.CheckToggle(true, currentTime);
        }
    }

    public void ShotByEnemy()
    {
        OnBeingShotByEnemy?.Invoke(Enemy);
    }

    public void HealthStatusChanged(ETagStatus status)
    {
        OnHealthStatusChanged?.Invoke(Enemy, status);
    }

    public void EnemyFirstSeen()
    {
        CountFirstSeen();
        OnFirstSeen?.Invoke(Enemy);
    }

    /// <summary>
    /// zzap (user 2026-10-09: "bots often don't notice someone coming by sound, they react only once they see him"): measurement
    /// only. At the moment a bot first sees an enemy, was that enemy heard in the 10 s before - and by what kind of sound - and how
    /// far away is he. hear.firstSeen.&lt;heard.move|heard.gun|heard.other|notHeard&gt;.&lt;close|mid|far&gt; (close &lt;15 m, mid &lt;40 m).
    /// </summary>
    /// <summary>remake5: when this bot first saw this enemy, had it heard him in the 10 s before (BattleStats firstContact.*).</summary>
    public bool HeardBeforeSeen { get; private set; }
    public bool FirstSeenDone { get; private set; }

    private void CountFirstSeen()
    {
        var hearing = Enemy.Hearing;
        if (!FirstSeenDone)
        {
            FirstSeenDone = true;
            HeardBeforeSeen = hearing != null && hearing.Heard && hearing.TimeSinceHeard < 10f;
            SAIN.SAINComponent.Classes.Tactics.BattleStats.NoteFirstSeen(Enemy.Bot?.ProfileId, Enemy.EnemyProfileId, HeardBeforeSeen);
        }
        if (!SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
        {
            return;
        }
        string heard = "notHeard";
        if (hearing != null && hearing.Heard && hearing.TimeSinceHeard < 10f)
        {
            heard = hearing.LastHeardSoundType switch
            {
                SAINSoundType.FootStep or SAINSoundType.Sprint or SAINSoundType.Jump or SAINSoundType.Land or SAINSoundType.Prone
                    or SAINSoundType.Bush or SAINSoundType.GearSound or SAINSoundType.TurnSound or SAINSoundType.Door
                    or SAINSoundType.DoorBreach => "heard.move",
                SAINSoundType.Shot or SAINSoundType.SuppressedShot or SAINSoundType.BulletImpact => "heard.gun",
                _ => "heard.other",
            };
        }
        float distance = Enemy.RealDistance;
        string range = distance < 15f ? "close" : distance < 40f ? "mid" : "far";
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"hear.firstSeen.{heard}.{range}");
        // 15:34 sim (user: "did they hear him and get ready, or were they busy with another enemy?"): what the bot was doing
        // at that moment - no goal enemy (idle), already on him, or fighting someone else (in sight or not).
        var goal = Enemy.Bot?.GoalEnemy;
        string ctx = goal == null ? "idle" : ReferenceEquals(goal, Enemy) ? "goalIsHim" : goal.IsVisible ? "busyOtherVisible" : "busyOther";
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"hear.firstSeenCtx.{(heard == "notHeard" ? "notHeard" : "heard")}.{ctx}");
    }

    public void EnemyHeard(SAINSoundType type, bool gunFire, EnemyPlace place)
    {
        OnEnemyHeard?.Invoke(Enemy, type, gunFire, place);
    }

    private void enemyHit(DamageInfo damage, EBodyPart _, float _2)
    {
        var damageSource = damage.Player?.iPlayer;
        if (damageSource == null)
        {
            return;
        }
        if (damageSource.ProfileId == Enemy.Bot.ProfileId)
        {
            OnEnemyShot?.Invoke(Enemy);
            BookJumpHit();
            // zzap 12-01: hits while sliding/diving or in the air, against advmove.shot.move / .air (AdvMoveShotPatch)
            var shooter = Enemy.Bot?.Player;
            if (shooter != null && SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
            {
                if (SAIN.Patches.Movement.AdvMoveShotPatch.LastShot.TryGetValue(shooter.ProfileId, out var shot) && UnityEngine.Time.time - shot.time < 0.6f)
                {
                    string k = shot.air ? "advmove.hit.air" : "advmove.hit.move";
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(k);
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(k + (shot.near ? ".near" : ".far"));
                }
            }
        }
    }

    /// <summary>First hit on this enemy within 2.5 s of the bot's last jump: jump.{kind}.hit.{air|landed}.{fast|slow} (remake5).</summary>
    private void BookJumpHit()
    {
        var mover = Enemy.Bot?.Mover;
        if (mover == null || !SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
        {
            return;
        }
        float since = UnityEngine.Time.time - mover.TimeLastJumped;
        if (mover.TimeLastJumped <= 0f || since > 2.5f || mover.LastJumpHitBooked == mover.TimeLastJumped || mover.LastJumpKind == "other")
        {
            return;
        }
        mover.LastJumpHitBooked = mover.TimeLastJumped;
        bool grounded = Enemy.Bot.Player?.MovementContext?.IsGrounded != false;
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(
            $"jump.{mover.LastJumpKind}.hit.{(grounded ? "landed" : "air")}.{(since < 1.2f ? "fast" : "slow")}"
        );
    }

    public class EnemyToggleEvent : ToggleEventForObject<Enemy>
    {
        public EnemyToggleEvent(Enemy enemy, bool defaultValue)
            : base(enemy, defaultValue) { }
    }

    public class EnemyToggleEventTimeTracked : ToggleEventForObjectTimeTracked<Enemy>
    {
        public EnemyToggleEventTimeTracked(Enemy enemy, bool defaultValue)
            : base(enemy, defaultValue) { }
    }
}
