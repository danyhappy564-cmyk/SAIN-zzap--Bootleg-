using SAIN.Helpers;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class GrenadeVelocityTracker : MonoBehaviour
{
#if SPT5
    public GrenadeVelocityTracker(System.IntPtr pointer)
        : base(pointer) { }
#endif

    public Vector3 Velocity { get; private set; }
    public float VelocityMagnitude { get; private set; }

    private const float GRENADE_UPDATE_FREQUENCY = 0.5f;

    public void Awake()
    {
        _grenade = this.GetComponent<Grenade>();
#if SPT5
        NativeEvents.Add<Il2CppSystem.Action<Throwable>>(_grenade, "DestroyEvent", _grenade.add_DestroyEvent, GrenadeDestroyed);
#else
        _grenade.DestroyEvent += GrenadeDestroyed;
#endif
#if SPT5
        _rigidBody = _grenade.Rigidbody;
#else
        _rigidBody = (Rigidbody)_rigidBodyField.GetValue(_grenade);
#endif
    }

    public void Update()
    {
        if (_grenade == null)
        {
            return;
        }

        if (_rigidBody == null)
        {
            GrenadeDestroyed(_grenade);
            return;
        }
        if (_nextUpdateTime < Time.time)
        {
            _nextUpdateTime = Time.time + GRENADE_UPDATE_FREQUENCY;
            Velocity = _rigidBody.velocity;
            VelocityMagnitude = Velocity.magnitude;
            //Logger.LogInfo($"Grenade {_grenade.Id} Velocity [{Velocity}] Magnitude: [{VelocityMagnitude}]");
        }
    }

    private Rigidbody _rigidBody;
    private Grenade _grenade;

    static GrenadeVelocityTracker()
    {
#if !SPT5
        _rigidBodyField = AccessTools.Field(typeof(Throwable), "Rigidbody");
#endif
    }

    private void GrenadeDestroyed(Throwable grenade)
    {
        if (grenade != null)
        {
#if SPT5
            NativeEvents.Remove<Il2CppSystem.Action<Throwable>>(grenade, "DestroyEvent", grenade.remove_DestroyEvent, GrenadeDestroyed);
#else
            grenade.DestroyEvent -= GrenadeDestroyed;
#endif
        }
        Destroy(this);
    }

#if !SPT5
    private static FieldInfo _rigidBodyField;
#endif
    private float _nextUpdateTime;
}

public class GrenadeReactionClass : BotSubClass<BotGrenadeManager>, IBotClass
{
    /// <summary>
    /// Distance at which a grenade is tracked at all. Whether the bot reacts is governed separately
    /// by GRENADE_REACT_DISTANCE.
    /// </summary>
    private const float MAX_ENEMY_GRENADE_DIST_TOCARE = 125f;

    /// <summary>
    /// Distance at which a tracked grenade is worth reacting to.
    /// </summary>
    private const float GRENADE_REACT_DISTANCE = 18f;

    /// <summary>
    /// zzap (SAIN 5.0.0-rc4, own fix by Fums): a grenade the bot already runs from stays the danger up to here. With one ring it
    /// ran out of 18 m, turned back toward the thrower, was inside again and turned round, until the blast.
    /// </summary>
    private const float GRENADE_RELEASE_DISTANCE = 23f;

    /// <summary>
    /// Beyond this range, cover between the bot and the blast is enough to justify holding position.
    /// Closer than this a frag still reaches around most things, so the bot moves regardless.
    /// </summary>
    private const float OCCLUSION_TRUST_DISTANCE = 7f;

    /// <summary>
    /// Inside this range the blast is the only thing that matters, so every personality breaks
    /// straight out of it. Pushing through a grenade at your feet is suicide, not aggression.
    /// </summary>
    private const float BLAST_OVERRIDE_DISTANCE = 6f;

    /// <summary>
    /// Angle squadmates are fanned apart by, so a group does not pile into one escape route.
    /// </summary>
    private const float SQUAD_FAN_ANGLE = 35f;

    /// <summary>
    /// Base chance a bot notices a given grenade, before difficulty scaling.
    /// </summary>
    private const float BASE_NOTICE_CHANCE = 0.8f;

    /// <summary>
    /// How long a CS gas canister still gets the normal Scatter/Push dodge after being thrown,
    /// before bots give up trying to outrun something that lingers far longer than a frag and just
    /// accept it instead. Also how long TickGasExposure waits before its first application, so this
    /// is a straight tradeoff: shorter gets bots into the exposure debuff (and out of the way of
    /// Flashed preempting the dodge) sooner, but a dodge that's already succeeded by then just means
    /// TickGasExposure's own radius check finds them clear and does nothing anyway. Went 4s -> 2s ->
    /// 5s across same-day field feedback: 4s read too long at first, but 2s turned out too short once
    /// tested - combat-layer-to-actually-fleeing takes longer in practice than expected, so a 2s
    /// window mostly expired before the bot had physically started moving away.
    /// </summary>
    private const float GAS_DODGE_WINDOW = 5f;

    /// <summary>
    /// Radius counted as "standing in the cloud" for TickGasExposure below. Started at Manimal-CSGas's
    /// own Plugin.GasMaxRadius default (8) but that read noticeably wider than the cloud felt in
    /// practice, so trimmed to 5, then to 4 on further field feedback (2026-09-21) - retune this one
    /// constant if it still feels off either way.
    /// </summary>
    private const float GAS_EXPOSURE_RADIUS = 4f;

