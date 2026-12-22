using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Models.Structs;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.Components.BotComponentSpace.Classes.EnemyClasses;

public class EnemyHearing(EnemyData enemyData) : EnemyBase(enemyData, enemyData.Enemy.Bot)
{
    internal float LastAudibleShotAt { get; set; } = float.NegativeInfinity;
    public bool Heard { get; private set; }
    public bool EnemyHeardFromPeace { get; set; }
    public float TimeSinceHeard
    {
        get { return Heard ? Time.time - _timeLastHeard : float.MaxValue; }
    }

    public BotSound LastSoundHeard { get; set; }

    /// <summary>
    /// zzap: type/time/position of the last sound heard from this enemy, so door tactics can tell a
    /// sprint/jump/door sound (someone coming out) from slow walking.
    /// </summary>
    public SAINSoundType LastHeardSoundType { get; private set; }
    public float LastHeardSoundTime { get; private set; } = -1000f;

    /// <summary>remake5: when the last reload / heal / surgery / grenade / looting sound of this enemy was heard (VulnerableRush's
    /// time window - a footstep after the reload must not restart it).</summary>
    public float LastVulnerableSoundTime { get; private set; } = -1000f;
    public Vector3 LastHeardSoundPosition { get; private set; }
    public Vector3? LastHeardPosition { get; private set; }

    private const float REPORT_HEARD_FREQUENCY = 1f;

    public override void Init()
    {
        Enemy.Events.OnFirstSeen += resetHeardFromPeace;
        base.Init();
    }

    public void TickEnemy(float currentTime)
    {
        if (Enemy.Seen && EnemyHeardFromPeace)
        {
            EnemyHeardFromPeace = false;
        }
    }

    private void resetHeardFromPeace(Enemy enemy)
    {
        EnemyHeardFromPeace = false;
    }

    public override void Dispose()
    {
        Enemy.Events.OnFirstSeen -= resetHeardFromPeace;
        base.Dispose();
    }

    protected override void OnEnemyKnownChanged(bool known, Enemy enemy)
    {
        if (!known)
        {
            Heard = false;
            LastAudibleShotAt = float.NegativeInfinity;
            LastSoundHeard = null;
            LastHeardPosition = null;
            _timeLastHeard = 0f;
            EnemyHeardFromPeace = false;
        }
    }

    public EnemyPlace SetHeard(SAINHearingReport report, float currentTime)
    {
        if (Bot.Hearing.HearingInput.IsIgnoringSounds(report.soundType.IsGunShot()))
        {
            return null;
        }

        if (Enemy.IsVisible)
        {
            report.position = Enemy.EnemyPosition;
        }

        Heard = true;
        LastHeardSoundType = report.soundType;
        LastHeardSoundTime = Time.time;
        LastHeardSoundPosition = report.position;
        bool wasGunfire = report.soundType.IsGunShot();
        Enemy.Status.HeardRecently = true;
        _timeLastHeard = Time.time;

        EnemyPlace place = UpdateHeardPosition(report, currentTime);

        if (!Bot.HasEnemy)
        {
            EnemyHeardFromPeace = true;
        }

        if (place != null)
        {
            Enemy.Events.EnemyHeard(report.soundType, report.isDanger, place);
        }

        if (wasGunfire || !report.shallReportToSquad)
        {
            return place;
        }
        updateEnemyAction(report.soundType, report.position, currentTime);
        return place;
    }

    private void updateEnemyAction(SAINSoundType soundType, Vector3 soundPosition, float currentTime)
    {
        EEnemyAction action;
        switch (soundType)
        {
            case SAINSoundType.GrenadeDraw:
            case SAINSoundType.GrenadePin:
                action = EEnemyAction.HasGrenade;
                break;

            case SAINSoundType.Reload:
            case SAINSoundType.DryFire:
                action = EEnemyAction.Reloading;
                break;

            case SAINSoundType.Looting:
                action = EEnemyAction.Looting;
                break;

            case SAINSoundType.Heal:
                action = EEnemyAction.Healing;
                break;

            case SAINSoundType.Surgery:
                action = EEnemyAction.UsingSurgery;
                break;

            default:
                action = EEnemyAction.None;
                break;
        }

        if (action != EEnemyAction.None)
        {
            // zzap remake5: low-spec preset - bots don't bait each other (user 2026-10-11); a human's sounds always count.
            // (a grenade out is a reason to back off, not bait - always kept)
            if (action != EEnemyAction.HasGrenade && Enemy.IsAI
                && SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.Hearing?.BotsTakeBotBait == false)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("sound.bait.ignoredBot");
                return;
            }
            LastVulnerableSoundTime = Time.time;
            SAIN.SAINComponent.Classes.Tactics.VulnerableRush.OnHeard(Bot, Enemy, action, soundPosition);
            Enemy.Status.SetVulnerableAction(action);
            Bot.Squad.SquadInfo.UpdateSharedEnemyStatus(EnemyPlayer, action, Bot, soundType, soundPosition, currentTime);
        }
    }

    public EnemyPlace UpdateHeardPosition(SAINHearingReport report, float currentTime)
    {
        EnemyPlace place = Enemy.KnownPlaces.UpdatePersonalHeardPosition(report, currentTime);
        if (report.shallReportToSquad && place != null && _nextReportHeardTime < currentTime)
        {
            _nextReportHeardTime = currentTime + REPORT_HEARD_FREQUENCY;
            Bot.Squad?.SquadInfo?.ReportEnemyPosition(Enemy, place, false, currentTime);
        }
        return place;
    }

    private float _nextReportHeardTime;
    private float _timeLastHeard;
}
