using SAIN.Helpers;
using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.HandBook;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using SAIN.BotController.Classes;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Patches.Medical;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.Preset.Shared.Models.Preset.Personalities;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Memory;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap 8.2 (from COMET 1.3.0 A14 by Chazut, MIT - "fight withdrawal" and "conflict avoidance", Shared/FightWithdrawal.cs,
/// Shared/ConflictAvoidance.cs, Client/FightWithdrawalAdapter.cs, Client/ConflictAvoidanceAdapter.cs).
/// Withdrawal: a setback in a fight - a squadmate seen going down, being outnumbered, or running low on usable ammunition - gets
/// one personal roll by personality (Coward 75 %, Rat 60 %, Normal 30 %, Chad / GigaChad / Wreckless 10 %, scaled by how bad the
/// setback is, plus valuable cargo and being on the way out). On a hit the bot runs to cover away from the threat and toward its
/// squad, holds it, and stops firing at a target that is not shooting at it or facing it. The decision is remembered for the
/// whole fight (target changes included), so it does not flip back and forth.
/// Avoidance: a bot that sees an enemy first - one who has not shot at it for a minute - while carrying valuable cargo or heading
/// out (Rats and Cowards also an AI scav who has not noticed them) may let him pass unseen or break contact.
/// zzap 1.1.3 (user 2026-12-28, lifting the P15 hold for these two only): a wound the bot has nothing to treat with is a setback too, and
/// a badly hurt bot may avoid a contact it saw first. Both end the usual way (25 s in cover, then the enemy is let go), so the hand-over
/// to the overhaul mod after a fight is unchanged.
/// </summary>
public sealed class ContactAvoidance
{
    [Flags]
    private enum Cause
    {
        None = 0,
        AllyLost = 1,
        LastAlly = 2,
        SquadWiped = 4,
        Outnumbered = 8,
        LowAmmo = 16,
        Untreated = 32,
    }

    private enum Avoid
    {
        None,
        LetPass,
        BreakContact,
    }

    private sealed class Encounter
    {
        public float LastDecision = float.NegativeInfinity;
        public float Until;
        public Avoid Action;

        public bool FirstDecision(float now)
        {
            bool fresh = now - LastDecision > 60f;
            LastDecision = now;
            if (fresh)
            {
                Action = Avoid.None;
            }
            return fresh;
        }

        public bool Continue(float now, bool danger, bool looking, bool canWithdraw)
        {
            if (now >= Until || danger || Action == Avoid.LetPass && looking || Action == Avoid.BreakContact && !canWithdraw)
            {
                Action = Avoid.None;
            }
            return Action != Avoid.None;
        }
    }

    private static readonly Cause[] Priority = [Cause.SquadWiped, Cause.LastAlly, Cause.AllyLost, Cause.Outnumbered, Cause.Untreated, Cause.LowAmmo];
    private static readonly EquipmentSlot[] FightingSlots = [EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster];
    private static readonly EquipmentSlot[] CargoSlots = [EquipmentSlot.Backpack, EquipmentSlot.Pockets, EquipmentSlot.TacticalVest];
    private static readonly List<Item> _cargo = new(48);

    // Withdrawal memory: one fight (same squad, evidence within 60 s).
    private string _reason = "";
    private float _until;
    private bool _settled;
    private bool _announced;
    private float _lastEvidence = float.NegativeInfinity;
    private object _group;
    private Cause _rolled;
    private Cause _loss;
    private readonly HashSet<string> _fallen = [];
    private float _lastLossAt = float.NegativeInfinity;
    private string _attacker = "";
    private float _nextSample;
    private float _nextSupplies;
    private float _since;
    private bool _lowAmmo;
    private bool _untreated;
    private float _nextWounds;

    // Withdrawal movement.
    private CoverPoint _destination;
    private CoverPoint _rejected;
    private float _nextMove;
    private bool _arrived;
    private float _fireUntil;

    // Withdrawal without cover: a short route away from the threat.
    private NavMeshPath _escape;
    private Vector3 _escapeEnd;
    private float _escapeStartRange;
    private float _nextEscape;
    private int _escapeProbe;
    private Vector3 _escapeProgress;
    private float _escapeProgressAt;
    private static readonly float[] EscapeAngles = [0f, 30f, -30f, 60f, -60f, 85f, -85f];

    // Avoidance: one personal roll per enemy per minute, declined rolls included.
    private readonly Dictionary<string, Encounter> _encounters = [];
    private string _avoided;
    private ECombatDecision _expected = ECombatDecision.None;
    private int _decidedFrame = -10;

    private float _cargoUntil;
    private int _cargoThreshold;
    private bool _valuable;

    private static ContactAvoidanceSettings Settings => GlobalSettingsClass.Instance?.General?.ContactAvoidance;

    private static bool Eligible(BotComponent bot, ContactAvoidanceSettings s) =>
        s != null && s.ChanceScale > 0f && bot != null && !bot.IsDead && bot.BotActive && (!s.PmcOnly || bot.Info.Profile.IsPMC);

    private bool WithdrawalActive(float now) => _reason.Length > 0 && now < _until;

    // ---------------------------------------------------------------- squad loss

    /// <summary>Squad.memberWasKilled: every squadmate who saw the body fall (80 m, in front, clear line) remembers the loss.</summary>
    public static void SquadMemberDied(Squad squad, Player dead, IPlayer attacker)
    {
        var s = Settings;
        if (s == null || !s.Withdraw || !s.WithdrawOnLoss || s.ChanceScale <= 0f || squad?.Members == null || dead == null)
        {
            return;
        }
        int survivors = 0;
        foreach (var mate in squad.Members.Values)
        {
            if (mate != null && mate.ProfileId != dead.ProfileId && !mate.IsDead)
            {
                survivors++;
            }
        }
        foreach (var bot in squad.Members.Values)
        {
            if (bot == null || bot.ProfileId == dead.ProfileId || !Eligible(bot, s) || bot.GameEnding)
            {
                continue;
            }
            Vector3 eye = bot.Transform.EyePosition;
            Vector3 to = dead.Position + Vector3.up * 0.9f - eye;
            if (to.sqrMagnitude > 80f * 80f || Vector3.Dot(bot.Player.LookDirection, to.normalized) < 0.45f
                || Physics.Linecast(eye, eye + to, LayersMaskController.HighPolyWithTerrainMask))
            {
                TacticDiagnostics.Count("withdraw.lossUnseen");
                continue;
            }
            string killer = attacker?.ProfileId ?? "";
            if (killer.Length > 0 && (!bot.EnemyController.Enemies.TryGetValue(killer, out var seen) || !seen.IsVisible))
            {
                killer = "";
            }
            bot.Decision.Avoidance.Death(Time.time, bot.Squad?.Members, dead.ProfileId, Math.Max(0, survivors - 1), killer);
            TacticDiagnostics.Count("withdraw.lossSeen");
        }
    }

    private void Contact(float now, object squad)
    {
        if (!ReferenceEquals(_group, squad) || now - _lastEvidence > 60f || now < _lastEvidence)
        {
            _group = squad;
            _rolled = _loss = Cause.None;
            _fallen.Clear();
            _attacker = _reason = "";
            _lastLossAt = float.NegativeInfinity;
            _nextSample = _nextSupplies = _nextWounds = _since = now;
            _untreated = false;
            _announced = false;
        }
        _lastEvidence = now;
    }

    private void Death(float now, object squad, string mate, int livingAllies, string attacker)
    {
        Contact(now, squad);
        if (mate.Length == 0 || !_fallen.Add(mate))
        {
            return;
        }
        bool multiple = now - _lastLossAt <= 60f;
        _lastLossAt = now;
        _attacker = attacker;
        _loss = livingAllies > 0 ? Cause.AllyLost : multiple ? Cause.SquadWiped : Cause.LastAlly;
        _nextSample = now;
    }

    private Cause NewCause(float now, bool outnumbered, bool lowAmmo, bool countLoss, bool untreated)
    {
        Cause signals = countLoss && now - _lastLossAt <= 30f ? _loss : Cause.None;
        if (outnumbered)
        {
            signals |= Cause.Outnumbered;
        }
        if (lowAmmo)
        {
            signals |= Cause.LowAmmo;
        }
        if (untreated)
        {
            signals |= Cause.Untreated;
        }
        Cause fresh = signals & ~_rolled;
        _rolled |= signals;
        if (fresh == Cause.None || WithdrawalActive(now))
        {
            return Cause.None;
        }
        foreach (var cause in Priority)
        {
            if ((fresh & cause) != 0)
            {
                return cause;
            }
        }
        return Cause.None;
    }

    private static string Label(Cause cause) => cause switch
    {
        Cause.SquadWiped or Cause.LastAlly => "lastSquadmateDown",
        Cause.AllyLost => "squadmateDown",
        Cause.Outnumbered => "outnumbered",
        Cause.LowAmmo => "lowUsableAmmo",
        Cause.Untreated => "noSuitableMeds",
        _ => "",
    };

    private static float WithdrawChance(ContactAvoidanceSettings s, EPersonality personality, Cause cause, bool valuable, bool leaving, bool vulnerableKiller)
    {
        float baseChance = personality switch
        {
            EPersonality.Rat => s.RatWithdrawal,
            EPersonality.Coward => s.CowardWithdrawal,
            EPersonality.Chad or EPersonality.GigaChad or EPersonality.Wreckless => s.AggressiveWithdrawal,
            EPersonality.Timmy or EPersonality.SnappingTurtle => (s.NormalWithdrawal + s.RatWithdrawal) / 2f,
            _ => s.NormalWithdrawal,
        };
        float severity = cause switch
        {
            Cause.SquadWiped => 1f,
            Cause.LastAlly => 0.60f,
            Cause.AllyLost => 0.35f,
            Cause.Outnumbered => 0.70f,
            Cause.LowAmmo or Cause.Untreated => 0.65f,
            _ => 0f,
        };
        if (severity == 0f || baseChance == 0f)
        {
            return 0f;
        }
        float percent = baseChance * severity + (valuable ? s.CargoBonus : 0f) + (leaving ? s.ExtractBonus : 0f);
        if (vulnerableKiller && cause is Cause.AllyLost or Cause.LastAlly or Cause.SquadWiped)
        {
            percent *= 0.5f;
        }
        return Mathf.Min(0.90f, percent * 0.01f * s.ChanceScale);
    }

    private static float AvoidChance(EPersonality personality, bool valuable, bool leaving, bool scav, bool hurt, float scale)
    {
        bool cautious = personality is EPersonality.Rat or EPersonality.Coward;
        if (!valuable && !leaving && !hurt && !(cautious && scav))
        {
            return 0f;
        }
        float chance = personality switch
        {
            EPersonality.Coward => 0.40f,
            EPersonality.Rat => 0.32f,
            EPersonality.Timmy or EPersonality.SnappingTurtle => 0.18f,
            EPersonality.Chad or EPersonality.GigaChad or EPersonality.Wreckless => 0.04f,
            _ => 0.12f,
        };
        if (valuable)
        {
            chance += 0.20f;
        }
        if (leaving)
        {
            chance += 0.25f;
        }
        if (hurt)
        {
            chance += 0.12f;
        }
        return Mathf.Min(0.90f, chance * scale);
    }

    // ---------------------------------------------------------------- decision

    /// <summary>
    /// BotDecisionManager, after self actions, dog fight and melee and before the run-to-cover hold and squad decisions:
    /// true = this bot withdraws (SeekCover, then Freeze in its withdrawal cover) or avoids the goal enemy (Freeze / SeekCover).
    /// </summary>
    public bool Decide(BotComponent bot, Enemy enemy, out ECombatDecision decision, out string why)
    {
        decision = ECombatDecision.None;
        why = null;
        var s = Settings;
        if (!Eligible(bot, s) || enemy == null || enemy.IsZombie || !Allows(bot, enemy))
        {
            return false;
        }
        if (s.Withdraw && TryWithdraw(bot, enemy, s, ref decision, ref why))
        {
            return Accept(decision);
        }
        if (s.AvoidContact && TryAvoid(bot, enemy, s, ref decision, ref why))
        {
            return Accept(decision);
        }
        return false;
    }

    private bool Accept(ECombatDecision decision)
    {
        _expected = decision;
        _decidedFrame = Time.frameCount;
        return true;
    }

    private bool TryWithdraw(BotComponent bot, Enemy enemy, ContactAvoidanceSettings s, ref ECombatDecision decision, ref string why)
    {
        float now = Time.time;
        bool active = WithdrawalActive(now);
        if (!active && !Consider(bot, enemy, s, now))
        {
            return false;
        }
        if (MustDefend(bot, enemy))
        {
            TacticDiagnostics.Count("withdraw.skip.mustDefend");
            return false;
        }
        if (_destination != null && (!Usable(_destination) || !bot.Cover.CoverPoints.Contains(_destination)))
        {
            _destination = null;
            _arrived = false;
        }
        if (_destination != null)
        {
            // zzap 8.2 (12-04 harness flipFlop 12->29, 22 of them here): once at the cover the bot stays arrived until that
            // cover is dropped - standing on the 1.5 m line flipped Freeze <-> SeekCover every sample.
            _arrived = _arrived || _destination.BotInThisCover || (_destination.Position - bot.Position).sqrMagnitude <= 1.5f * 1.5f;
        }
        else if (!_settled && now >= _nextMove)
        {
            // zzap 8.2 (12-04): a settled withdrawal holds the cover it has (or ends below) - looking for a new one every second
            // sent a bot in cover back out, Freeze <-> SeekCover.
            _destination = Destination(bot, enemy);
            if (_destination == null)
            {
                _rejected = null;
                _nextMove = now + 1f;
            }
        }
        if (_destination == null && !CoverProtects(bot))
        {
            if (_settled && active)
            {
                // zzap 8.2 (12-04): the held cover was lost (spotted or gone) and none is at hand - the withdrawal is over. Before,
                // it fell back to the normal decision for a second and then withdrew again, over and over.
                _until = now;
                TacticDiagnostics.Count("withdraw.end.coverLost");
                return false;
            }
            if (s.WithdrawWithoutCover && Escape(bot, enemy, now))
            {
                decision = ECombatDecision.SeekCover;
                why = "withdraw:" + _reason + ":noCover";
                if (!_announced)
                {
                    _announced = true;
                    TacticDiagnostics.Count("withdraw.start." + _reason);
                }
                return true;
            }
            TacticDiagnostics.Count("withdraw.skip.noCover");
            return false;
        }
        _escape = null;
        if ((_arrived || _destination == null) && !_settled)
        {
            _settled = true;
            _until = now + s.WithdrawalTime;
            TacticDiagnostics.Count("withdraw.reachedCover");
        }
        // Holding still in the withdrawal cover ends when shot at: SeekCover lets SAIN's cover logic hold, shift or escape a
        // spotted point instead (P10 - a freeze must break on incoming fire).
        bool underFire = bot.BotOwner.Memory.IsUnderFire || bot.Medical.TimeLastShot > 0f && bot.Medical.TimeSinceShot < 3f;
        // zzap 8.2 (12-04): a broken hold stays broken for 3 s after the last fire, so on-off fire does not flip it every sample.
        if (underFire)
        {
            _fireUntil = now + 3f;
        }
        underFire = underFire || now < _fireUntil;
        bool hold = (_arrived || _destination == null) && !underFire;
        if ((_arrived || _destination == null) && underFire)
        {
            TacticDiagnostics.Count("withdraw.holdBrokenByFire");
        }
        decision = hold ? ECombatDecision.Freeze : ECombatDecision.SeekCover;
        why = "withdraw:" + _reason;
        if (!_announced)
        {
            _announced = true;
            TacticDiagnostics.Count("withdraw.start." + _reason);
        }
        Follow(bot);
        return true;
    }

    /// <summary>One sample a second while the goal enemy is fresh; each new setback in this fight gets exactly one roll.</summary>
    private bool Consider(BotComponent bot, Enemy enemy, ContactAvoidanceSettings s, float now)
    {
        if (!ReferenceEquals(enemy, bot.GoalEnemy))
        {
            return false;
        }
        if (!enemy.IsVisible && (!enemy.EnemyKnown || enemy.TimeSinceLastKnownUpdated > 20f))
        {
            return false;
        }
        Contact(now, bot.Squad?.Members);
        if (now < _nextSample)
        {
            return false;
        }
        _nextSample = now + 1f;
        bool checkSupplies = s.WithdrawOnLowAmmo && now - _since >= s.SupplyFightTime;
        if (checkSupplies && now >= _nextSupplies)
        {
            _nextSupplies = now + 3f;
            _lowAmmo = LowUsableAmmunition(bot, s.WithdrawalAmmo);
        }
        if (s.WithdrawUntreated && now >= _nextWounds)
        {
            _nextWounds = now + 3f;
            _untreated = LacksTreatment(bot);
        }
        Cause cause = NewCause(now, s.WithdrawOutnumbered && Outnumbered(bot), checkSupplies && _lowAmmo, s.WithdrawOnLoss, s.WithdrawUntreated && _untreated);
        if (cause == Cause.None)
        {
            return false;
        }
        EPersonality personality = bot.Info.Personality;
        bool valuable = CarriesValuableCargo(bot, s, personality, now);
        bool leaving = Leaving(bot);
        bool exposedKiller = _attacker == enemy.EnemyProfileId && enemy.IsVisible
            && enemy.Status.VulnerableAction is EEnemyAction.Reloading or EEnemyAction.Healing or EEnemyAction.UsingSurgery;
        float chance = WithdrawChance(s, personality, cause, valuable, leaving, exposedKiller);
        string label = Label(cause);
        bool hit = TacticDiagnostics.Roll("withdraw." + label, chance * 100f);
        TacticDiagnostics.LogCloseCombat(
            $"[Withdraw] [{bot.name}] [{personality}] setback={label} chance={chance * 100f:0}% cargo={valuable} leaving={leaving} "
                + $"killerExposed={exposedKiller} -> {(hit ? "withdraw" : "keep fighting")}"
        );
        if (!hit)
        {
            return false;
        }
        _reason = label;
        _until = now + s.WithdrawalTime;
        _settled = false;
        _announced = false;
        _destination = _rejected = null;
        _nextMove = now;
        _arrived = false;
        _fireUntil = 0f;
        return true;
    }

    private static bool MustDefend(BotComponent bot, Enemy enemy) =>
        bot.Decision.DogFightDecision.DogFightActive || bot.Grenade.GrenadeDangerPoint != null || enemy.IsVisible && enemy.RealDistance < 12f;

    /// <summary>
    /// SAIN 5.0.0-rc4 by Chazut (EnemyDecisionClass.MoveAway): no cover to withdraw to - in 1,408 of about 1,450 samples of our raids the
    /// withdrawal ended right there - so run 6-13 m away from the threat instead. One route query every 0.35 s at most; the route may
    /// not lead toward him. True while such a run is under way. Ends once 8 m were gained or nothing works.
    /// </summary>
    private bool Escape(BotComponent bot, Enemy enemy, float now)
    {
        if (enemy.KnownPlaces.LastKnownPosition is not Vector3 threat || bot.BotOwner.WeaponManager.Reload.Reloading || bot.BotOwner.Medecine.Using)
        {
            return false;
        }
        Vector3 here = bot.Position;
        float range = Flat(here, threat);
        if (_escape != null)
        {
            if (Flat(here, _escapeProgress) > 0.6f)
            {
                _escapeProgress = here;
                _escapeProgressAt = now;
            }
            bool ours = bot.Mover.ActivePath != null && (bot.Mover.ActivePath.Destination - _escapeEnd).sqrMagnitude < 1f;
            if (ours && now - _escapeProgressAt < 2f && Flat(here, _escapeEnd) > 1f)
            {
                return true;
            }
            bool arrived = Flat(here, _escapeEnd) <= 1.5f;
            _escape = null;
            TacticDiagnostics.Count(arrived ? "withdraw.escape.arrived" : "withdraw.escape.broken");
        }
        else if (_announced == false)
        {
            _escapeStartRange = range;
        }
        if (range >= Mathf.Max(12f, _escapeStartRange + 8f) && !enemy.IsVisible)
        {
            return false;
        }
        if (now < _nextEscape)
        {
            return false;
        }
        _nextEscape = now + 0.35f;
        Vector3 away = here - threat;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f)
        {
            return false;
        }
        int probe = _escapeProbe++ % (EscapeAngles.Length * 2);
        Vector3 direction = Quaternion.Euler(0f, EscapeAngles[probe % EscapeAngles.Length], 0f) * away.normalized;
        Vector3 end = here + direction * (probe < EscapeAngles.Length ? 13f : 6f);
        if (!bot.Mover.CanGoToPoint(end, out NavMeshPath path, true, 1.5f))
        {
            return false;
        }
        Vector3[] corners = path.corners;
        if (corners.Length < 2 || Flat(corners[corners.Length - 1], threat) < range + 2f)
        {
            return false;
        }
        float length = 0f;
        for (int i = 1; i < corners.Length; i++)
        {
            length += Vector3.Distance(corners[i - 1], corners[i]);
            if (length > 25f || Flat(corners[i], threat) < range - 1f)
            {
                return false;
            }
        }
        if (!bot.Mover.RunToPointByWay(path, true, -1, ESprintUrgency.High, false))
        {
            return false;
        }
        _escape = path;
        _escapeEnd = corners[corners.Length - 1];
        _escapeProgress = here;
        _escapeProgressAt = now;
        TacticDiagnostics.Count("withdraw.escape.start");
        return true;
    }

    /// <summary>SeekCoverAction: true = this bot is running away without cover, so leave its route alone.</summary>
    public bool Escaping(BotComponent bot) => _escape != null && OurDecisionStands(bot) && bot.Mover.ActivePath != null
        && (bot.Mover.ActivePath.Destination - _escapeEnd).sqrMagnitude < 1f;

    private static float Flat(Vector3 a, Vector3 b)
    {
        a.y = b.y;
        return Vector3.Distance(a, b);
    }

    private static readonly EBodyPart[] BodyParts =
        [EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg];
    private static readonly List<Meds> _meds = new(16);

    /// <summary>A wound that needs care and nothing carried can treat it (from COMET 1.3.0 / SAIN 5.0.0-rc4 by Chazut).</summary>
    private static bool LacksTreatment(BotComponent bot)
    {
        var health = bot.Player.HealthController;
        var inventory = bot.Player.InventoryController;
        var mind = bot.BotOwner.Settings.FileSettings.Mind;
        if (health == null || inventory == null)
        {
            return false;
        }
        bool read = false;
        try
        {
            foreach (EBodyPart part in BodyParts)
            {
                bool destroyed = health.IsBodyPartDestroyed(part);
                EDamageEffectType? need = health.FindActiveEffect<IHeavyBleeding>(part) != null ? EDamageEffectType.HeavyBleeding
                    : health.FindActiveEffect<ILightBleeding>(part) != null ? EDamageEffectType.LightBleeding
                    : destroyed ? EDamageEffectType.DestroyedPart
                    : health.FindActiveEffect<IFracture>(part) != null ? EDamageEffectType.Fracture
                    : null;
                var hp = health.GetBodyPartHealth(part, false);
                if (!need.HasValue && !FirstAidCost.NeedsHp(hp.Normalized, part, mind.PART_PERCENT_TO_HEAL))
                {
                    continue;
                }
                if (!read)
                {
                    read = true;
                    inventory.GetAcceptableItemsNonAlloc(BotMedecine.anySlots, _meds);
                }
                bool treatable = false;
                foreach (Meds med in _meds)
                {
                    if (med == null || Il2.Is<Stimulator>(med) || med.MedKitComponent != null && med.MedKitComponent.HpResource <= 0f)
                    {
                        continue;
                    }
                    if (need.HasValue ? FirstAidCost.Treats(med, need.Value) : FirstAidCost.CanRestoreHp(med))
                    {
                        treatable = true;
                        break;
                    }
                }
                if (!treatable)
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            _meds.Clear();
        }
    }

    /// <summary>The cover point farthest along the way away from the threat, leaning toward the nearest squadmate (COMET WithdrawalDestination).</summary>
    private CoverPoint Destination(BotComponent bot, Enemy enemy)
    {
        if (enemy.KnownPlaces.LastKnownPosition is not Vector3 threat)
        {
            return null;
        }
        Vector3 origin = bot.Position;
        Vector3 away = (origin - threat).normalized;
        Vector3? ally = null;
        float nearest = 120f * 120f;
        if (bot.Squad?.Members != null)
        {
            foreach (var mate in bot.Squad.Members.Values)
            {
                if (mate != null && mate != bot && !mate.IsDead && mate.BotActive)
                {
                    float d = (mate.Position - origin).sqrMagnitude;
                    if (d < nearest)
                    {
                        nearest = d;
                        ally = mate.Position;
                    }
                }
            }
        }
        CoverPoint best = null;
        float bestScore = float.NegativeInfinity;
        foreach (var point in bot.Cover.CoverPoints)
        {
            if (!Usable(point) || point == _rejected || !SeasonalCover.Usable(point, threat)
                || point.PathData.Path?.status != NavMeshPathStatus.PathComplete)
            {
                continue;
            }
            Vector3 delta = point.Position - origin;
            float progress = Vector3.Dot(delta, away);
            if (progress <= 1f || delta.sqrMagnitude < 4f)
            {
                continue;
            }
            float regroup = ally.HasValue ? Mathf.Sqrt(nearest) - Vector3.Distance(ally.Value, point.Position) : 0f;
            float score = progress - delta.magnitude * 0.25f + Mathf.Clamp(regroup, -8f, 8f) * 0.5f;
            if (score > bestScore)
            {
                bestScore = score;
                best = point;
            }
        }
        return best;
    }

    /// <summary>Points SAIN's cover move at the withdrawal cover (once a second until it takes it).</summary>
    private void Follow(BotComponent bot)
    {
        CoverPoint point = _destination;
        if (point == null || _arrived || ReferenceEquals(point, bot.Cover.CoverPoint_MovingTo) || Time.time < _nextMove)
        {
            return;
        }
        _nextMove = Time.time + 1f;
        if (bot.Cover.FollowWithdrawal(point))
        {
            TacticDiagnostics.Count("withdraw.follow");
        }
        else
        {
            _rejected = point;
            _destination = null;
            TacticDiagnostics.Count("withdraw.followRejected");
        }
    }

    private bool TryAvoid(BotComponent bot, Enemy enemy, ContactAvoidanceSettings s, ref ECombatDecision decision, ref string why)
    {
        if (!ReferenceEquals(bot.GoalEnemy, enemy) || string.IsNullOrEmpty(enemy.EnemyProfileId))
        {
            return false;
        }
        float now = Time.time;
        if (!_encounters.TryGetValue(enemy.EnemyProfileId, out var choice))
        {
            if (!enemy.IsVisible)
            {
                return false;
            }
            _encounters[enemy.EnemyProfileId] = choice = new Encounter();
        }
        bool first = choice.FirstDecision(now);
        if (!first && choice.Action == Avoid.None)
        {
            return false;
        }
        bool danger = ImmediateThreat(bot, enemy) || bot.BotOwner.ShootData.Shooting;
        bool looking = enemy.IsVisible && enemy.EnemyLookingAtMe;
        bool cover = WithdrawalPossible(bot);
        string reason = "";
        if (first && enemy.IsVisible && !danger && bot.Decision.CurrentSquadDecision == ESquadDecision.None
            && (enemy.EnemyInfo.PersonalLastShootTime < 0f || now - enemy.EnemyInfo.PersonalLastShootTime > 60f))
        {
            EPersonality personality = bot.Info.Personality;
            bool leaving = Leaving(bot);
            bool valuable = CarriesValuableCargo(bot, s, personality, now);
            bool scav = !looking && enemy.IsAI && IsScav(enemy);
            bool hurt = s.AvoidWhenHurt && bot.Memory.Health.HealthStatus is ETagStatus.BadlyInjured or ETagStatus.Dying;
            float chance = AvoidChance(personality, valuable, leaving, scav, hurt, s.ChanceScale);
            reason = leaving ? "extracting" : valuable ? "valuableCargo" : hurt ? "badlyHurt" : "unawareScav";
            if (chance > 0f)
            {
                bool hit = TacticDiagnostics.Roll("avoid." + reason, chance * 100f);
                if (hit)
                {
                    if (cover && (looking || leaving && bot.Cover.CoverInUse?.BotInThisCover != true))
                    {
                        choice.Action = Avoid.BreakContact;
                    }
                    else if (!looking)
                    {
                        choice.Action = Avoid.LetPass;
                    }
                    choice.Until = now + 12f;
                }
                TacticDiagnostics.LogCloseCombat(
                    $"[Avoid] [{bot.name}] [{personality}] vs [{enemy.EnemyName}] reason={reason} chance={chance * 100f:0}% looking={looking} "
                        + $"cover={cover} -> {(hit ? choice.Action.ToString() : "engage")}"
                );
            }
        }
        if (!choice.Continue(now, danger, looking, cover))
        {
            if (_avoided == enemy.EnemyProfileId)
            {
                _avoided = null;
                TacticDiagnostics.Count("avoid.end");
            }
            return false;
        }
        // Breaking contact runs the same way as a withdrawal (cover away from him, then hold it).
        if (choice.Action == Avoid.BreakContact && s.Withdraw && reason.Length > 0)
        {
            Contact(now, bot.Squad?.Members);
            _reason = reason;
            _until = now + s.WithdrawalTime;
            _settled = false;
            _announced = false;
            _destination = _rejected = null;
            _nextMove = now;
            _arrived = false;
            _fireUntil = 0f;
            if (TryWithdraw(bot, enemy, s, ref decision, ref why))
            {
                choice.Action = Avoid.None;
                return true;
            }
        }
        if (_avoided != enemy.EnemyProfileId)
        {
            _avoided = enemy.EnemyProfileId;
            TacticDiagnostics.Count("avoid.start." + choice.Action);
        }
        decision = choice.Action == Avoid.LetPass ? ECombatDecision.Freeze : ECombatDecision.SeekCover;
        why = "avoid:" + choice.Action;
        return true;
    }

    // ---------------------------------------------------------------- fire and memory gates

    private bool OurDecisionStands(BotComponent bot) =>
        bot.Decision.CurrentCombatDecision == _expected && bot.Decision.CurrentSelfDecision == ESelfActionType.None
        && bot.Decision.CurrentSquadDecision == ESquadDecision.None && Time.frameCount - _decidedFrame < 600;

    private bool Avoiding(BotComponent bot, Enemy enemy, out Encounter choice)
    {
        choice = null;
        if (enemy == null || _avoided == null || _avoided != enemy.EnemyProfileId || !ReferenceEquals(bot.GoalEnemy, enemy)
            || !_encounters.TryGetValue(enemy.EnemyProfileId, out choice) || choice.Action == Avoid.None)
        {
            return false;
        }
        bool danger = ImmediateThreat(bot, enemy) || !OurDecisionStands(bot);
        return choice.Continue(Time.time, danger, enemy.IsVisible && enemy.EnemyLookingAtMe, WithdrawalPossible(bot));
    }

    /// <summary>
    /// SAINShootData / ManualShootClass: true = do not fire at this enemy now - he is being let pass, or this bot is withdrawing and
    /// he is neither shooting at it nor facing it. A withdrawing bot still answers incoming fire.
    /// </summary>
    public bool HoldsFire(BotComponent bot, Enemy enemy)
    {
        if (enemy == null || bot == null || Settings == null)
        {
            return false;
        }
        if (_reason.Length > 0 && WithdrawalActive(Time.time) && _announced && ReferenceEquals(enemy, bot.GoalEnemy)
            && OurDecisionStands(bot) && !ImmediateThreat(bot, enemy) && !(enemy.IsVisible && enemy.EnemyLookingAtMe))
        {
            TacticDiagnostics.Count("withdraw.holdFire");
            return true;
        }
        if (Avoiding(bot, enemy, out _))
        {
            TacticDiagnostics.Count("avoid.holdFire");
            return true;
        }
        return false;
    }

    /// <summary>
    /// EnemyKnownChecker: true = let this enemy go now - the withdrawal reached its cover (or the bot is already in good cover) and he
    /// has been out of sight with no news for 1.5 s, or the bot avoided him and he is gone from view. Hearing or seeing him again
    /// brings him back.
    /// </summary>
    public bool LetsGo(BotComponent bot, Enemy enemy)
    {
        if (enemy == null || bot == null || !enemy.EnemyKnown || Settings == null || !ReferenceEquals(bot.GoalEnemy, enemy))
        {
            return false;
        }
        bool gone = !enemy.IsVisible && enemy.TimeSinceSeen >= 1.5f && enemy.TimeSinceLastKnownUpdated >= 1.5f;
        if (!gone)
        {
            return false;
        }
        if (_announced && WithdrawalActive(Time.time) && (_arrived || CoverProtects(bot)) && !ImmediateThreat(bot, enemy))
        {
            TacticDiagnostics.Count("withdraw.contactLeft");
            return true;
        }
        if (Avoiding(bot, enemy, out var choice))
        {
            choice.Action = Avoid.None;
            _avoided = null;
            TacticDiagnostics.Count("avoid.contactLeft");
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- helpers

    private static bool Allows(BotComponent bot, Enemy enemy)
    {
        if (string.IsNullOrEmpty(enemy.EnemyProfileId) || enemy.EnemyProfileId == bot.ProfileId
            || bot.Squad?.Members?.ContainsKey(enemy.EnemyProfileId) == true)
        {
            return false;
        }
        var group = bot.BotOwner?.BotsGroup;
        var other = enemy.EnemyPlayer?.AIData?.BotOwner;
        return group == null || other == null || !Il2.Same(group, other.BotsGroup) && !group.Contains(other);
    }

    private static bool ImmediateThreat(BotComponent bot, Enemy enemy) =>
        bot.BotOwner.Memory.IsUnderFire || bot.Suppression.IsSuppressed || bot.EnemyController.VisibleEnemies.Count > 1
        || bot.Medical.TimeLastShot > 0f && bot.Medical.TimeSinceShot < 3f
        || enemy.Status.ShotAtMeRecently || enemy.Status.ShotMeRecently || enemy.IsVisible && enemy.RealDistance < 12f
        || bot.Decision.DogFightDecision.DogFightActive || bot.Grenade.GrenadeDangerPoint != null;

    private static bool Usable(CoverPoint point) => point != null && !point.CoverData.IsBad && !point.Spotted;

    private static bool CoverProtects(BotComponent bot)
    {
        CoverPoint point = bot.Cover.CoverInUse;
        return point?.BotInThisCover == true && Usable(point);
    }

    private static bool WithdrawalPossible(BotComponent bot) => bot.Cover.CoverInUse != null || bot.Cover.CoverPoints is { Count: > 0 };

    private static bool Leaving(BotComponent bot)
    {
        SAINExtract extract = bot.Memory.Extract;
        if (bot.Info.ForceExtract || extract.ExfilPosition.HasValue && extract.ExtractReason != EExtractReason.None)
        {
            return true;
        }
        // A bot the overhaul mod is walking out of the raid counts too (read-only, ExtractOrbitBridge.cs).
        return ExtractObjectiveBridge.Leaving(bot.ProfileId);
    }

    private static bool IsScav(Enemy enemy)
    {
        var role = enemy.EnemyPlayer?.Profile?.Info?.Settings?.Role;
        return role.HasValue && EnemyIdentity.Identify(role.Value.ToString()).Role == EContactRole.Scav;
    }

    private static bool Outnumbered(BotComponent bot)
    {
        int enemies = 0;
        foreach (var enemy in bot.EnemyController.KnownEnemies)
        {
            if (enemy != null && enemy.EnemyKnown && enemy.EnemyPlayer?.HealthController?.IsAlive == true
                && enemy.KnownPlaces.LastKnownPosition is Vector3 position
                && (enemy.IsVisible || enemy.TimeSinceLastKnownUpdated <= 12f)
                && (position - bot.Position).sqrMagnitude <= 120f * 120f && !enemy.IsZombie && Allows(bot, enemy))
            {
                enemies++;
            }
        }
        if (enemies < 2)
        {
            return false;
        }
        int available = 1;
        if (bot.Squad?.Members != null)
        {
            foreach (var mate in bot.Squad.Members.Values)
            {
                if (mate != null && mate != bot && !mate.IsDead && mate.BotActive && (mate.Position - bot.Position).sqrMagnitude <= 35f * 35f)
                {
                    available++;
                }
            }
        }
        return enemies > available;
    }

    /// <summary>No gun in the three weapon slots has more than 'threshold' rounds it can actually fire (WeaponLog.HasUsableRounds).</summary>
    private static bool LowUsableAmmunition(BotComponent bot, int threshold)
    {
        var equipment = bot.Player.Inventory?.Equipment;
        if (equipment == null)
        {
            return false;
        }
        foreach (var slot in FightingSlots)
        {
            if (Il2.Is<Weapon>(equipment.GetSlot(slot)?.ContainedItem, out var gun) && WeaponLog.HasUsableRounds(bot.Player, gun, threshold + 1))
            {
                return false;
            }
        }
        return true;
    }

    private static int CargoThreshold(ContactAvoidanceSettings s, EPersonality personality)
    {
        float multiplier = personality switch
        {
            EPersonality.Timmy => 1f,
            EPersonality.Rat or EPersonality.Coward or EPersonality.SnappingTurtle => 2f,
            EPersonality.Chad or EPersonality.Wreckless => 5f,
            EPersonality.GigaChad => 8f,
            _ => 3f,
        };
        return Mathf.RoundToInt(Mathf.Min(s.ValuableCargo * multiplier, 80_000_000f));
    }

    /// <summary>Handbook base value of what is in the backpack, pockets and rig, against this personality's line (sampled every 5 s).</summary>
    private bool CarriesValuableCargo(BotComponent bot, ContactAvoidanceSettings s, EPersonality personality, float now)
    {
        int threshold = CargoThreshold(s, personality);
        if (now < _cargoUntil && _cargoThreshold == threshold)
        {
            return _valuable;
        }
        var handbook = Singleton<Handbook>.Instance;
        var equipment = bot.Player.Inventory?.Equipment;
        if (handbook == null || equipment == null)
        {
            return false;
        }
        double total = 0;
        try
        {
            foreach (var slot in CargoSlots)
            {
                if (!Il2.Is<CompoundItem>(equipment.GetSlot(slot)?.ContainedItem, out var container))
                {
                    continue;
                }
                foreach (var grid in container.Grids)
                {
                    foreach (var item in grid.Items)
                    {
                        item.GetAllItemsNonAlloc(_cargo);
                    }
                }
            }
            foreach (var item in _cargo)
            {
                total += handbook.GetBasePrice(item.TemplateId) * Math.Max(0, item.StackObjectsCount);
                if (total >= threshold)
                {
                    break;
                }
            }
        }
        finally
        {
            _cargo.Clear();
        }
        _cargoUntil = now + 5f;
        _cargoThreshold = threshold;
        return _valuable = total >= threshold;
    }
}