    /// <summary>
    /// Once a bot counts as in the gas, it only counts as out again past this distance. With a single
    /// radius the 2026-09-25 field log showed bots hovering right at the edge flipping in/out every
    /// few seconds ("exited: now 4.0m" / "entered: 4.0m" pairs), each exit dropping the Flashed layer
    /// 3s later and restarting the ramp - seen in game as the gas state "snapping off" mid-fight.
    /// Still well inside Manimal-CSGas's own 8m max cloud radius.
    /// </summary>
    private const float GAS_EXIT_RADIUS = 6f;

    /// <summary>
    /// How long after being thrown a CS gas canister affects anyone standing in it at full strength
    /// (it then fades out over GAS_FADE_TIME). Matches the item's own EmitTime override (30) in Manimal-CSGas's
    /// ServerModFiles/db/CustomItems/cs_gas_grenade.json, not a guess - and, critically, not tied to
    /// the actual canister object's lifetime the way the old Scatter/Push reaction was (that
    /// coupling is what caused the stuck-forever bug this whole feature replaces).
    /// </summary>
    private const float GAS_EXPOSURE_WINDOW = 30f;

    /// <summary>
    /// Longer duration + less frequent refresh than the original 1.5s/1s pair, on purpose: SAINFlashedLayer
    /// (priority 85) outranks SAINAvoidThreatLayer (80), so the instant TickGasExposure applies a flash
    /// it preempts whatever Scatter/Push dodge was mid-play - refreshing every second never gave the
    /// dodge window a chance to run (2026-09-21 field report: "no time to dodge, flashed immediately").
    /// TickGasExposure below now waits out GAS_DODGE_WINDOW before its first application for that reason.
    /// Since 2026-09-24 these only keep the Flashed state/layer alive (the stat penalty is the separate
    /// intensity-ramped gas modifier, see GAS_RAMP_IN_TIME), so GAS_FLASH_DURATION is effectively how
    /// long blind behaviour lingers after the bot steps out of the cloud.
    /// </summary>
    private const float GAS_FLASH_REFRESH_INTERVAL = 2f;
    private const float GAS_FLASH_DURATION = 3f;

    /// <summary>
    /// BlackDiv-zzap--Bootleg-'s six custom WildSpawnType roles (WildSpawnTypeExtensions.BDTypeEnums
    /// in that mod's source - blackDivLead/Assault/Breacher/Support, bossWedge, blackDivIb). Black
    /// Division's concept mandates a full gas mask, so they neither dodge nor get the exposure
    /// debuff from CS gas at all - everyone else still does. Hardcoded here rather than referencing
    /// BlackDiv's assembly directly, since SAIN has no dependency on it and must keep working
    /// without it installed.
    /// </summary>
    private static readonly HashSet<int> BLACK_DIVISION_ROLES = [848420, 848421, 848422, 848423, 848424, 848426];

    /// <summary>
    /// zzap Rebuild: the game's own Black Division bots don't all wear a mask (face gear chance 74-97%), so apart from that mod's
    /// roles the mask on the bot's face decides, for any bot type. Ids: M53A1, SOTR, GP-5, GP-7, MRC, Respirator.
    /// </summary>
    private static readonly HashSet<string> GAS_MASKS =
    [
        "689b880fff8b4adc420f5b56",
        "689b404db49f27df1c0873f6",
        "5b432c305acfc40019478128",
        "60363c0c92ec1c31037959f5",
        "6a83168651cfbe231b091a0f",
        "59e7715586f7742ee5789605",
    ];

    private bool IsGasProof => BLACK_DIVISION_ROLES.Contains((int)Bot.Info.Profile.WildSpawnType) || WearsGasMask();

    private bool WearsGasMask()
    {
        var mask = Bot.Player?.InventoryController?.Inventory?.Equipment?.GetSlot(EFT.InventoryLogic.EquipmentSlot.FaceCover)?.ContainedItem;
        return mask != null && GAS_MASKS.Contains(mask.TemplateId.ToString());
    }

    public GrenadeTrackerClass DangerGrenade { get; private set; }
    public Vector3? GrenadeDangerPoint
    {
        get { return DangerGrenade?.DangerPoint; }
    }

    public Dictionary<Throwable, GrenadeTrackerClass> EnemyGrenadesList { get; private set; } = [];

    public GrenadeReactionClass(BotGrenadeManager ThrowWeap)
        : base(ThrowWeap) { }

    public override void Init()
    {
        var grenadeController = BotManagerComponent.Instance.GrenadeController;
        grenadeController.OnGrenadeCollision += GrenadeCollision;
        grenadeController.OnGrenadeThrown += EnemyGrenadeThrown;
        grenadeController.OnGrenadeDangerUpdated += GrenadeDangerUpdated;
        CatchUpOnActiveGasGrenades(grenadeController);
        base.Init();
    }

