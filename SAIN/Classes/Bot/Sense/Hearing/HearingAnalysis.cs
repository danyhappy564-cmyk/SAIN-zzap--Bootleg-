using EFT;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories;
using SAIN.SAINComponent;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.Classes.Bot.Sense.Hearing;

public class HearingAnalysis(HearingSensor hearingSensor) : BotSubClass<HearingSensor>(hearingSensor), IBotClass
{
    public bool CheckIfSoundHeard(AISoundData sound)
    {
        if (ShallLimitAI(sound))
        {
            return false;
        }

        if (UsesGaitRange(sound))
        {
            return CheckGaitFootstep(sound);
        }

        if (!sound.IsGunShot && !DoIDetectFootsteps(sound))
        {
            return false;
        }

        if ((sound.Sound.Position - sound.Sound.PlayerComponent.Position).sqrMagnitude > 5f * 5f)
        {
            return false;
        }

        float EnvironmentModifier = CalcEnvironmentMod(sound);
        float ConditionModifier = CalcConditionMod(sound.SoundType);
        float OcclusionModifier = CalcOcclusionMod(sound.Enemy, sound.SoundType);
        float FinalModifier = Mathf.Clamp(
            1.0f * EnvironmentModifier * ConditionModifier * OcclusionModifier * Bot.Info.Difficulty.HearingDistanceModifier,
            _settings.HEAR_MODIFIER_MIN_CLAMP,
            _settings.HEAR_MODIFIER_MAX_CLAMP
        );
        float FinalRange = sound.Sound.Range * sound.Sound.Volume * FinalModifier;
        float floorMod = CalcFloorMod(sound);
        if (floorMod < 1f)
        {
            bool countOn = SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn;
            if (countOn && sound.PlayerDistance <= FinalRange)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("sound.floor.applied");
            }
            if (sound.PlayerDistance <= FinalRange && sound.PlayerDistance > FinalRange * floorMod)
            {
                if (countOn)
                {
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"sound.floor.cut.{(sound.IsGunShot ? "gun" : "other")}");
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("sound.floor.cut");
                }
                return false;
            }
        }
        if (sound.PlayerDistance > FinalRange)
        {
            return false;
        }

        return true;
    }

    /// <summary>zzap (2026-11-29, COMET P01 by Chazut): another bot's footstep or sprint is judged by its gait (FootstepGaitRange).</summary>
    private bool UsesGaitRange(AISoundData sound)
    {
        return _settings.GaitFootstepRange
            && sound.IsAI
            && (sound.SoundType == SAINSoundType.FootStep || sound.SoundType == SAINSoundType.Sprint)
            && sound.Sound.PlayerComponent != null;
    }

    private bool CheckGaitFootstep(AISoundData sound)
    {
        var source = sound.Sound.PlayerComponent;
        if ((sound.Sound.Position - source.Position).sqrMagnitude > 5f * 5f)
        {
            return false;
        }
        var player = source.Player;
        bool sprint = sound.SoundType == SAINSoundType.Sprint || player?.IsSprintEnabled == true;
        bool low = player != null && (player.PoseLevel < 0.6f || player.IsInPronePose);
        var gait = FootstepGaitRange.GaitOf(sprint, low, source.Transform.VelocityData.VelocityMagnitudeNormal);
        float range = FootstepGaitRange.ClearRange(gait, _settings.GaitQuietStepRange, _settings.GaitWalkStepRange, _settings.GaitSprintStepRange);
        bool headset = Bot.PlayerComponent.Equipment.GearInfo.HasEarPiece;
        float effective = range * GaitListenerMod(headset) * CalcEnvironmentMod(sound) * CalcOcclusionMod(sound.Enemy, sound.SoundType) * CalcFloorMod(sound);
        float chance = FootstepGaitRange.Chance(sound.PlayerDistance, effective, headset);
        bool heard = chance > 0f && Random.value < chance;
        if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"sound.gait.{gait}.{(heard ? "heard" : "missed")}");
        }
        return heard;
    }

    /// <summary>The listener's own gear and state (CalcConditionMod's non-gunshot part), without the difficulty and hearing-sense
    /// distance multipliers: the gait range is already the distance (COMET P01: no second distance multiplier).</summary>
    private float GaitListenerMod(bool headset)
    {
        float modifier = headset ? 1f : _settings.HEAR_MODIFIER_NO_EARS;
        if (Bot.PlayerComponent.Equipment.GearInfo.HasHeavyHelmet)
        {
            modifier *= _settings.HEAR_MODIFIER_HEAVY_HELMET;
        }
        if (Bot.Memory.Health.Dying && !Bot.Memory.Health.OnPainKillers)
        {
            modifier *= _settings.HEAR_MODIFIER_DYING;
        }
        if (Player.IsSprintEnabled)
        {
            modifier *= _settings.HEAR_MODIFIER_SPRINT;
        }
        if (Player.HeavyBreath)
        {
            modifier *= _settings.HEAR_MODIFIER_HEAVYBREATH;
        }
        return modifier;
    }

    // zzap remake5 (2026-10-11 review): SAIN's occlusion only knew "in line of sight or not" - a step one floor up sounded like
    // a step behind the next wall, and the door tactic's "third party within 25 m" counted people a floor away (Labs, Reserve
    // bunkers, Interchange). Indoors (bot under a roof), out of sight, a height difference of a floor muffles the sound:
    // footsteps and other noises ~half (two floors: 0.3), gunshots only from two floors (0.85). Outdoors (hills) nothing changes.
    private const float FLOOR_HEIGHT = 2.5f;
    private const float TWO_FLOORS = 5.5f;

    private float CalcFloorMod(AISoundData sound)
    {
        var enemy = sound.Enemy;
        var source = sound.Sound.PlayerComponent;
        if (enemy == null || source == null || enemy.InLineOfSight || !Bot.Memory.Location.UnderRoof)
        {
            return 1f;
        }
        float dy = Mathf.Abs(source.Position.y - Bot.Position.y);
        if (dy < FLOOR_HEIGHT)
        {
            return 1f;
        }
        bool twoFloors = dy >= TWO_FLOORS;
        // 10/12 sim (Factory): 336 of 655 attenuated sounds went unheard, 270 of them gunshots - a shot one floor up/down was cut
        // at 80 % range, though in game a gunshot carries through a floor or two of a building like Factory, and far shots are
        // already filtered by the distance bands (HearingSensor.ShallReactToGunshot). One floor: no cut for shots; two+: slight.
        if (sound.IsGunShot)
        {
            return twoFloors ? 0.85f : 1f;
        }
        return twoFloors ? 0.3f : 0.5f;
    }

    /// <summary>Same floor test for other code (door tactic third party): true when the two are a floor or more apart indoors.</summary>
    public static bool OtherFloor(BotComponent bot, Vector3 other)
    {
        return bot != null && bot.Memory.Location.UnderRoof && Mathf.Abs(other.y - bot.Position.y) >= FLOOR_HEIGHT;
    }

    private static HearingSettings _settings
    {
        get { return GlobalSettingsClass.Instance.Hearing; }
    }

    private float CalcBunkerVolumeReduction(AISoundData sound)
    {
        var botLocation = Bot.PlayerComponent.AIData.PlayerLocation;
        var enemyLocation = sound.HeardPlayerComponent.AIData.PlayerLocation;

        bool botinBunker = botLocation.InBunker;
        bool playerinBunker = enemyLocation.InBunker;
        if (botinBunker != playerinBunker)
        {
            return _settings.BUNKER_REDUCTION_COEF;
        }
        if (botinBunker)
        {
            float diff = Mathf.Abs(botLocation.BunkerDepth - enemyLocation.BunkerDepth);
            if (diff > 0)
            {
                return _settings.BUNKER_ELEV_DIFF_COEF;
            }
        }
        return 1f;
    }

    private bool DoIDetectFootsteps(AISoundData sound)
    {
        bool hasheadPhones = Bot.PlayerComponent.Equipment.GearInfo.HasEarPiece;
        float closehearing = hasheadPhones ? _settings.HEAR_CHANCE_MIN_DIST_HEADPHONES : _settings.HEAR_CHANCE_MIN_DIST;
        float distance = sound.PlayerDistance;
        if (distance <= closehearing)
        {
            return true;
        }

        float farhearing = hasheadPhones
            ? SAINPlugin.LoadedPreset.GlobalSettings.Hearing.MaxFootstepAudioDistance
            : SAINPlugin.LoadedPreset.GlobalSettings.Hearing.MaxFootstepAudioDistanceNoHeadphones;
        if (distance > farhearing)
        {
            return false;
        }

        float minimumChance = 0f;
        if (hasheadPhones)
        {
            if (distance < farhearing * _settings.HEAR_CHANCE_MIDRANGE_COEF)
            {
                minimumChance += _settings.HEAR_CHANCE_MIDRANGE_MINCHANCE_HEADPHONES;
            }
            else
            {
                minimumChance += _settings.HEAR_CHANCE_LONGRANGE_MINCHANCE_HEADPHONES;
            }
            if (sound.SoundType != SAINSoundType.FootStep)
            {
                minimumChance += _settings.HEAR_CHANCE_HEADPHONES_OTHERSOUNDS;
            }
        }

        if (Bot.PlayerComponent.Transform.VelocityData.VelocityMagnitudeNormal < _settings.HEAR_CHANCE_NOTMOVING_VELOCITY)
        {
            minimumChance += hasheadPhones
                ? _settings.HEAR_CHANCE_NOTMOVING_MINCHANCE_HEADPHONES
                : _settings.HEAR_CHANCE_NOTMOVING_MINCHANCE;
        }

        if (Bot.HasEnemy && Bot.GoalEnemy.EnemyProfileId == sound.Sound.PlayerComponent.ProfileId)
        {
            minimumChance += hasheadPhones
                ? _settings.HEAR_CHANCE_CURRENTENEMY_MINCHANCE_HEADPHONES
                : _settings.HEAR_CHANCE_CURRENTENEMY_MINCHANCE;
        }

        float num = farhearing - closehearing;
        float num2 = distance - closehearing;
        float chanceToHear = 1f - num2 / num;
        chanceToHear *= 100f;

        chanceToHear = Mathf.Clamp(chanceToHear, minimumChance, 100f);
        return EFTMath.RandomBool(chanceToHear);
    }

    private static float CalcOcclusionMod(Enemy Enemy, SAINSoundType SoundType)
    {
        if (Enemy.InLineOfSight)
        {
            return 1f;
        }
        switch (SoundType)
        {
            case SAINSoundType.Shot:
                return _settings.GUNSHOT_OCCLUSION_MOD;

            case SAINSoundType.SuppressedShot:
                return _settings.GUNSHOT_OCCLUSION_MOD_SUPP;

            case SAINSoundType.Sprint:
                return _settings.FOOTSTEP_OCCLUSION_MOD_SPRINT;

            case SAINSoundType.FootStep:
                if (Enemy.EnemyPlayer?.IsSprintEnabled == true)
                {
                    return _settings.FOOTSTEP_OCCLUSION_MOD_SPRINT;
                }
                return _settings.FOOTSTEP_OCCLUSION_MOD;

            default:
                return _settings.OTHER_OCCLUSION_MOD;
        }
    }

    private float CalcEnvironmentMod(AISoundData sound)
    {
        if (Player.AIData.EnvironmentId == sound.EnvironmentId)
        {
            return 1f;
        }
        float envMod = sound.IsGunShot ? _settings.GUNSHOT_ENVIR_MOD : _settings.FOOTSTEP_ENVIR_MOD;
        float bunkerMod = CalcBunkerVolumeReduction(sound);
        float result = envMod * bunkerMod;
        result = Mathf.Clamp(result, _settings.MIN_ENVIRONMENT_MOD, 1f);
        return result;
    }

    private float CalcConditionMod(SAINSoundType SoundType)
    {
        float modifier = 1f;
        float? currentHearSense = BotOwner?.Settings?.Current?.CurrentHearingSense;

        if (currentHearSense != null)
        {
            modifier *= currentHearSense.Value;
        }

        modifier *= Bot.Info.FileSettings.Core.HearingDistanceMulti;

        if (SoundType != SAINSoundType.Shot)
        {
            if (!Bot.PlayerComponent.Equipment.GearInfo.HasEarPiece)
            {
                modifier *= _settings.HEAR_MODIFIER_NO_EARS;
            }
            if (Bot.PlayerComponent.Equipment.GearInfo.HasHeavyHelmet)
            {
                modifier *= _settings.HEAR_MODIFIER_HEAVY_HELMET;
            }
            if (Bot.Memory.Health.Dying && !Bot.Memory.Health.OnPainKillers)
            {
                modifier *= _settings.HEAR_MODIFIER_DYING;
            }
            if (Player.IsSprintEnabled)
            {
                modifier *= _settings.HEAR_MODIFIER_SPRINT;
            }
            if (Player.HeavyBreath)
            {
                modifier *= _settings.HEAR_MODIFIER_HEAVYBREATH;
            }
        }

        return modifier;
    }

    private bool ShallLimitAI(AISoundData sound)
    {
        if (!sound.Enemy.IsAI)
        {
            return false;
        }

        var aiLimit = GlobalSettingsClass.Instance.General.AILimit;
        if (!aiLimit.LimitAIvsAIGlobal)
        {
            return false;
        }

        if (!aiLimit.LimitAIvsAIHearing)
        {
            return false;
        }

        var enemyPlayer = sound.Sound.PlayerComponent;
        if (Bot.GoalEnemy?.EnemyProfileId == enemyPlayer.ProfileId)
        {
            return false;
        }

        var enemyBot = enemyPlayer.BotComponent;
        float maxRange;
        if (enemyBot == null)
        {
            if (enemyPlayer.BotOwner?.Memory.GoalEnemy?.ProfileId == Bot.ProfileId)
            {
                return false;
            }
            maxRange = GetMaxRange(Bot.CurrentAILimit);
        }
        else
        {
            if (enemyBot.GoalEnemy?.EnemyProfileId == Bot.ProfileId)
            {
                return false;
            }
            maxRange = GetMaxRange(enemyBot.CurrentAILimit);
        }

        if (sound.PlayerDistance <= maxRange)
        {
            return false;
        }
        return true;
    }

    private static float GetMaxRange(AILimitSetting aiLimit)
    {
        var maxHearingRanges = GlobalSettingsClass.Instance.General.AILimit.MaxHearingRanges;

        if (maxHearingRanges.TryGetValue(aiLimit, out float maxRange))
        {
            return maxRange;
        }

        return float.MaxValue;
    }
}
