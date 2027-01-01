using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Helpers;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories;
using SAIN.SAINComponent.Classes.Info;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class Recoil(BotComponent sain) : BotBase(sain)
{
    public float ArmInjuryModifier
    {
        get
        {
            // zzap Rebuild (SAIN rc2 8d3b5f84): this read two values nothing ever filled in, so arm wounds never made recoil worse.
            var hitEffect = Bot.Medical.HitReaction.BodyHitEffect;
            return calcModFromInjury(hitEffect.LeftArmInjury) * calcModFromInjury(hitEffect.RightArmInjury);
        }
    }

    private static bool _debugRecoilLogs
    {
        get { return SAINPlugin.DebugSettings.Logs.DebugRecoilCalculations; }
    }

    private static float _recoilDecayCoef
    {
        get { return SAINPlugin.LoadedPreset.GlobalSettings.Shoot.BOT_RECOIL_DECAY_COEF; }
    }

    private bool _recoilFinished;
    private float _lastDecayTime;
    private bool _armsInjured
    {
        get { return Bot.Medical.HitReaction.ArmsInjured; }
    }

    private float RecoilMultiplier
    {
        get { return Mathf.Round(Bot.Info.FileSettings.Shoot.RecoilMultiplier * GlobalSettings.Shoot.BOT_RECOIL_COEF * 100f) / 100f; }
    }

    public override void Init()
    {
        PlayerComponent.OnShoot += WeaponShot;
        base.Init();
    }

    public override void Dispose()
    {
        PlayerComponent.OnShoot -= WeaponShot;
        base.Dispose();
    }

    public void CalcRecoilDecay()
    {
        if (!_recoilFinished)
        {
            // zzap (from liquidwarp/SPT-SAIN 8bc11748, MIT): decays as if once per physics step, scaled to the real time since the
            // last decay. It used to decay once per bot tick, so the rate followed the frame rate (half-life ~1 s at 120 fps,
            // ~2 s at 60 fps) and a bot ticked less often by the AI limit kept its recoil longer. Signed angles end on |angle|.
            float now = Time.time;
            float elapsed = Mathf.Max(0f, now - _lastDecayTime);
            _lastDecayTime = now;
            float fixedStep = Mathf.Max(0.001f, Time.fixedDeltaTime);
            float stepFactor = Mathf.Clamp01(1f - fixedStep * _recoilDecayCoef * SettleMultiplier());
            float decay = Mathf.Pow(stepFactor, elapsed / fixedStep);
            _currentRecoilHorizAngle *= decay;
            _currentRecoilVertAngle *= decay;
            if (Mathf.Abs(_currentRecoilHorizAngle) <= 0.001f && Mathf.Abs(_currentRecoilVertAngle) <= 0.001f)
            {
                _recoilFinished = true;
                _currentRecoilHorizAngle = 0f;
                _currentRecoilVertAngle = 0f;
            }
        }
    }

    // zzap (2026-10-13, user: "DMR / sniper bots hit less at long range than bots with assault rifles"): a shot's recoil is an
    // aim offset (angle) that decays with a ~2s half-life, and it is scaled by the weapon's recoil times its "shootability"
    // (sniper ~1.5x, DMR ~1.3x, AR 1.0x). Long-range fire waits a long time between shots, but not long enough for that - so
    // the next deliberate shot still carried most of a big-recoil offset, and an angle error grows with distance. A shooter
    // with a DMR / sniper re-settles on the target between single shots: their offset decays 3x faster (close-range rapid
    // fire barely changes - 0.3s between shots keeps ~70% instead of ~90%).
    private const float SETTLE_MULTI_MARKSMAN = 3f;

    private float SettleMultiplier()
    {
        var weaponClass = Bot.Info.WeaponInfo?.EWeaponClass;
        return weaponClass == SAIN.Preset.Shared.Enums.EWeaponClass.sniperRifle || weaponClass == SAIN.Preset.Shared.Enums.EWeaponClass.marksmanRifle
            ? SETTLE_MULTI_MARKSMAN
            : 1f;
    }

    public void WeaponShot(WeaponInfo WeaponInfo, Vector3 force)
    {
        if (Bot.IsCheater)
        {
            //Logger.LogDebug("cheato");
            return;
        }
        calculateRecoil(WeaponInfo.Weapon);
    }

    private float _currentRecoilHorizAngle;
    private float _currentRecoilVertAngle;

    public Vector3 ApplyRecoil(Vector3 lookdirection)
    {
        return Vector.Rotate(lookdirection, _currentRecoilHorizAngle, _currentRecoilVertAngle, 0f);
    }

    private void calculateRecoil(Weapon weapon)
    {
        if (weapon == null)
        {
#if DEBUG
            Logger.LogError("Weapon Null!");
#endif
            return;
        }

        _recoilFinished = false;
        _lastDecayTime = Time.time;
        float addRecoil = SAINPlugin.LoadedPreset.GlobalSettings.Shoot.BOT_RECOIL_ADD;
        float recoilMod = calcRecoilMod();
        float recoilTotal = weapon.RecoilTotal;
        float recoilNum = Mathf.Max(0f, calcRecoilNum(recoilTotal) + addRecoil);
        float calcdRecoil = recoilNum * recoilMod;

        // zzap Rebuild (SAIN rc2 875210db): the whole signed range. The old one-third minimum on both axes made small kicks impossible.
        _currentRecoilVertAngle = Random.Range(-calcdRecoil, calcdRecoil);
        _currentRecoilHorizAngle = Random.Range(-calcdRecoil, calcdRecoil);

#if DEBUG
        if (_debugRecoilLogs)
        {
            Logger.LogDebug(
                $"Recoil! New Recoil: [{_currentRecoilVertAngle}:{_currentRecoilHorizAngle}] "
                    + $"recoilNum: [{recoilNum}] calcdRecoil: [{calcdRecoil}] : "
                    + $"Modifiers [ Add: [{addRecoil}] Multi: [{recoilMod}] Weapon RecoilTotal [{recoilTotal}]] Shoot Modifier: [{Bot.Info.WeaponInfo.FinalModifier}]"
            );
        }
#endif
    }

    private float calcModFromInjury(EInjurySeverity severity)
    {
        switch (severity)
        {
            default:
                return 1f;

            case EInjurySeverity.Injury:
                return 1.15f;

            case EInjurySeverity.HeavyInjury:
                return 1.35f;

            case EInjurySeverity.Destroyed:
                return 1.65f;
        }
    }

    private float calcRecoilMod()
    {
        float recoilMod = 1f * RecoilMultiplier;

        if (Player.IsInPronePose)
        {
            recoilMod *= 0.7f;
        }
        else if (Player.Pose == EPlayerPose.Duck)
        {
            recoilMod *= 0.9f;
        }

        if (BotOwner.WeaponManager?.ShootController?.IsAiming == true)
        {
            recoilMod *= 0.9f;
        }
        if (Bot.Transform.VelocityData.VelocityMagnitudeNormal < 0.1f)
        {
            recoilMod *= 0.85f;
        }
        if (_armsInjured)
        {
            recoilMod *= Mathf.Sqrt(ArmInjuryModifier);
        }

        return recoilMod;
    }

    private float calcRecoilNum(float recoilVal)
    {
        float result = recoilVal / _shootSettings.BOT_RECOIL_BASELINE;
        if (ModDetection.RealismLoaded)
        {
            result = recoilVal / _shootSettings.BOT_RECOIL_BASELINE_REALISM;
        }
        result *= shootModClamped();
        result *= UnityEngine.Random.Range(0.8f, 1.2f);
        return result;
    }

    private float shootModClamped()
    {
        return Mathf.Clamp(_shootModifier, 0.5f, 2f);
    }

    private float _shootModifier
    {
        get { return Bot.Info.WeaponInfo.FinalModifier; }
    }

    private static ShootSettings _shootSettings
    {
        get { return GlobalSettingsClass.Instance.Shoot; }
    }
}