    /// <summary>
    /// A bot that spawns mid-raid (wave spawns, reinforcement calls, APBS-style continuous
    /// spawning) never receives OnGrenadeThrown for a CS gas canister thrown before it existed -
    /// that event fires exactly once, at the moment of the throw, to whichever bots already exist
    /// then. Since a CS gas cloud lingers for up to GAS_EXPOSURE_WINDOW seconds (vs. a frag's
    /// ~3.5s), a newly-spawned bot walking into an already-active cloud is a real, likely gap -
    /// unlike a frag, which is long gone by the time reinforcements would matter. Runs once here at
    /// Init, not per tick, so the cost is one scan of the map's currently-live grenades (typically
    /// 0-5) per bot spawn, not a per-frame cost.
    /// </summary>
    private void CatchUpOnActiveGasGrenades(GrenadeController grenadeController)
    {
        // Everything this method tracks is CS gas by definition (see the IsCsGasGrenade filter
        // below) - Black Division is fully immune to it, so there is nothing for them to catch up
        // on here at all.
        if (IsGasProof)
        {
            return;
        }
        foreach (Throwable throwable in grenadeController.ActiveGrenades.Keys)
        {
            if (
                !Il2.Is<Grenade>(throwable, out var grenade)
                || grenade.ProfileId == Bot.ProfileId
                || !IsCsGasGrenade(grenade)
                || EnemyGrenadesList.ContainsKey(grenade)
            )
            {
                continue;
            }
            // No thrower/landing-distance gate here (unlike EnemyGrenadeThrown) - if it's still
            // live and it's gas, just track it; ManualUpdate/UpdateDangerGrenade already ignore
            // anything outside GRENADE_REACT_DISTANCE, so a tracker for a canister on the far side
            // of the map is inert, not wrong.
            EnemyGrenadesList.Add(
                grenade,
                new GrenadeTrackerClass(Bot, grenade, grenade.transform.position, GetReactionTime(), RollWillNotice())
            );
#if SPT5
            NativeEvents.Add<Il2CppSystem.Action<Throwable>>(grenade, "DestroyEvent", grenade.add_DestroyEvent, RemoveGrenade);
#else
            grenade.DestroyEvent += RemoveGrenade;
#endif
        }
    }

    public override void ManualUpdate()
    {
        foreach (var tracker in EnemyGrenadesList.Values)
        {
            tracker?.Update();
        }
        UpdateDangerGrenade();
        TickGasExposure();
        base.ManualUpdate();
    }

    /// <summary>
    /// Standing inside an active gas canister's cloud degrades the bot's accuracy/vision/hearing with a
    /// penalty that builds up while exposed and fades after leaving (_gasIntensity, applied through
    /// BotFlashedClass.SetGasIntensity), and past GAS_LAYER_THRESHOLD also keeps the Flashed layer's
    /// blind behaviour running - instead of the old approach of treating the canister as a live blast
    /// threat for its whole lifetime. Bounded by construction: once the bot leaves the cloud or the
    /// cloud has fully faded (GAS_EXPOSURE_WINDOW + GAS_FADE_TIME), intensity decays to 0 and the flash
    /// stops being refreshed. No dependency on the canister object ever actually being destroyed.
    ///
    /// Scans every tracked grenade (EnemyGrenadesList), not just DangerGrenade (the single "closest
    /// current threat" slot the Scatter/Push reaction uses) - with several grenades in flight at
    /// once, DangerGrenade keeps getting reassigned to whichever one is momentarily closest, which
    /// starved this of a refresh whenever a nearer frag briefly took the slot and made the exposure
    /// debuff flicker on and off despite the bot never actually leaving the gas (2026-09-21 field
    /// report). Checking the whole list instead means a closer frag no longer interrupts it.
    /// </summary>
    private void TickGasExposure()
    {
        if (IsGasProof)
        {
            return;
        }
        // Hysteresis: a bot already in the gas only counts as out once past GAS_EXIT_RADIUS.
        float radius = _inGas ? GAS_EXIT_RADIUS : GAS_EXPOSURE_RADIUS;
        GrenadeTrackerClass danger = null;
        float cloudStrength = 0f;
        foreach (var tracker in EnemyGrenadesList.Values)
        {
            if (
                tracker == null
                || !IsCsGasGrenade(tracker.Grenade)
                // Wait out the dodge window before the first application - TickGasExposure would
                // otherwise fire on the very first tick a canister lands, and since the Flashed layer
                // outranks AvoidThreat, that preempts the Scatter/Push dodge before it gets to run at
                // all (2026-09-21 field report).
                || tracker.TimeSinceThrown < GAS_DODGE_WINDOW
                || (Bot.Position - tracker.DangerPoint).sqrMagnitude > radius * radius
            )
            {
                continue;
            }
            // Strongest cloud the bot is standing in wins (a fresh canister next to a fading one).
            float strength = GasCloudStrength(tracker.TimeSinceThrown);
            if (strength > cloudStrength)
            {
                cloudStrength = strength;
                danger = tracker;
            }
        }
        _inGas = danger != null;

        // Exposure intensity ramps up while in the cloud and back down after leaving it, instead of
        // the flat on/off flashbang penalty this used to reuse - the stat penalty itself scales with
        // it (BotFlashedClass.SetGasIntensity). It is capped by the cloud's own strength, which fades
        // out after GAS_EXPOSURE_WINDOW, so a bot standing in a thinning cloud eases off with it
        // instead of the effect cutting out at exactly 30s. Real elapsed time rather than a per-tick
        // step, since this class doesn't tick every frame; clamped so a long gap (bot asleep, just
        // woke) can't jump the whole ramp at once.
        float now = Time.time;
        float dt = _lastGasTickTime < 0f ? 0f : Mathf.Min(now - _lastGasTickTime, GAS_MAX_TICK_DELTA);
        _lastGasTickTime = now;
        if (_gasIntensity < cloudStrength)
        {
            _gasIntensity = Mathf.Min(cloudStrength, _gasIntensity + (dt / GAS_RAMP_IN_TIME));
        }
        else if (_gasIntensity > cloudStrength)
        {
            _gasIntensity = Mathf.Max(cloudStrength, _gasIntensity - (dt / GAS_RAMP_OUT_TIME));
        }
        Bot.Flashed.SetGasIntensity(_gasIntensity);

        if (danger == null)
        {
            return;
        }
        // Flashed layer (Search/Track/BlindFire behaviour) only while the exposure is at or above
        // GAS_LAYER_THRESHOLD, so a bot that only brushes the edge of the cloud doesn't flip straight
        // into blind behaviour, and a fading cloud lets the bot out of it once it thins enough.
        // applyModifiers: false - the fixed flashbang penalty would bypass the ramp above; the scaled
        // gas penalty is the only stat change gas applies.
        if (_gasIntensity >= GAS_LAYER_THRESHOLD && _nextGasFlashTime <= now)
        {
            _nextGasFlashTime = now + GAS_FLASH_REFRESH_INTERVAL;
            // First exposure goes through ApplyFlash (remembers enemy spot, adds search point, arms
            // blind-fire delay); while still flashed only extend the duration, otherwise the
            // blind-fire timer resets every refresh and the bot never shoots back from inside the gas.
            if (Bot.Flashed.IsFlashed)
            {
                Bot.Flashed.RefreshFlash(GAS_FLASH_DURATION, false);
            }
            else
            {
                Bot.Flashed.ApplyFlash(GAS_FLASH_DURATION, danger.DangerPoint, false);
            }
        }
        if (_nextGasCoughTime <= Time.time)
        {
            _nextGasCoughTime = Time.time + GAS_COUGH_INTERVAL;
            // Same trigger/mask combo Manimal-CSGas itself uses for the player's cough
            // (OnBreath + a Dying mask selects the heaviest cough/wheeze voice bank) - bots never got
            // this because that mod's exposure logic only ever touches Singleton<GameWorld>.Instance
            // .MainPlayer, never AI. Bot.Talk.Say already rate-limits/dedupes internally; the interval
            // here is just pacing so it doesn't try every tick.
            Bot.Talk.Say(EPhraseTrigger.OnBreath, ETagStatus.Dying, false, false);
        }
    }

