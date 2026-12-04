using System;
using EFT;
using SAIN.Components;
using SAIN.Helpers.Events;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Decision;

public class BotDecisionManager(SAINDecisionClass decisionClass) : BotSubClass<SAINDecisionClass>(decisionClass), IBotClass
{
    private const float DECISION_FREQUENCY = 1f / 10;
    private const float MELEE_CHARGE_COMMIT_TIME = 4f;
    private const float MELEE_CHARGE_MIN_PROGRESS = 0.75f;
    private const float MELEE_SWAP_RETRY_TIME = 2f;

    public event Action<ECombatDecision, ESquadDecision, ESelfActionType, Enemy, BotComponent> OnDecisionMade;

    public ToggleEvent HasDecisionToggle { get; } = new ToggleEvent();

    public ECombatDecision CurrentCombatDecision { get; private set; }
    public ECombatDecision PreviousCombatDecision { get; private set; }
    public ESquadDecision CurrentSquadDecision { get; private set; }
    public ESquadDecision PreviousSquadDecision { get; private set; }
    public ESelfActionType CurrentSelfDecision { get; private set; }
    public ESelfActionType PreviousSelfDecision { get; private set; }

    public bool HasDecision
    {
        get { return HasDecisionToggle.Value; }
    }

    public float ChangeDecisionTime { get; private set; }

    /// <summary>zzap: when the bot was last hit, as of the latest decision change (BattleStats: a switch made because it was hit).</summary>
    public float HitTimeAtChange { get; private set; } = -1f;
    public float TimeSinceChangeDecision
    {
        get { return Time.time - ChangeDecisionTime; }
    }

    public override void Init()
    {
        Bot.BotActivation.BotActiveToggle.OnToggle += resetDecisions;
        base.Init();
    }

    // zzap: last time the SAIN combat layer was the running layer (post-combat window, see PostCombatAction).
    private float _lastCombatLayerTime = -100f;
    private float _combatLayerSince = -1f;

    /// <summary>zzap: seconds since the SAIN combat layer last ran (gun stays up, post-combat watch).</summary>
    public float TimeSinceCombatLayer
    {
        get { return Time.time - _lastCombatLayerTime; }
    }

    /// <summary>zzap: where the last fight's enemy was last known - watched after he's dead / gone (his friends come from there).</summary>
    public Vector3? LastFightThreat { get; private set; }

    /// <summary>zzap: PostCombatAction had nothing left to do (moved to cover, reloaded, healed, watched, checked) - let go.</summary>
    public bool PostCombatFinished { get; set; }

    public override void ManualUpdate()
    {
        // AvoidThreat (dog fight, grenade dodge) and Flashed are fighting too: a long close-quarters brawl used to count as
        // "combat ended long ago" here, so the post-combat tidy-up was skipped and ORBIT / BSG took a bot that hadn't reloaded,
        // moved or healed (ORBIT's own 15s clock only watches the Combat layer - it already ran out during the brawl).
        if (Bot.ActiveLayer == ESAINLayer.Combat || Bot.ActiveLayer == ESAINLayer.AvoidThreat || Bot.ActiveLayer == ESAINLayer.Flashed)
        {
            if (_combatLayerSince < 0f)
            {
                _combatLayerSince = Time.time;
            }
            _lastCombatLayerTime = Time.time;
            PostCombatFinished = false;
            Vector3? known = Bot.GoalEnemy?.KnownPlaces.LastKnownPosition;
            if (known != null)
            {
                LastFightThreat = known;
            }
        }
        else if (Bot.ActiveLayer != ESAINLayer.Squad)
        {
            _combatLayerSince = -1f;
        }
        if (_nextGetDecisionTime < Time.time)
        {
            _nextGetDecisionTime = Time.time + DECISION_FREQUENCY;
            getDecision();
        }
    }

    public override void Dispose()
    {
        Bot.BotActivation.BotActiveToggle.OnToggle -= resetDecisions;
        base.Dispose();
    }

