using EFT;
using EFT.InventoryLogic;
using SAIN.Helpers;
using SAIN.Preset;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class GrenadeThrowDecider : BotSubClass<BotGrenadeManager>, IBotDecisionClass
{
    private const float MIN_THROW_DISPERSION = 0.5f;
    private const float MAX_THROW_DISPERSION = 5f;
    private const float MIN_THROW_DISTANCE_DISPERSION = 10f;
    private const float MAX_THROW_DISTANCE_DISPERSION = 50f;

    private float _nextSayNeedGrenadeTime;
    private float _minThrowDistPercent;
    private float _maxPower
    {
        get { return BotOwner.WeaponManager.Grenades.MaxPower; }
    }

    private float _nextPossibleAttempt;

    private static readonly AIGreandeAng[] _indoorAngles =
    [
        AIGreandeAng.ang15,
        AIGreandeAng.ang25,
        //AIGreandeAng.ang25,
        //AIGreandeAng.ang35,
    ];

    private static readonly AIGreandeAng[] _outdoorAngles =
    [
        AIGreandeAng.ang15,
        AIGreandeAng.ang25,
        AIGreandeAng.ang35,
        AIGreandeAng.ang45,
        //AIGreandeAng.ang55,
        //AIGreandeAng.ang65,
    ];

    private readonly AIGreanageThrowData[] _validThrowsBuffer = new AIGreanageThrowData[6];

    public GrenadeThrowDecider(BotGrenadeManager ThrowWeap)
        : base(ThrowWeap) { }

    // zzap (11/07, same gap as EnemyTalk/GroupTalk): BotBase.Init only subscribes to F6 preset changes, so a newly
    // spawned bot kept the field defaults below and never read its bot type's grenade settings (can throw, frequency,
    // enemy/friend distance, throw while sprinting/at a visible enemy) until the preset was saved in a raid.
    public override void Init()
    {
        var general = SAINPlugin.LoadedPreset?.GlobalSettings?.General;
        if (general != null && Bot.Info?.FileSettings != null)
        {
            applySettings(general.BotsUseGrenades);
        }
        base.Init();
    }

    protected override void UpdatePresetSettings(SAINPresetClass preset)
    {
        applySettings(preset.GlobalSettings.General.BotsUseGrenades);
    }

    private void applySettings(bool botsUseGrenades)
    {
        _grenadesEnabled = botsUseGrenades;

        var sainSettings = Bot.Info.FileSettings;
        _canThrowGrenades = sainSettings.Core.CanGrenade;
        _canThrowAtVisEnemies = sainSettings.Grenade.CAN_THROW_STRAIGHT_CONTACT;
        _canThrowWhileSprint = sainSettings.Grenade.CanThrowWhileSprinting;
        _minEnemyDistToThrow = sainSettings.Grenade.MinEnemyDistance;
        _minFriendlyDistToThrow = sainSettings.Grenade.MinFriendlyDistance;
        _minFriendlyDistToThrow_SQR = _minFriendlyDistToThrow * _minFriendlyDistToThrow;
        _throwGrenadeFreq = sainSettings.Grenade.ThrowGrenadeFrequency;
        _throwGrenadeFreqMax = sainSettings.Grenade.ThrowGrenadeFrequency_MAX;
        // Was 0.66 here, but this method never ran for new bots, so every raid so far used 0 (the arc check below
        // accepts any throw that reaches the target). Kept at 0 so applying the settings does not also cut the
        // upward indoor lobs the zzap grenade tuning was done with (0.66 drops a 15-degree throw ~1m up at 10m).
        _minThrowDistPercent = 0f;

        _blindCornerDistToThrow = 5f;
        _blindCornerDistToLastKnown_Max_SQR = _blindCornerDistToThrow * _blindCornerDistToThrow;
        _checkThrowPos_HeightOffset = 0.25f;
    }

    private bool _grenadesEnabled = true;
    private bool _canThrowGrenades = true;
    private bool _canThrowAtVisEnemies = false;
    private bool _canThrowWhileSprint = false;
    private float _maxTimeSinceUpdatedCanThrow = 120f;
    private float _minEnemyDistToThrow = 8f;
    private float _throwGrenadeFreq = 5f;
    private float _throwGrenadeFreqMax = 10f;
    private float _minFriendlyDistToThrow = 8f;
    private float _minFriendlyDistToThrow_SQR = 64;
    private float _blindCornerDistToThrow = 5f;
    private float _blindCornerDistToLastKnown_Max_SQR = 25f;
    private float _checkThrowPos_HeightOffset = 0.25f;
    private float _maxEnemyDistToCheckThrow = 75f;
    private float _friendlyCloseRecheckTime = 3f;
    private float _sayNeedGrenadeFreq = 10f;
    private float _sayNeedGrenadeChance = 5f;

    public bool GetDecision(Enemy enemy, out string reason)
    {
        if (enemy.IsAI && !GlobalSettings.General.BotVsBotGrenade)
        {
            reason = "noGoodTarget";
            return false;
        }
        if (!_grenadesEnabled || !_canThrowGrenades)
        {
            reason = "grenadesDisabled";
            return false;
        }
        if (BotOwner.WeaponManager?.Grenades.ThrowindNow == true)
        {
            reason = "throwingNow";
            return true;
        }
        if (!CheckCanThrow(out reason))
        {
            return false;
        }
        if (Bot.DoorTactic != null && Bot.DoorTactic.RecentFakeGrenade)
        {
            reason = "afterFakeGrenade";
            return false;
        }
        if (!CanThrowAtEnemy(enemy, out reason))
        {
            return false;
        }
        if (!JudgeSafe(enemy, out reason))
        {
            return false;
        }
        var grenades = BotOwner.WeaponManager.Grenades;
        if (!UseOffensiveGrenade(grenades))
        {
            _nextPossibleAttempt = Time.time + Random.Range(_throwGrenadeFreq, _throwGrenadeFreqMax);
            reason = "noOffensiveNade";
            return false;
        }
        if (!grenades.HaveGrenade)
        {
            _nextPossibleAttempt = Time.time + Random.Range(_throwGrenadeFreq, _throwGrenadeFreqMax);

            if (_nextSayNeedGrenadeTime < Time.time)
            {
                _nextSayNeedGrenadeTime = Time.time + _sayNeedGrenadeFreq;
                Bot.Talk.GroupSay(EPhraseTrigger.NeedFrag, null, true, _sayNeedGrenadeChance);
            }

            reason = "noNades";
            return false;
        }

        // zzap: arc first, dice second. Before, the "worth it?" roll came first and a clear arc was looked for only
        // afterwards, with no pause when there was none - the same unthrowable spot was re-rolled every tick (13th/14th
        // sims: "throw" judged 40-138 times per raid, 6-12 grenades actually thrown). Now: no arc -> wait 1.5s, and
        // more spots are tried (the corner on his path, through the doorway of his room).
        // zzap Rebuild (SAIN rc2 ProjectileFrameBudget): a whole squad looking for an arc in the same frame is a hitch; the rest try next tick
        if (!ArcBudget())
        {
            reason = "arcNextTick";
            return false;
        }
        if (!FindThrowTarget(enemy, out string target))
        {
            _nextPossibleAttempt = Time.time + 1.5f;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("nade.noArc");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) LogJudge($"no clear arc to {enemy.EnemyPlayer?.Profile?.Nickname} ({enemy.KnownPlaces.BotDistanceFromLastKnown:0}m, {(Bot.Memory.Location.UnderRoof ? "indoors" : "outdoors")})");
            reason = "noArc";
            return false;
        }
        if (!JudgeRoll(enemy, out reason))
        {
            return false;
        }
        if (TryThrowGrenade())
        {
            _nextPossibleAttempt = Time.time + Random.Range(_throwGrenadeFreq, _throwGrenadeFreqMax);
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"nade.thrown.{target}");
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"nade.thrown.type.{grenades.grenade?.ThrowType}");
            }
            reason = "startThrow";
            return true;
        }
        _nextPossibleAttempt = Time.time + 0.5f;
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("nade.notReady");
        reason = "notReady";
        return false;
    }

    // ---- zzap grenade judgment (user 2026-09-29, how players decide on live servers): throw when the enemy is NOT seen,
    // his position is roughly known (recent info - "he must have moved there"), and the thrower is really safe (not being
    // shot, the enemy can't rush him during the throw, not badly hurt, no other enemy in sight). Then weigh the situation
    // instead of a flat roll: a camper who hasn't moved, someone indoors (nowhere to run), someone healing/reloading are
    // worth a grenade; old info isn't. Every throw / skip logs why as [Nade].
    private string _stillEnemyId;
    private Vector3 _stillPos;
    private float _stillSince;
    private float _nextJudgeLog;

    private bool JudgeSafe(Enemy enemy, out string reason)
    {
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (settings == null || !settings.GrenadeDiscipline)
        {
            reason = string.Empty;
            return true;
        }
        Vector3? known = enemy.KnownPlaces.LastKnownPosition;
        float time = Time.time;
        if (known != null)
        {
            if (_stillEnemyId != enemy.EnemyProfileId || (known.Value - _stillPos).sqrMagnitude > 1.5f * 1.5f)
            {
                _stillEnemyId = enemy.EnemyProfileId;
                _stillPos = known.Value;
                _stillSince = time;
            }
        }
        float infoAge = enemy.TimeSinceLastKnownUpdated;
        string block = null;
        if (infoAge > settings.GrenadeMaxInfoAge)
        {
            block = $"infoStale({infoAge:0}s)";
        }
        else if (BotOwner.Memory.IsUnderFire)
        {
            block = "underFire";
        }
        else if (enemy.Path.PathLength < settings.GrenadeMinRushDistance)
        {
            block = $"enemyCouldRushMe({enemy.Path.PathLength:0}m path)";
        }
        else if (Bot.Memory.Health.HealthStatus == ETagStatus.BadlyInjured || Bot.Memory.Health.HealthStatus == ETagStatus.Dying)
        {
            block = "imHurt";
        }
        else if (OtherEnemyVisible(enemy))
        {
            block = "otherEnemyVisible";
        }
        if (block != null)
        {
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.CountOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count($"nade.blocked.{block.Split('(')[0]}");
            if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) LogJudge($"no: {block}");
            _nextPossibleAttempt = time + 2f;
            reason = $"notSafe:{block}";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private bool JudgeRoll(Enemy enemy, out string reason)
    {
        var settings = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (settings == null || !settings.GrenadeDiscipline)
        {
            reason = string.Empty;
            return true;
        }
        float time = Time.time;
        float infoAge = enemy.TimeSinceLastKnownUpdated;
        float chance = 0.5f;
        bool logOn = SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn;
        var why = logOn ? new System.Text.StringBuilder() : null;
        float still = time - _stillSince;
        if (still > 6f)
        {
            chance += 0.3f;
            why?.Append($"camping {still:0}s +30 ");
        }
        if (enemy.EnemyPlayer?.Environment == EnvironmentType.Indoor)
        {
            chance += 0.1f;
            why?.Append("indoors +10 ");
        }
        if (enemy.Status.VulnerableAction != SAIN.Models.Enums.EEnemyAction.None)
        {
            chance += 0.15f;
            why?.Append($"{enemy.Status.VulnerableAction} +15 ");
        }
        if (infoAge > 10f)
        {
            chance -= 0.2f;
            why?.Append($"info {infoAge:0}s old -20 ");
        }
        chance = Mathf.Clamp(chance, 0.1f, 0.95f);
        bool go = Random.value < chance;
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(go ? "nade.judge.throw" : "nade.judge.hold");
        if (logOn) LogJudge($"{(go ? "THROW" : "hold")} ({chance:P0}: base 50 {why}) at {enemy.EnemyPlayer?.Profile?.Nickname} {enemy.KnownPlaces.BotDistanceFromLastKnown:0}m, info {infoAge:0.0}s, path {enemy.Path.PathLength:0}m");
        if (!go)
        {
            _nextPossibleAttempt = time + Random.Range(3f, 6f);
            reason = "judgedNotWorthIt";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private string _checkedNade;
    private bool _checkedNadeFits;
    private float _nextNadeCheck;

    /// <summary>
    /// zzap (idea from SAIN 5.0.0-rc4 by Chazut, "FilterOffensiveGrenades"): the grenade for an attack is a frag if the bot carries one,
    /// else a flash when allowed. Asked before HaveGrenade, which refuses a plain smoke: a frag deeper in the gear is still found.
    /// With neither, what the game picked stays - gas from a content mod is meant to be thrown, a plain smoke is refused there.
    /// The gear is searched only while no frag is in the controller, and once in 5 s at most. False = no attack throw.
    /// </summary>
    private bool UseOffensiveGrenade(BotGrenadeController grenades)
    {
        var settings = GlobalSettings.General.Reposition;
        var current = grenades.grenade;
        if (!settings.OffensiveGrenadesOnly || current == null || Rank(current, true) == 2)
        {
            return true;
        }
        if (current.Id == _checkedNade && Time.time < _nextNadeCheck)
        {
            return _checkedNadeFits;
        }
        ThrowWeap best = null;
        int bestRank = 0;
        var inventory = Player?.InventoryController?.Inventory;
        if (inventory == null)
        {
            return true;
        }
        foreach (var item in inventory.GetPlayerItems(EPlayerItems.Equipment))
        {
            if (!Il2.Is<ThrowWeap>(item, out var nade))
            {
                continue;
            }
            int rank = Rank(nade, settings.AttackWithFlash);
            if (rank > bestRank)
            {
                best = nade;
                bestRank = rank;
            }
        }
        if (best != null && current.Id != best.Id)
        {
            grenades.SetThrowParams(best);
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(bestRank == 2 ? "nade.pick.fragInstead" : "nade.pick.flashInstead");
        }
        _checkedNadeFits = best != null || current.ThrowType != ThrowWeapType.flash_grenade;
        _checkedNade = best?.Id ?? current.Id;
        _nextNadeCheck = Time.time + 5f;
        if (!_checkedNadeFits)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("nade.pick.flashRefused");
        }
        return _checkedNadeFits;
    }

    /// <summary>2 = frag, 1 = flash (when allowed), 0 = not for an attack (smoke, gas, dummy).</summary>
    private static int Rank(ThrowWeap nade, bool flash)
    {
        if (nade == null || nade.EmitTime != 0f)
        {
            return 0;
        }
        return nade.ThrowType switch
        {
            ThrowWeapType.frag_grenade when nade.MaxExplosionDistance > 0f => 2,
            ThrowWeapType.flash_grenade when flash && nade.Blindness.y > 0f => 1,
            _ => 0,
        };
    }

    private bool OtherEnemyVisible(Enemy goal)
    {
        var known = Bot.EnemyController?.KnownEnemies;
        if (known == null)
        {
            return false;
        }
        foreach (Enemy other in known)
        {
            if (other != null && !ReferenceEquals(other, goal) && other.IsVisible)
            {
                return true;
            }
        }
        return false;
    }

    private void LogJudge(string text)
    {
        if (Time.time < _nextJudgeLog)
        {
            return;
        }
        _nextJudgeLog = Time.time + 3f;
        if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn) SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat($"[Nade] [{Bot.name}] [{Bot.Info.Personality}] {text}");
    }

    private bool CheckCanThrow(out string reason)
    {
        var weaponManager = BotOwner.WeaponManager;
        if (weaponManager != null)
        {
            if (weaponManager.Selector.IsChanging)
            {
                reason = "changingWeapon";
                return false;
            }
            if (weaponManager.Reload.Reloading)
            {
                reason = "reloading";
                return false;
            }
        }

        if (_nextPossibleAttempt > Time.time)
        {
            reason = "nextAttemptTime";
            return false;
        }
        if (!_canThrowWhileSprint && (Player.IsSprintEnabled || Bot.Mover.Running))
        {
            reason = "running";
            return false;
        }
        if (Player.HandsController.IsInInteractionStrictCheck())
        {
            reason = "handsController Busy";
            return false;
        }
        reason = "canThrow";
        return true;
    }

    private bool CanThrowAtEnemy(Enemy enemy, out string reason)
    {
        if (enemy.IsVisible || enemy.InLineOfSight)
        {
            if (!_canThrowAtVisEnemies)
            {
                reason = "enemyVisible";
                return false;
            }
        }
        // zzap (SAIN 5.0.0 RC5.2): TimeSinceSeen is -1 for an enemy only heard, which read as "seen just now".
        else if (enemy.Seen && enemy.TimeSinceSeen < Bot.Info.FileSettings.Grenade.TimeSinceSeenBeforeThrow)
        {
            reason = "enemySeenRecent";
            return false;
        }
        if (enemy.TimeSinceLastKnownUpdated > _maxTimeSinceUpdatedCanThrow)
        {
            reason = "lastUpdatedTooLong";
            return false;
        }
        var lastKnown = enemy.KnownPlaces.LastKnownPlace;
        if (lastKnown == null)
        {
            reason = "nullLastKnown";
            return false;
        }
        // zzap: with the grenade judgment on, nobody lobs a grenade 60-70m (10/2 sim: arcs tried out to 72m, all failing).
        var discipline = SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.CloseCombat;
        float maxDist = discipline != null && discipline.GrenadeDiscipline
            ? Mathf.Min(_maxEnemyDistToCheckThrow, discipline.GrenadeMaxThrowDistance)
            : _maxEnemyDistToCheckThrow;
        if (lastKnown.DistanceToBot > maxDist)
        {
            reason = "tooFar";
            return false;
        }
        if (lastKnown.DistanceToBot < _minEnemyDistToThrow)
        {
            reason = "tooClose";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    // zzap: indoors a higher lob is fine when the target is far enough - the arc check rejects anything that would clip
    // the ceiling or a frame, so trying it costs nothing but a few raycasts.
    // 10/2 21:37 raid (user: "grenade angles got weird - they bounce off walls"): since Factory counts as indoors (06a2f40)
    // its 20-37m throws only had 5-25 degrees, i.e. fast flat throws that skim and bounce; before, as "outdoors", they
    // were 15-45 degree lobs. A flat 5 degree throw is never a good indoor throw past a few meters - lobs first.
    private static readonly AIGreandeAng[] _indoorAnglesFar =
    [
        AIGreandeAng.ang15,
        AIGreandeAng.ang25,
        AIGreandeAng.ang35,
        AIGreandeAng.ang45,
    ];

    // Rolled through a doorway: a short lob, not a 5 degree fling (lands, then rolls in).
    private static readonly AIGreandeAng[] _flatAngles = [AIGreandeAng.ang15, AIGreandeAng.ang25];
    private static readonly float[] _throughDoorDepths = [1.8f, 1.2f, 2.6f];

    private const int ARC_SEARCHES_PER_FRAME = 2;
    private static int _arcFrame = -1;
    private static int _arcSearches;

    private static bool ArcBudget()
    {
        if (_arcFrame != Time.frameCount)
        {
            _arcFrame = Time.frameCount;
            _arcSearches = 0;
        }
        if (_arcSearches >= ARC_SEARCHES_PER_FRAME)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("nade.arcNextTick");
            return false;
        }
        _arcSearches++;
        return true;
    }

    private bool FindThrowTarget(Enemy enemy, out string target)
    {
        target = null;
        EnemyPlace lastKnown = enemy.KnownPlaces.LastKnownPlace;
        if (lastKnown == null)
        {
            return false;
        }
        Vector3 lastKnownPos = lastKnown.Position;
        if (!CheckFriendlyDistances(lastKnownPos))
        {
            return false;
        }
        bool indoors = Bot.Memory.Location.UnderRoof;
        var angles = indoors ? (lastKnown.DistanceToBot >= 6f ? _indoorAnglesFar : _indoorAngles) : _outdoorAngles;
        if (TryThrowToPos(lastKnownPos, "LastKnownPosition", lastKnown.DistanceToBot, angles))
        {
            target = "lastKnown";
            return true;
        }
        if (CheckCanThrowBlindCorner(enemy, lastKnownPos))
        {
            target = "blindCorner";
            return true;
        }
        // zzap: he's in a room behind an open door near us -> roll it in through the doorway (lands 1.2-2.6m inside),
        // the way players clear a room they can't see into. Only where our own blast can't reach us.
        if (Bot.DoorTactic != null && Bot.DoorTactic.DoorToward(enemy, out Vector3 doorCenter, out Vector3 intoRoom))
        {
            Vector3 from = Bot.Transform.WeaponData.WeaponRoot;
            Vector3 chest = Bot.Position + Vector3.up * 1.2f;
            foreach (float depth in _throughDoorDepths)
            {
                Vector3 point = doorCenter + intoRoom * depth;
                bool wall = Physics.Linecast(point + Vector3.up * 0.3f, chest, LayersMaskController.HighPolyWithTerrainMask);
                if ((point - Bot.Position).magnitude < SAIN.SAINComponent.Classes.Tactics.OwnGrenadeTracker.DANGER_RADIUS && !wall)
                {
                    continue;
                }
                if (CanThrowAGrenade(from, point + Vector3.up * _checkThrowPos_HeightOffset, _flatAngles))
                {
                    target = "throughDoor";
                    return true;
                }
            }
        }
        return false;
    }

    private bool CheckCanThrowBlindCorner(Enemy enemy, Vector3 lastKnownPos)
    {
        Vector3? blindCorner = enemy.VisiblePathPoint;
        if (blindCorner == null)
        {
            return false;
        }
        Vector3 blindCornerPos = blindCorner.Value;
        float sqrMag = (blindCornerPos - lastKnownPos).sqrMagnitude;
        if (sqrMag > _blindCornerDistToLastKnown_Max_SQR)
        {
            return false;
        }
        if (!CheckFriendlyDistances(blindCornerPos))
        {
            return false;
        }
        if (TryThrowToPos(blindCornerPos, "BlindCornerToEnemy", Mathf.Sqrt(sqrMag), AIGreandeAng.ang15, AIGreandeAng.ang5))
        {
            return true;
        }
        return false;
    }

    private bool TryThrowToPos(Vector3 pos, string posString, float distance, params AIGreandeAng[] possibleAngles)
    {
        pos += Vector3.up * _checkThrowPos_HeightOffset;
        var weaponRoot = Bot.Transform.WeaponData.WeaponRoot;
        Vector3 throwDir = (pos - Bot.Position).normalized;
        float dispersion = GetThrowDispersion(distance);
        float heightJitter = GetHeightJitter(distance);
        Vector3 targetPos = Randomize(pos, throwDir, dispersion) + Vector3.up * heightJitter;

        return CanThrowAGrenade(weaponRoot, targetPos, possibleAngles);
    }

    private float GetThrowDispersion(float range)
    {
        float dispersionMin = MIN_THROW_DISPERSION;
        if (range <= MIN_THROW_DISTANCE_DISPERSION)
        {
            return dispersionMin;
        }
        float dispersionMax = MAX_THROW_DISPERSION;
        if (range >= MAX_THROW_DISTANCE_DISPERSION)
        {
            return dispersionMax;
        }
        range = Mathf.Clamp(range, MIN_THROW_DISTANCE_DISPERSION, MAX_THROW_DISTANCE_DISPERSION);
        float num = MAX_THROW_DISTANCE_DISPERSION - MIN_THROW_DISTANCE_DISPERSION;
        float num2 = range - MIN_THROW_DISTANCE_DISPERSION;
        float ratio = num2 / num;
        float result = Mathf.Lerp(dispersionMin, dispersionMax, ratio);
        return result;
    }

    private Vector3 Randomize(Vector3 target, Vector3 targetDirectionNormal, float dispersion)
    {
        Vector3 lateral = Vector3.Cross(targetDirectionNormal, Vector3.up).normalized;
        float lateralOffset = Random.Range(-dispersion * 0.5f, dispersion * 0.5f);
        float depthOffset = Random.Range(-dispersion, dispersion);

        return target + (targetDirectionNormal * depthOffset) + (lateral * lateralOffset);
    }

    private float GetHeightJitter(float distance)
    {
        float t = Mathf.InverseLerp(5f, 30f, distance);

        float maxJitter = Mathf.Lerp(0.05f, 0.40f, t);

        if (Bot.Memory.Location.UnderRoof)
        {
            maxJitter *= 0.5f;
        }

        float skill = Mathf.Clamp01(Bot.Info.Profile.DifficultyModifier);
        maxJitter *= Mathf.Lerp(1.1f, 0.85f, skill);

        return Random.Range(-maxJitter, maxJitter);
    }

    private bool TryThrowGrenade()
    {
        var grenades = BotOwner.WeaponManager.Grenades;
        if (!grenades.ReadyToThrow)
        {
            return false;
        }

        if (!grenades.AIGreanageThrowData.IsUpToDate())
        {
            return false;
        }

        return grenades.DoThrow();
    }

    private bool CanThrowAGrenade(Vector3 from, Vector3 target, params AIGreandeAng[] possibleAngles)
    {
        if (_nextPossibleAttempt > Time.time)
        {
            return false;
        }

        if (!_canThrowWhileSprint && (Player.IsSprintEnabled || Bot.Mover.Running))
        {
            return false;
        }

        if (!CheckFriendlyDistances(target))
        {
            _nextPossibleAttempt = Time.time + _friendlyCloseRecheckTime;
            return false;
        }

        if (possibleAngles == null || possibleAngles.Length == 0)
        {
            return false;
        }

        int validCount = 0;

        for (int i = 0; i < possibleAngles.Length; i++)
        {
            AIGreandeAng angle = possibleAngles[i];
            AIGreanageThrowData data = AIGrenadeHelper.CanThrowGrenade2(from, target, _maxPower * 0.9f, angle, -1f, _minThrowDistPercent);

            if (data.CanThrow)
            {
                _validThrowsBuffer[validCount] = data;
                validCount++;
            }
        }

        if (validCount == 0)
        {
            return false;
        }

        int bestIndex = 0;
        float bestForce = _validThrowsBuffer[0].Force;

        for (int i = 1; i < validCount; i++)
        {
            if (_validThrowsBuffer[i].Force < bestForce)
            {
                bestForce = _validThrowsBuffer[i].Force;
                bestIndex = i;
            }
        }

        int chosenIndex;

        if (Random.value < GetThrowBestRange())
        {
            chosenIndex = bestIndex;
        }
        else
        {
            chosenIndex = Random.Range(0, validCount);
        }

        AIGreanageThrowData chosen = _validThrowsBuffer[chosenIndex];
        Bot.Reposition.ApplyFuseChoice(ref chosen, from, target);
        BotOwner.WeaponManager.Grenades.SetThrowData(chosen);
        return true;
    }

    private bool CheckFriendlyDistances(Vector3 target)
    {
        var members = Bot.Squad.Members;
        if (members == null || members.Count <= 1)
        {
            return true;
        }

        foreach (var member in members.Values)
        {
            if (member != null && (member.Position - target).sqrMagnitude < _minFriendlyDistToThrow_SQR)
            {
                return false;
            }
        }

        return true;
    }

    private float GetThrowBestRange()
    {
        return Mathf.Lerp(0.40f, 0.80f, Bot.Info.Profile.DifficultyModifier);
    }
}