    /// <summary>
    /// How strong a canister's cloud still is, 0-1: full strength up to GAS_EXPOSURE_WINDOW (the
    /// canister's emit time), then fading linearly to nothing over GAS_FADE_TIME - the cloud keeps
    /// hanging around and thins out after emission stops rather than vanishing (confirmed in game,
    /// 2026-09-25). Before this, exposure simply stopped at 30s, while bots were often still standing
    /// in visible smoke at full intensity.
    /// </summary>
    private static float GasCloudStrength(float timeSinceThrown)
    {
        if (timeSinceThrown <= GAS_EXPOSURE_WINDOW)
        {
            return 1f;
        }
        return Mathf.Clamp01(1f - ((timeSinceThrown - GAS_EXPOSURE_WINDOW) / GAS_FADE_TIME));
    }

    /// <summary>
    /// Seconds after GAS_EXPOSURE_WINDOW over which the cloud's strength fades from full to nothing.
    /// Starting value; retune if the effect outlasts (or ends before) the visible smoke.
    /// </summary>
    private const float GAS_FADE_TIME = 15f;

    private const float GAS_COUGH_INTERVAL = 3.5f;

    /// <summary>
    /// Exposure ramp (2026-09-24): seconds of continuous exposure to go from nothing to the full
    /// flashbang-strength penalty, and seconds after leaving the cloud to recover from full back to
    /// nothing. Recovery is deliberately slower than onset - eyes/lungs keep burning after stepping
    /// out. Starting points, not field-tuned yet; retune these two if it builds or clears too fast.
    /// </summary>
    private const float GAS_RAMP_IN_TIME = 4f;
    private const float GAS_RAMP_OUT_TIME = 8f;

    /// <summary>
    /// Exposure intensity at which the Flashed layer (blind Search/Track/BlindFire behaviour) starts
    /// being kept active. With GAS_RAMP_IN_TIME = 4s this is ~1.4s of standing in the cloud.
    /// </summary>
    private const float GAS_LAYER_THRESHOLD = 0.35f;

    private const float GAS_MAX_TICK_DELTA = 0.5f;
    private bool _inGas;
    private float _gasIntensity;
    private float _lastGasTickTime = -1f;
    private float _nextGasFlashTime;
    private float _nextGasCoughTime;