    private bool shallTagillaHammerAttack(Enemy enemy)
    {
        if (enemy == null)
        {
            return false;
        }
        bool alreadyAttacking = CurrentCombatDecision == ECombatDecision.MeleeAttack;
        ETagStatus status = Bot.Memory.Health.HealthStatus;

        if (!alreadyAttacking)
        {
            if (CurrentSelfDecision != ESelfActionType.None)
            {
                return false;
            }
            if (status != ETagStatus.Healthy && status != ETagStatus.Injured)
            {
                return false;
            }
            if (enemy.Path.PathToEnemyStatus != UnityEngine.AI.NavMeshPathStatus.PathComplete)
            {
                return false;
            }
            if (enemy.RealDistance < 35 && enemy.Path.PathLength < 30 && enemy.Status.VulnerableAction != EEnemyAction.None)
            {
                enemy.BotOwner.WeaponManager.Melee.ShallEndRun = false;
                BeginMeleeCharge(enemy);
                return true;
            }
            if (enemy.RealDistance < 20 && enemy.Path.PathLength < 15)
            {
                enemy.BotOwner.WeaponManager.Melee.ShallEndRun = false;
                BeginMeleeCharge(enemy);
                return true;
            }
            return false;
        }
        if (enemy.BotOwner.WeaponManager.Melee.ShallEndRun)
        {
            return false;
        }

        if (_meleeChargeEnemy != enemy)
        {
            BeginMeleeCharge(enemy);
        }

        UpdateGunDryState();

        if (!_gunIsDry)
        {
            if (enemy.Path.PathToEnemyStatus != UnityEngine.AI.NavMeshPathStatus.PathComplete)
            {
                return false;
            }
            if (
                Time.time - _meleeChargeStartTime > MELEE_CHARGE_COMMIT_TIME
                && enemy.Path.PathLength > _meleeChargeStartPathLength * MELEE_CHARGE_MIN_PROGRESS
            )
            {
                return false;
            }
        }
        if (status != ETagStatus.Dying && enemy.RealDistance < 40 && enemy.Path.PathLength < 35)
        {
            return true;
        }
        return false;
    }

    private float _nextMeleeSwapTime;

    private void UpdateGunDryState()
    {
        var weaponManager = BotOwner.WeaponManager;
        if (weaponManager == null || weaponManager.IsMelee)
        {
            return;
        }
        _gunIsDry = !weaponManager.HaveBullets;
    }

    private bool _gunIsDry;

    private void RequestMainWeapon()
    {
        if (!BotOwner.WeaponManager.IsMelee)
        {
            _nextMeleeSwapTime = 0f;
            return;
        }
        if (_gunIsDry)
        {
            // Nothing to switch to. Keep the melee weapon rather than drawing a weapon that cannot fire.
            return;
        }
        if (_nextMeleeSwapTime > Time.time)
        {
            return;
        }

        _nextMeleeSwapTime = Time.time + MELEE_SWAP_RETRY_TIME;
        BotOwner.WeaponManager.Selector.ChangeToMain();
    }

    private Enemy _meleeChargeEnemy;
    private float _meleeChargeStartTime;
    private float _meleeChargeStartPathLength;

    private void BeginMeleeCharge(Enemy enemy)
    {
        _meleeChargeEnemy = enemy;
        _meleeChargeStartTime = Time.time;
        _meleeChargeStartPathLength = enemy.Path.PathLength;
    }

