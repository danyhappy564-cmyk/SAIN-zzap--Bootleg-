using System.Collections.Generic;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// One observer's record of one enemy's appearances (COMET Shared/EncounterAdaptation.cs EncounterMemory, without its own opening
/// geometry: the same spot seen from the same place stands in for "the same opening"). An appearance counts after he was out of
/// sight 0.5 s+ and then in sight 0.2 s+, within 2 m (1 m up/down) of the first one; seen somewhere else, or the observer moved 2 m+,
/// starts a new series. Pure, so the 1st stage links it as is.
/// </summary>
public sealed class PeekTracker
{
    public const int APPEARANCES = 3;
    public const float WINDOW = 20f, RETENTION = 30f, SIGHT_LOSS = 0.5f, SIGHT_CONFIRM = 0.2f, SAMPLE_GAP = 1f;

    private readonly List<float> _episodes = new();
    private Vector3 _anchor, _observer;
    private bool _has, _wasVisible, _armed = true, _counted, _visibleNow;
    private float _last = -1f, _lastSeen = -1f, _visibleSince = -1f, _hiddenSince = -1f;

    public int Count => _episodes.Count;
    public Vector3 Anchor => _anchor;
    public float LastSeen => _lastSeen;

    public static bool Near(Vector3 a, Vector3 b, float horizontal, float vertical)
    {
        Vector3 d = a - b;
        return d.x * d.x + d.z * d.z <= horizontal * horizontal && Mathf.Abs(d.y) <= vertical;
    }

    private void Restart(Vector3 observer)
    {
        _episodes.Clear();
        _observer = observer;
        _has = true;
        _wasVisible = false;
        _armed = true;
        _counted = false;
        _visibleSince = _hiddenSince = -1f;
    }

    /// <summary>One look: is he in sight now, where he was seen (only meaningful when visible), where the observer stands.</summary>
    public void Sample(float now, bool visible, Vector3 seen, Vector3 observer)
    {
        if (!_has || !Near(_observer, observer, 2f, 0.75f) || now < _last
            || (visible && _episodes.Count > 0 && !Near(_anchor, seen, 2f, 1f)))
        {
            Restart(observer);
        }
        // A missed stretch of samples is no proof he hid - wait for a real new loss of sight.
        if (_last >= 0f && now - _last > SAMPLE_GAP)
        {
            _visibleSince = _hiddenSince = -1f;
            _armed = false;
            _counted = true;
        }
        _last = now;
        _episodes.RemoveAll(x => now - x > WINDOW);
        _visibleNow = visible;
        if (visible)
        {
            _lastSeen = now;
            if (!_wasVisible)
            {
                if (_hiddenSince >= 0f && now - _hiddenSince >= SIGHT_LOSS)
                {
                    _armed = true;
                    _counted = false;
                }
                _visibleSince = now;
            }
            if (_visibleSince < 0f)
            {
                _visibleSince = now;
            }
            _hiddenSince = -1f;
            if (now - _visibleSince >= SIGHT_CONFIRM && _armed && !_counted)
            {
                if (_episodes.Count == 0)
                {
                    _anchor = seen;
                    _observer = observer;
                }
                if (_episodes.Count == 10)
                {
                    _episodes.RemoveAt(0);
                }
                _episodes.Add(now);
                _counted = true;
                _armed = false;
            }
            _wasVisible = true;
        }
        else
        {
            if (_wasVisible || _hiddenSince < 0f)
            {
                _hiddenSince = now;
            }
            _visibleSince = -1f;
            _wasVisible = false;
        }
    }

    /// <summary>He is out of sight now, came out at the same spot 3 times in 20 s, and his latest sighting is that spot.</summary>
    public bool Ready(float now, Vector3? lastSeen) =>
        !_visibleNow && _episodes.Count >= APPEARANCES && lastSeen.HasValue && Near(_anchor, lastSeen.Value, 2f, 1f)
        && now - _lastSeen < RETENTION && now - _episodes[0] <= WINDOW;
}

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - E03 "repeated peek", Shared/EncounterAdaptation.cs, Shared/EncounterScoring.cs):
/// a player who keeps peeking from the same window or corner got the same slow reaction every time. When the goal enemy came out at
/// the same spot 3 times in 20 s (seen from where the bot still stands) and has just ducked back, the hidden-enemy utility gives
/// Hold +0.15 (COMET's cap 15 of 100) - not when hurt, low on ammo or suppressed - and a freeze aims at that spot (head height)
/// instead of the approach corner, so the next peek meets a gun already on it. Per bot, at most 8 enemies, forgotten 30 s after
/// the last sighting. F6 Close Combat > Wait For Repeated Peek. Counters peek.repeat.*.
/// </summary>
public static class RepeatedPeek
{
    public const float HOLD_BONUS = 0.15f;

    private static readonly Dictionary<string, Dictionary<string, PeekTracker>> _bots = new();

    public static void Clear() => _bots.Clear();

    private static bool On => GlobalSettingsClass.Instance?.General?.CloseCombat?.RepeatedPeekHold == true;

    /// <summary>EnemyDecisionClass, every decision on the goal enemy.</summary>
    public static void Observe(BotComponent bot, Enemy enemy)
    {
        if (!On || bot == null || enemy == null || string.IsNullOrEmpty(enemy.EnemyProfileId))
        {
            return;
        }
        float now = Time.time;
        if (!_bots.TryGetValue(bot.ProfileId, out var mine))
        {
            _bots[bot.ProfileId] = mine = new Dictionary<string, PeekTracker>();
        }
        if (!mine.TryGetValue(enemy.EnemyProfileId, out var t))
        {
            if (!enemy.IsVisible)
            {
                return;
            }
            if (mine.Count >= 8)
            {
                string oldest = null;
                float at = float.MaxValue;
                foreach (var kv in mine)
                {
                    if (kv.Value.LastSeen < at)
                    {
                        at = kv.Value.LastSeen;
                        oldest = kv.Key;
                    }
                }
                mine.Remove(oldest);
            }
            mine[enemy.EnemyProfileId] = t = new PeekTracker();
        }
        int before = t.Count;
        t.Sample(now, enemy.IsVisible, enemy.EnemyPosition, bot.Position);
        if (t.Count >= PeekTracker.APPEARANCES && t.Count > before)
        {
            TacticDiagnostics.Count(t.Count == PeekTracker.APPEARANCES ? "peek.repeat.third" : "peek.repeat.again");
        }
        if (t.LastSeen >= 0f && now - t.LastSeen > PeekTracker.RETENTION)
        {
            mine.Remove(enemy.EnemyProfileId);
        }
    }

    /// <summary>The goal enemy is between two peeks at the same spot: where to wait for him.</summary>
    public static bool Ready(BotComponent bot, Enemy enemy, out Vector3 spot)
    {
        spot = default;
        if (!On || bot == null || enemy == null || enemy.IsVisible || !_bots.TryGetValue(bot.ProfileId, out var mine)
            || !mine.TryGetValue(enemy.EnemyProfileId, out var t))
        {
            return false;
        }
        if (!t.Ready(Time.time, enemy.KnownPlaces.LastSeenPlace?.Position))
        {
            return false;
        }
        spot = t.Anchor;
        return true;
    }
}