    private void UpdateDangerGrenade()
    {
        GrenadeTrackerClass closest = null;
        float closestSqrDist = float.MaxValue;
        Vector3 botPosition = Bot.Position;

        foreach (var tracker in EnemyGrenadesList.Values)
        {
            if (tracker?.Grenade == null || !tracker.CanReact || NeverReacts(tracker))
            {
                continue;
            }
            float sqrDist = (tracker.DangerPoint - botPosition).sqrMagnitude;
            bool dodging = tracker == DangerGrenade;
            float radius = dodging ? GRENADE_RELEASE_DISTANCE : GRENADE_REACT_DISTANCE;
            if (sqrDist < radius * radius && sqrDist < closestSqrDist)
            {
                closestSqrDist = sqrDist;
                closest = tracker;
            }
        }

        // zzap (10/14 sim, user screenshots: a bot's own short indoor throw bounced off the wall back toward him and he walked
        // into it on his way to cover - Dueleus t=266-273, killed by his own frag): our own grenade, once it has left the hand
        // and lies within OWN_REACT_RADIUS in the open, is dodged like an enemy one.
        GrenadeTrackerClass own = OwnGrenadeDanger(botPosition, out float ownSqr);
        if (own != null && ownSqr < closestSqrDist)
        {
            closestSqrDist = ownSqr;
            closest = own;
        }

        if (closest == null)
        {
            // Confirms the avoid-grenade reaction actually clears once the grenade is gone, instead
            // of leaving the bot stuck not-shooting/prone indefinitely - only logs when there was
            // something to clear, so this stays silent on every ordinary tick with no grenade around.
            if (DangerGrenade != null)
            {
                Logger.LogWarning($"[GrenadeReaction] [{Bot.name}] danger cleared after [{Reaction}] - resuming normal behavior.");
            }
            DangerGrenade = null;
            Reaction = EGrenadeReaction.None;
            return;
        }

        if (DangerGrenade == closest && closestSqrDist > GRENADE_REACT_DISTANCE * GRENADE_REACT_DISTANCE && !_keptPastRing)
        {
            _keptPastRing = true;
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("grenade.keptPast18m");
        }
        if (DangerGrenade != closest)
        {
            _keptPastRing = false;
            DangerGrenade = closest;
            SetReaction(GetReaction(), closestSqrDist);
            return;
        }

        // Always route through SetReaction, including a None result, even while DangerGrenade is
        // unchanged - SetReaction already no-ops when the value hasn't actually changed, but the old
        // "only call it for a non-None result" guard here meant a same-object transition INTO None
        // (e.g. the gas dodge window in GetReaction expiring) never got applied and Reaction stayed
        // stuck at whatever it was last set to. Found via the same stuck-reaction investigation that
        // added the gas dodge window in the first place.
        SetReaction(GetReaction(), closestSqrDist);
    }

    private bool _keptPastRing;

    // zzap (SAIN 5.0.0-rc4 by Chazut and ArchangelWTF): squadmates running from one grenade do not all pick the same spot.
    private const float MATE_RANGE = 25f;
    private const float SHARED_SPOT = 3f;
    private Vector3 _escapeGoal;
    private Grenade _escapeFrom;
    private float _escapeUntil;

    /// <summary>A squadmate near by is on its way to this spot from the same grenade.</summary>
    public bool SharesDestination(Vector3 point)
    {
        var members = Bot.Squad?.Members;
        Grenade grenade = DangerGrenade?.Grenade;
        if (members == null || members.Count <= 1 || grenade == null)
        {
            return false;
        }
        foreach (var mate in members.Values)
        {
            if (mate == null || mate == Bot || mate.IsDead || !mate.BotActive
                || (mate.Position - Bot.Position).sqrMagnitude > MATE_RANGE * MATE_RANGE)
            {
                continue;
            }
            var other = mate.Grenade?.GrenadeReactionClass;
            if (other == null || other._escapeUntil <= Time.time || other._escapeFrom != grenade
                || Mathf.Abs(point.y - other._escapeGoal.y) > 1.5f)
            {
                continue;
            }
            Vector3 offset = point - other._escapeGoal;
            if (offset.x * offset.x + offset.z * offset.z < SHARED_SPOT * SHARED_SPOT)
            {
                return true;
            }
        }
        return false;
    }

    public void RecordEscape(Vector3 point, float until)
    {
        _escapeFrom = DangerGrenade?.Grenade;
        _escapeGoal = point;
        _escapeUntil = until;
    }

    public void ReleaseEscape()
    {
        _escapeFrom = null;
        _escapeUntil = 0f;
    }

    private const float OWN_REACT_RADIUS = 6f;
    // zzap (10/14 21:07 sim, Factory self-kill Bot8): the dodge ended as soon as the bot got 6 m away (or a crate came between),
    // the fall-back decision came back 1.5 s before the blast and walked it back to the grenade. Once dodging, it stays the
    // danger within 10 m, seen or not, until it goes off.
    private const float OWN_KEEP_RADIUS = 10f;
    private const float OWN_MIN_AGE = 0.7f;

    private sealed class OwnGrenade
    {
        public Grenade Grenade;
        public float ThrowTime;
        public GrenadeTrackerClass Tracker;
    }

    private readonly List<OwnGrenade> _ownGrenades = new();