    private void getDecision()
    {
        Enemy enemy = Bot.EnemyController.ChooseEnemy();

        if (Bot.Grenade.GrenadeReactionClass.ShallAvoidGrenade())
        {
            Why("avoidGrenade");
            SetDecisions(ECombatDecision.AvoidGrenade, ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }

        if (enemy == null)
        {
            Why("noEnemy");
            SetDecisions(ECombatDecision.None, ShallPostCombat() ? ESquadDecision.PostCombat : ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }
        BaseClass.EnemyDecisions.DebugShallSearch = null;
        if (BaseClass.SelfActionDecisions.GetDecision(out ESelfActionType selfDecision, enemy))
        {
            Why($"self:{selfDecision}");
            SetDecisions(ECombatDecision.SeekCover, ESquadDecision.None, selfDecision, enemy);
            return;
        }

        // TODO: Tagilla stays locked on one person here, if another enemy is closer we need to switch over to him
        if (Bot.Info.Profile.WildSpawnType is WildSpawnType.bossTagilla or WildSpawnType.bossTagillaAgro or WildSpawnType.infectedTagilla)
        {
            if (shallTagillaHammerAttack(enemy))
            {
                SetDecisions(ECombatDecision.MeleeAttack, ESquadDecision.None, ESelfActionType.None, enemy);
                return;
            }
            RequestMainWeapon();
        }

        if (enemy != null && enemy.IsZombie)
        {
            bool hasShooterContact = false;
            foreach (var knownEnemy in Bot.EnemyController.KnownEnemies)
            {
                if (knownEnemy?.IsZombie != true)
                {
                    hasShooterContact = true;
                }
            }

            if (!hasShooterContact)
            {
                BaseClass.SelfActionDecisions.GetDecision(out ESelfActionType zombieDecision, enemy);
                BaseClass.SquadDecisions.GetDecision(out ESquadDecision zombieSqdDecision, enemy);
                SetDecisions(ECombatDecision.FightZombies, zombieSqdDecision, zombieDecision, enemy);
                return;
            }
        }
        if (Bot.Decision.DogFightDecision.DogFightActive)
        {
            Why("dogFight");
            SetDecisions(ECombatDecision.DogFight, ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }
        if (BotOwner.WeaponManager.IsMelee)
        {
            Why("melee");
            SetDecisions(ECombatDecision.MeleeAttack, ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }
        // zzap 8.2 (from COMET 1.3.0 A14 by Chazut, MIT): a withdrawal after a setback or avoiding a contact goes before the
        // run-to-cover hold (so a withdrawal can turn an ordinary cover run toward cover away from the threat) and before squad
        // orders (a withdrawing bot is not sent back in to suppress or help). Self actions, dog fight and melee stay first.
        if (Bot.Decision.Avoidance.Decide(Bot, enemy, out ECombatDecision avoidDecision, out string avoidWhy))
        {
            Why(avoidWhy);
            SetDecisions(avoidDecision, ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }
        if (ContinueMoveToCover())
        {
            // zzap: keep a Retreat/RunAway as it is. Turning it into SeekCover for 0.5s flipped out-of-ammo bots
            // Retreat <-> SeekCover every tick (6th sim: 1538 decision changes, each one restarting the move; 11 deaths).
            ECombatDecision current = Bot.Decision.CurrentCombatDecision;
            ECombatDecision keep = current is ECombatDecision.Retreat or ECombatDecision.RunAway ? current : ECombatDecision.SeekCover;
            Why("keepRunToCover");
            SetDecisions(keep, ESquadDecision.None, Bot.Decision.CurrentSelfDecision, enemy);
            return;
        }
        if (BaseClass.SquadDecisions.GetDecision(out ESquadDecision squadDecision, enemy))
        {
            Why($"squad:{squadDecision}");
            SetDecisions(ECombatDecision.None, squadDecision, ESelfActionType.None, enemy);
            return;
        }
        if (BaseClass.EnemyDecisions.GetDecision(out ECombatDecision combatDecision, enemy, Bot.EnemyController.KnownEnemies))
        {
            SetDecisions(combatDecision, ESquadDecision.None, ESelfActionType.None, enemy);
            return;
        }
        SetDecisions(ECombatDecision.None, ShallPostCombat() ? ESquadDecision.PostCombat : ESquadDecision.None, ESelfActionType.None, enemy);
    }

    /// <summary>
    /// Inside the post-combat window: the combat layer ran for 3s+ (a real fight, not a blip) and stopped less than
    /// PostCombatTime ago (default 14s - ORBIT takes over at 15s), not under fire.
    /// </summary>
    private bool ShallPostCombat()
    {
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.SquadCombat;
        if (settings == null || !settings.PostCombat || BotOwner.Memory.IsUnderFire || _combatLayerSince < 0f)
        {
            return false;
        }
        float since = Time.time - _lastCombatLayerTime;
        // 1.5s (was 3s): a quick kill is still a fight - the bot must not drop its gun and stand there (field 2026-09-29).
        if (_lastCombatLayerTime - _combatLayerSince < 1.5f)
        {
            return false;
        }
        // Healing to do keeps it going (up to 60s). ORBIT refuses a bot with meds work left for 60s after the fight
        // (Medecine.Using / SurgicalKit.HaveWork / FirstAid.Have2Do) - if SAIN let go earlier, BSG's vanilla layers had the
        // bot and it walked around patching itself up (user: "they kill the target, back off healing and die").
        if (since < 60f && MedsWorkLeft())
        {
            return true;
        }
        // Gunfire nearby / someone coming: stay in SAIN's hands (on guard) instead of going back to ORBIT's patrol, up to 60s
        // (user: "they kill their target, walk off healing and die to the next one").
        if (since < 60f && SAIN.SAINComponent.Classes.Tactics.SoundWatch.Heard(Bot, out _, out _, out _))
        {
            return true;
        }
        // Nothing left to do: no reason to hold the bot (user: "if there's nothing to heal or reload, what's the point?").
        if (PostCombatFinished)
        {
            return false;
        }
        return since < settings.PostCombatTime;
    }

    /// <summary>zzap: exactly ORBIT's "still healing" test, so SAIN keeps the bot for as long as ORBIT won't take it.</summary>
    public bool MedsWorkLeft()
    {
        var med = BotOwner.Medecine;
        return med != null && (med.Using || med.SurgicalKit?.HaveWork == true || med.FirstAid?.Have2Do == true);
    }

    private void SetDecisions(ECombatDecision solo, ESquadDecision squad, ESelfActionType self, Enemy enemy)
    {
#if DEBUG
        if (SAINPlugin.DebugMode)
        {
            if (SAINPlugin.ForceSoloDecision != ECombatDecision.None)
            {
                solo = SAINPlugin.ForceSoloDecision;
            }
            if (SAINPlugin.ForceSquadDecision != ESquadDecision.None)
            {
                squad = SAINPlugin.ForceSquadDecision;
            }
            if (SAINPlugin.ForceSelfDecision != ESelfActionType.None)
            {
                self = SAINPlugin.ForceSelfDecision;
            }
        }
#endif

        if (checkForNewDecision(solo, squad, self, enemy))
        {
            bool hasDecision = solo != ECombatDecision.None || self != ESelfActionType.None || squad != ESquadDecision.None;

            if (hasDecision)
            {
                BotOwner.PatrollingData.Pause();
            }

            ChangeDecisionTime = Time.time;
            HitTimeAtChange = Bot.Medical.TimeLastShot;
            if (SAIN.SAINComponent.Classes.Tactics.RaidJournal.File != null)
            {
                string enemyText = enemy == null ? "none"
                    : $"{enemy.EnemyPlayer?.Profile?.Nickname} {enemy.RealDistance:0}m {(enemy.IsVisible ? "visible" : $"hidden {enemy.TimeSinceLastKnownUpdated:0}s")}";
                if (SAIN.SAINComponent.Classes.Tactics.RaidJournal.IsOpen) SAIN.SAINComponent.Classes.Tactics.RaidJournal.Line(
                    $"[Decide] [{Bot.name}] [{Bot.Info.Personality}] combat={solo} squad={squad} self={self} why={BaseClass.EnemyDecisions.LastReason} "
                        + $"enemy={enemyText} hp={Bot.Memory.Health.HealthStatus} at {SAIN.SAINComponent.Classes.Tactics.RaidJournal.Pos(Bot.Position)}");
            }
            HasDecisionToggle.CheckToggle(hasDecision, ChangeDecisionTime);
            OnDecisionMade?.Invoke(solo, squad, self, enemy, Bot);
        }
    }

    private bool checkForNewDecision(
        ECombatDecision newSoloDecision,
        ESquadDecision newSquadDecision,
        ESelfActionType newSelfDecision,
        Enemy enemy
    )
    {
        bool newDecision = false;

        if (_lastDecisionEnemy != enemy)
        {
            _lastDecisionEnemy = enemy;
            newDecision = true;
        }

        if (newSoloDecision != CurrentCombatDecision)
        {
            PreviousCombatDecision = CurrentCombatDecision;
            CurrentCombatDecision = newSoloDecision;
            newDecision = true;
        }

        if (newSquadDecision != CurrentSquadDecision)
        {
            PreviousSquadDecision = CurrentSquadDecision;
            CurrentSquadDecision = newSquadDecision;
            newDecision = true;
        }

        if (newSelfDecision != CurrentSelfDecision)
        {
            PreviousSelfDecision = CurrentSelfDecision;
            CurrentSelfDecision = newSelfDecision;
            newDecision = true;
        }

        return newDecision;
    }

    private Enemy _lastDecisionEnemy;

    public void ResetDecisions(bool active)
    {
        bool hasDecision = HasDecision;
        resetDecisions(false);
        if (active && hasDecision)
        {
            //BotOwner.CalcGoal();
        }
    }

    private void resetDecisions(bool value)
    {
        if (!value)
        {
            SetDecisions(ECombatDecision.None, ESquadDecision.None, ESelfActionType.None, null);
        }
    }

    // zzap (2026-10-10 review): the journal's why= was always the enemy-decision chain's last reason, so a bot reloading or
    // healing in place (combat=SeekCover, self=Reload) or on a squad search (combat=None) showed the reason of the decision
    // before ("SeekCover ... why=utilityVShoot") and the oddity check counted reloading in place as "stalled move".
    private void Why(string reason)
    {
        if (BaseClass.EnemyDecisions != null)
        {
            BaseClass.EnemyDecisions.LastReason = reason;
        }
    }

    private Vector3 _runAnchorPos;
    private float _runAnchorTime = -1f;

    private bool ContinueMoveToCover()
    {
        bool runningToCover = Bot.Decision.RunningToCover;
        if (!runningToCover)
        {
            return false;
        }

        if (!Bot.Mover.Moving)
        {
            return false;
        }

        if (Bot.Cover.HasCover)
        {
            return false;
        }

        if (ShouldBreakOffRun())
        {
            return false;
        }

        float timeChangeDec = Bot.Decision.TimeSinceChangeDecision;
        if (timeChangeDec < 0.5f)
        {
            _runAnchorTime = -1f;
            return true;
        }

        // 04:55 sim (Логгерхед, rayleefx): "0 m to go" but never in cover - a CloseToCover point keeps this true forever
        // (the cover status uses a 1.25 m distance) and the bot stood 14-22 s until shot. No 0.5 m of movement for 3 s ->
        // within 3 m take the point as reached, else mark it bad, and let the decision run again.
        Vector3 pos = Bot.Position;
        if (_runAnchorTime < 0f || (pos - _runAnchorPos).sqrMagnitude > 0.25f)
        {
            _runAnchorPos = pos;
            _runAnchorTime = Time.time;
        }
        else if (Time.time - _runAnchorTime > 3f)
        {
            _runAnchorTime = -1f;
            CoverPoint stalled = Bot.Cover.CoverPoint_MovingTo;
            if (stalled != null)
            {
                if (stalled.GetDistance(Bot.Position) < 3f)
                {
                    Bot.Cover.AcceptCoverMovingTo();
                }
                else
                {
                    stalled.CoverData.IsBad = true;
                }
            }
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("decision.runToCoverStalled");
            return false;
        }

        //if (timeChangeDec > 3 &&
        //    !Bot.BotStuck.BotHasChangedPosition)
        //{
        //    return false;
        //}

        CoverPoint coverMovingTo = Bot.Cover.CoverPoint_MovingTo;
        return coverMovingTo != null
            && coverMovingTo.PathDistanceStatus switch
            {
                CoverStatus.InCover => false,
                CoverStatus.CloseToCover => true,
                _ => !coverMovingTo.CoverData.IsBad,
            };
    }

    /// <summary>
    /// zzap (10/10 Factory+Labs sim: "keepRunToCover" = 3 kills / 31 deaths, 19 of them within 1.5s of the decision, enemy
    /// visible 9-30m and shooting): this rule kept a bot sprinting to a cover still far away whatever happened on the way,
    /// skipping the visible-enemy scoring that already weighs "turning my back to a close shooter" (e90d19b). A shooter in
    /// sight within 30m, cover not yet close, gun loaded: let the normal decision look again (it may still pick cover).
    /// Retreat / RunAway (out of ammo) and self actions (reload, heal) keep running as before (6th sim flip-flop fix).
    /// </summary>
    private bool ShouldBreakOffRun()
    {
        ECombatDecision current = Bot.Decision.CurrentCombatDecision;
        if (current != ECombatDecision.SeekCover || Bot.Decision.CurrentSelfDecision != ESelfActionType.None)
        {
            return false;
        }
        Enemy enemy = Bot.GoalEnemy;
        if (enemy == null || !enemy.IsVisible || !enemy.CanShoot || enemy.RealDistance > 30f)
        {
            return false;
        }
        var wm = BotOwner.WeaponManager;
        if (wm?._currentWeaponInfo == null || wm.Reload?.Reloading == true || !wm.HaveBullets)
        {
            return false;
        }
        CoverPoint coverMovingTo = Bot.Cover.CoverPoint_MovingTo;
        if (coverMovingTo != null && coverMovingTo.PathDistanceStatus is CoverStatus.CloseToCover or CoverStatus.InCover)
        {
            return false;
        }
        if (Time.time - _brokeOffCountedAt > 3f)
        {
            _brokeOffCountedAt = Time.time; // the check repeats every tick while it holds - count each scene once
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("decision.runToCoverBrokeOff");
        }
        return true;
    }

    private float _brokeOffCountedAt = -10f;

    private float _nextGetDecisionTime;
}