    /// <summary>The bot's own nearest live grenade lying within OWN_REACT_RADIUS with nothing solid between it and the bot's
    /// chest (one it already dodges: within OWN_KEEP_RADIUS, wall or not). Its tracker follows the grenade (DangerPoint = where it is now). Bounded: at most 4, dropped when gone / 8 s old.</summary>
    private GrenadeTrackerClass OwnGrenadeDanger(Vector3 botPosition, out float sqrDist)
    {
        sqrDist = float.MaxValue;
        GrenadeTrackerClass best = null;
        for (int i = _ownGrenades.Count - 1; i >= 0; i--)
        {
            OwnGrenade o = _ownGrenades[i];
            float age = Time.time - o.ThrowTime;
            if (o.Grenade == null || age > 8f)
            {
                _ownGrenades.RemoveAt(i);
                continue;
            }
            if (age < OWN_MIN_AGE)
            {
                continue; // still leaving the hand
            }
            Vector3 g = o.Grenade.transform.position;
            float sq = (g - botPosition).sqrMagnitude;
            bool dodging = o.Tracker != null;
            float radius = dodging ? OWN_KEEP_RADIUS : OWN_REACT_RADIUS;
            if (sq > radius * radius || sq >= sqrDist)
            {
                continue;
            }
            if (!dodging && Physics.Linecast(g + Vector3.up * 0.3f, botPosition + Vector3.up * 1.2f, LayersMaskController.HighPolyWithTerrainMask))
            {
                continue;
            }
            if (o.Tracker == null)
            {
                o.Tracker = new GrenadeTrackerClass(Bot, o.Grenade, g, 0.1f, true);
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("ownGrenade.dodge");
                if (SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogOn)
                {
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.LogCloseCombat(
                        $"[Nade] [{Bot.name}] own grenade {Mathf.Sqrt(sq):0.0}m away {age:0.0}s after the throw, in the open -> dodge it (decision {Bot.Decision.CurrentCombatDecision})");
                }
            }
            o.Tracker.DangerPoint = g;
            sqrDist = sq;
            best = o.Tracker;
        }
        return best;
    }

    /// <summary>
    /// Grenades GetReaction() would answer None for no matter what: plain smoke, and CS gas once its
    /// dodge window has passed (or always, for Black Division). They used to still compete for the
    /// DangerGrenade slot purely on distance, so a lingering old gas canister a couple of metres away
    /// could take the slot from a freshly thrown grenade further out and silently cancel the dodge
    /// for it - and two similar-distance canisters (one fresh, one old) made the reaction flip
    /// Scatter/None several times a second (2026-09-24 field log: one bot flipped 5 times inside a
    /// single 10s window). Gas exposure is handled by TickGasExposure scanning the whole list, not
    /// through this slot, so skipping them here changes nothing there.
    /// </summary>
    private bool NeverReacts(GrenadeTrackerClass tracker)
    {
        if (IsCsGasGrenade(tracker.Grenade))
        {
            return IsGasProof || tracker.TimeSinceThrown >= GAS_DODGE_WINDOW;
        }
        return Il2.Is<SmokeGrenade>(tracker.Grenade)
            || tracker.Grenade.GrenadeSettings.CollisionSound == GrenadeSettings.CollisionSounds.smoke;
    }

    private void SetReaction(EGrenadeReaction reaction, float sqrDistance)
    {
        if (Reaction == reaction)
        {
            return;
        }
        Reaction = reaction;
        Logger.LogWarning($"[GrenadeReaction] [{Bot.name}] reaction [{reaction}] at [{Mathf.Sqrt(sqrDistance)}m].");
    }

    public EGrenadeReaction Reaction { get; private set; }

    public bool ShallAvoidGrenade()
    {
        return DangerGrenade != null && Reaction != EGrenadeReaction.None;
    }

    /// <summary>
    /// True when the currently tracked danger is CS gas rather than a real explosive. AvoidGrenadeAction
    /// uses this to skip its "go prone, can't outrun the blast" fallback - that logic is timed off
    /// EstimatedTimeRemaining's frag-tuned fuse constant, which reads 0 (i.e. "no time left") within a
    /// few seconds of a CS gas canister landing since gas has no real fuse to count down. Without this
    /// check, any bot within BLAST_URGENT_DISTANCE would drop prone almost immediately instead of
    /// visibly scattering during its GAS_DODGE_WINDOW (2026-09-21 field report: looked like bots weren't
    /// reacting to gas at all, when they were actually just flopping down in place).
    /// </summary>
    public bool DangerIsCsGas => IsCsGasGrenade(DangerGrenade?.Grenade);

    /// <summary>
    /// Seconds before the current danger grenade is expected to go off, or zero when there is none.
    /// </summary>
    public float EstimatedTimeRemaining
    {
        get { return DangerGrenade?.EstimatedTimeRemaining ?? 0f; }
    }

    /// <summary>
    /// True when solid geometry sits between the bot and the blast. Fragments do not turn corners, so
    /// a bot already behind something has far less reason to abandon its position than the raw
    /// distance suggests.
    /// </summary>
    public bool BlastIsOccluded()
    {
        Vector3? danger = GrenadeDangerPoint;
        if (danger == null)
        {
            return false;
        }

        Vector3 from = Bot.Transform.WeaponRoot;
        Vector3 to = danger.Value + (Vector3.up * 0.1f);
        Vector3 direction = to - from;
        float distance = direction.magnitude;
        if (distance < 0.1f)
        {
            return false;
        }
        return Physics.Raycast(from, direction.normalized, distance, LayersMaskController.HighPolyWithTerrainMask);
    }

    /// <summary>
    /// Identifies Manimal-CSGas's canister as precisely as SAIN can from just the world Grenade
    /// object it tracks (no TemplateId/Item reference reachable from there - see the long comment
    /// on IsCsGasGrenade's only call sites for why). SmokeGrenade + not flagged as real smoke is, in
    /// practice, unique to this specific item in the current modlist: vanilla smoke always reports
    /// CollisionSound == smoke, and nothing else installed shares this combination.
    /// </summary>
    private static bool IsCsGasGrenade(Grenade grenade)
    {
        return Il2.Is<SmokeGrenade>(grenade) && grenade.GrenadeSettings.CollisionSound != GrenadeSettings.CollisionSounds.smoke;
    }

    private EGrenadeReaction GetReaction()
    {
        // Real smoke (CollisionSound == smoke) is never a threat - no reaction, ever.
        if (DangerGrenade.Grenade?.GrenadeSettings.CollisionSound == GrenadeSettings.CollisionSounds.smoke)
        {
            return EGrenadeReaction.None;
        }

        if (IsCsGasGrenade(DangerGrenade.Grenade))
        {
            // Black Division's concept mandates a full gas mask (BLACK_DIVISION_ROLES) - they don't
            // even dodge, let alone get the exposure debuff in TickGasExposure.
            if (IsGasProof)
            {
                return EGrenadeReaction.None;
            }

            // Confirmed via a field log (2026-09-21): the canister's CollisionSound isn't "smoke"
            // (it's a modded item, not vanilla smoke), so it fell through as a live frag-type threat
            // and, because it sits and keeps emitting far longer than a frag's near-instant
            // destruction, bots got stuck re-triggering Scatter/Push against it for the rest of its
            // lifetime - fleeing/going prone and not shooting the whole time. Give it the normal
            // short dodge (2026-09-21 follow-up: an outright ignore made bots stand still and eat it
            // instead) for a few seconds after the throw, then accept it - standing there dodging
            // something that lingers for tens of seconds isn't realistic either. Actual exposure
            // while standing in the cloud is handled separately by TickGasExposure/BotFlashedClass,
            // bounded on its own terms and not tied to this reaction at all.
            return DangerGrenade.TimeSinceThrown < GAS_DODGE_WINDOW ? EGrenadeReaction.Scatter : EGrenadeReaction.None;
        }

        // Any other SmokeGrenade-based item (a variant this modlist doesn't have yet, or real smoke
        // that somehow isn't flagged smoke) - treat like real smoke, never a threat. Only
        // IsCsGasGrenade's specific combination gets the dodge+exposure handling above by design;
        // falling into the frag-panic path below for anything SmokeGrenade-based is exactly the bug
        // class this whole feature exists to avoid.
        if (Il2.Is<SmokeGrenade>(DangerGrenade.Grenade))
        {
            return EGrenadeReaction.None;
        }

        float distance = (Bot.Position - (GrenadeDangerPoint ?? Bot.Position)).magnitude;
        if (distance > OCCLUSION_TRUST_DISTANCE && BlastIsOccluded())
        {
            return EGrenadeReaction.None;
        }

        if (distance < BLAST_OVERRIDE_DISTANCE)
        {
            return EGrenadeReaction.Scatter;
        }

        switch (Bot.Info.Personality)
        {
            case EPersonality.Wreckless:
            case EPersonality.GigaChad:
            case EPersonality.Chad:
                return Bot.GoalEnemy != null ? EGrenadeReaction.Push : EGrenadeReaction.Scatter;

            case EPersonality.Rat:
            case EPersonality.Coward:
            case EPersonality.Timmy:
                return EGrenadeReaction.Retreat;

            case EPersonality.SnappingTurtle:
                return EGrenadeReaction.Relocate;

            default:
                return EGrenadeReaction.Scatter;
        }
    }

    /// <summary>
    /// Direction the bot should break in, pointing away from the blast. Squadmates reacting to the
    /// same grenade are fanned apart so a group does not pile into one escape route and eat the next one.
    /// </summary>
    public Vector3 GetEscapeDirection()
    {
        Vector3 dangerPoint = GrenadeDangerPoint ?? Bot.Position;
        Vector3 away = Bot.Position - dangerPoint;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f)
        {
            // Standing on top of it, so any direction beats staying put.
            away = -Bot.LookDirection;
            away.y = 0f;
        }
        away = away.normalized;

        // Aggressive bots advance on the thrower, but only once clear of the blast, and only if the
        // thrower is not on the far side of the grenade.
        if (
            Reaction == EGrenadeReaction.Push
            && (Bot.Position - dangerPoint).sqrMagnitude > BLAST_OVERRIDE_DISTANCE * BLAST_OVERRIDE_DISTANCE
        )
        {
            Enemy goalEnemy = Bot.GoalEnemy;
            if (goalEnemy != null)
            {
                Vector3 toEnemy = goalEnemy.EnemyPosition - Bot.Position;
                toEnemy.y = 0f;
                if (toEnemy.sqrMagnitude > 0.01f)
                {
                    toEnemy = toEnemy.normalized;
                    if (Vector3.Dot(away, toEnemy) > 0f)
                    {
                        away = (away + toEnemy).normalized;
                    }
                }
            }
        }

        int fanIndex = GetSquadFanIndex();
        if (fanIndex == 0)
        {
            return away;
        }

        // Alternate left/right of the escape vector, widening with each additional member.
        float angle = SQUAD_FAN_ANGLE * ((fanIndex + 1) / 2) * (fanIndex % 2 == 0 ? 1f : -1f);
        return Quaternion.Euler(0f, angle, 0f) * away;
    }

    /// <summary>
    /// Stable per-bot slot within its squad, so the fan direction does not flip between frames.
    /// </summary>
    private int GetSquadFanIndex()
    {
        var squad = Bot.Squad;
        if (squad?.BotInGroup != true)
        {
            return 0;
        }

        int index = 0;
        string myId = Bot.ProfileId;
        foreach (string memberId in squad.Members.Keys)
        {
            if (memberId == myId)
            {
                return index;
            }
            index++;
        }
        return 0;
    }

    public override void Dispose()
    {
        var grenadeController = BotManagerComponent.Instance.GrenadeController;
        grenadeController.OnGrenadeCollision -= GrenadeCollision;
        grenadeController.OnGrenadeThrown -= EnemyGrenadeThrown;
        grenadeController.OnGrenadeDangerUpdated -= GrenadeDangerUpdated;

        foreach (var tracker in EnemyGrenadesList.Values)
        {
            if (tracker?.Grenade != null)
            {
#if SPT5
                NativeEvents.Remove<Il2CppSystem.Action<Throwable>>(tracker.Grenade, "DestroyEvent", tracker.Grenade.remove_DestroyEvent, RemoveGrenade);
#else
                tracker.Grenade.DestroyEvent -= RemoveGrenade;
#endif
            }
        }

        EnemyGrenadesList.Clear();
        base.Dispose();
    }

    public void EnemyGrenadeThrown(Grenade grenade, Vector3 dangerPoint, string profileId)
    {
        if (Bot != null && profileId == Bot.ProfileId)
        {
            // zzap: remember our own grenade (fuse timing, never walk into it).
            SAIN.SAINComponent.Classes.Tactics.OwnGrenadeTracker.Add(profileId, grenade, dangerPoint);
            if (_ownGrenades.Count < 4 && !IsCsGasGrenade(grenade) && !Il2.Is<SmokeGrenade>(grenade))
            {
                _ownGrenades.Add(new OwnGrenade { Grenade = grenade, ThrowTime = Time.time });
            }
            return;
        }
        if (Bot == null || !Bot.BotActive)
        {
            return;
        }
        // Black Division is fully immune to CS gas (gas mask) - never worth tracking it for them at
        // all. Every other grenade type still gets tracked normally.
        if (IsCsGasGrenade(grenade) && IsGasProof)
        {
            return;
        }

        Enemy enemy = Bot.EnemyController.GetEnemy(profileId, false);
        bool throwerIsKnownAndClose = enemy != null && enemy.RealDistance <= MAX_ENEMY_GRENADE_DIST_TOCARE;
        bool landingNearMe = (dangerPoint - Bot.Position).sqrMagnitude <= MAX_ENEMY_GRENADE_DIST_TOCARE * MAX_ENEMY_GRENADE_DIST_TOCARE;

        if (!EnemyGrenadesList.ContainsKey(grenade) && (throwerIsKnownAndClose || landingNearMe))
        {
            EnemyGrenadesList.Add(grenade, new GrenadeTrackerClass(Bot, grenade, dangerPoint, GetReactionTime(), RollWillNotice()));
#if SPT5
            NativeEvents.Add<Il2CppSystem.Action<Throwable>>(grenade, "DestroyEvent", grenade.add_DestroyEvent, RemoveGrenade);
#else
            grenade.DestroyEvent += RemoveGrenade;
#endif
            return;
        }
        BotOwner.BewareGrenade.AddGrenadeDanger(dangerPoint, grenade);
    }

    private void GrenadeCollision(Grenade grenade, float maxRange)
    {
        if (EnemyGrenadesList.TryGetValue(grenade, out var Tracker))
        {
            Tracker?.CheckHeardGrenadeCollision(maxRange);
        }
    }

    private void GrenadeDangerUpdated(Grenade grenade, Vector3 Danger)
    {
        if (EnemyGrenadesList.TryGetValue(grenade, out var Tracker))
        {
            Tracker.UpdateGrenadeDanger(Danger);
        }
    }

    private void RemoveGrenade(Throwable grenade)
    {
        if (grenade != null)
        {
#if SPT5
            NativeEvents.Remove<Il2CppSystem.Action<Throwable>>(grenade, "DestroyEvent", grenade.remove_DestroyEvent, RemoveGrenade);
#else
            grenade.DestroyEvent -= RemoveGrenade;
#endif
            EnemyGrenadesList.Remove(grenade);
        }
        // Confirms the tracker actually gets cleaned up when the grenade object is destroyed - if a
        // bot's reaction never clears (2026-09-21 field report), the first thing to rule out is
        // whether Grenade.DestroyEvent fires at all for an enemy-thrown grenade, or the tracker
        // outlives the grenade and keeps feeding UpdateDangerGrenade() a stale DangerGrenade forever.
        Logger.LogWarning($"[GrenadeReaction] [{Bot.name}] grenade removed from tracker, [{EnemyGrenadesList.Count}] remaining.");
    }

    private bool RollWillNotice()
    {
        float chance = Mathf.Clamp01(BASE_NOTICE_CHANCE * Bot.Info.Profile.DifficultyModifier);
        return Random.value <= chance;
    }

    public float GetReactionTime()
    {
        float reactionTime = 0.25f;
        reactionTime /= Bot.Info.Profile.DifficultyModifier;
        reactionTime *= Random.Range(0.75f, 1.25f);
        return Mathf.Clamp(reactionTime, 0.2f, 1f);
    }
}
