using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

// zzap Rebuild (SAIN rc2, by Archangel, MIT): how bright the spot a player stands on is, from light probes, the sun and lamps in range.
// One measurement per frame at most; a target is measured again after 0.35 s or 1.5 m.
internal sealed class SceneExposure
{
    private const float CacheSeconds = 0.35f;
    private const float MoveThresholdSquared = 1.5f * 1.5f;

    private sealed class Reading
    {
        internal float Next;
        internal float Level = -1f;
        internal Vector3 Position;
        internal bool Queued;
        internal float RequestedAt;
        internal Vector3 RequestedEye;
    }

    private readonly struct Fixture
    {
        internal readonly Light Light;
        internal readonly CullingLightObject Culling;
        internal readonly Vector3 Position;
        internal readonly float Radius;

        internal Fixture(Light light)
        {
            Light = light;
            Culling = light.GetComponent<CullingLightObject>();
            Position = light.transform.position;
            Radius = light.range;
        }
    }

    private static readonly Vector3[] _probeDirections =
    {
        Vector3.up,
        Vector3.down,
        Vector3.forward,
        Vector3.back,
        Vector3.left,
        Vector3.right,
    };
    private readonly Color[] _probeColors = new Color[_probeDirections.Length];
    private readonly GameTable<Player, Reading> _targets = new();
    private readonly Queue<Reading> _pendingAi = new();
    private int _lastAiFrame = -1;
    private List<Fixture> _fixtures = new();
    private List<Fixture> _building = new();
    private Light[] _discovered;
    private int _scannedScenes = -1;
    private float _lastRequest;
    private int _cursor;
    private bool _ready;

    private static Light[] FindSceneLights()
    {
        // Switched off lamps are inactive at raid start, so one search has to include them
        return UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    }

    internal void RefreshFixtures(float now)
    {
        if (_discovered == null)
        {
            if (_scannedScenes == SceneManager.sceneCount || (_ready && now - _lastRequest > 10f))
            {
                return;
            }

            _scannedScenes = SceneManager.sceneCount;
            _discovered = FindSceneLights();
            _cursor = 0;
            _building.Clear();
        }

        // Keep the completed list usable while indexing newly loaded or switched fixtures.
        int end = Math.Min(_discovered.Length, _cursor + 48);
        while (_cursor < end)
        {
            var light = _discovered[_cursor++];
            if (
                light == null
                || (light.type != LightType.Point && light.type != LightType.Spot)
                || light.GetComponentInParent<Player>(true) != null
                || light.GetComponentInParent<Camera>(true) != null
            )
            {
                continue;
            }

            _building.Add(new Fixture(light));
        }

        if (_cursor < _discovered.Length)
        {
            return;
        }

        (_fixtures, _building) = (_building, _fixtures);
        _building.Clear();
        _discovered = null;
        _ready = true;
    }

    internal float Read(Player target, Vector3 eye, float now, bool ai)
    {
        _lastRequest = now;
        if (!_ready || !(eye.sqrMagnitude > 0f) || float.IsInfinity(eye.sqrMagnitude))
        {
            return -1f;
        }

        var reading = _targets.GetOrCreateValue(target);
        bool near = (eye - reading.Position).sqrMagnitude < MoveThresholdSquared;
        bool fresh = now < reading.Next && near;
        if (ai && (!fresh || reading.Queued))
        {
            reading.RequestedAt = now;
            reading.RequestedEye = eye;
        }

        if (fresh)
        {
            return reading.Level;
        }

        if (!ai)
        {
            return Sample(reading, eye, now);
        }

        // One queue entry per target, even if several observers ask in the same frame.
        if (!reading.Queued)
        {
            reading.Queued = true;
            _pendingAi.Enqueue(reading);
        }

        MeasurePendingAi(now);
        if (!reading.Queued)
        {
            return reading.Level;
        }

        return near && now < reading.Next + CacheSeconds ? reading.Level : -1f;
    }

    internal void MeasurePendingAi(float now)
    {
        if (_pendingAi.Count == 0 || _lastAiFrame == Time.frameCount)
        {
            return;
        }

        while (_pendingAi.Count > 0)
        {
            var reading = _pendingAi.Dequeue();
            reading.Queued = false;
            if (now - reading.RequestedAt > CacheSeconds)
            {
                continue;
            }

            _lastAiFrame = Time.frameCount;
            Sample(reading, reading.RequestedEye, now);
            return;
        }
    }

    private float Sample(Reading reading, Vector3 eye, float now)
    {
        reading.Level = Measure(eye);
        reading.Next = now + CacheSeconds;
        reading.Position = eye;
        return reading.Level;
    }

    /// <summary>Where the sun is. The 1.3.5 build has a new sky: the old one is never created there, so every sunlit spot read as pitch dark.</summary>
    private static Vector3 SunDirection()
    {
#if SPT5
        var sky = TODSkyProvider.Instance;
        return sky != null ? sky.SunDirection : Vector3.zero;
#else
        var sky = TOD_Sky.Instance;
        return sky != null && sky.Initialized ? sky.SunDirection : Vector3.zero;
#endif
    }

    private static bool Open(Vector3 eye, Vector3 way)
    {
        return !Physics.Raycast(eye, way, 1500f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
    }

    private float Measure(Vector3 eye)
    {
        float level = -1f;
#if !SPT5 // the 1.3.5 build has no LightProbes.GetInterpolatedProbe: lamps and sun only
        var probes = LightmapSettings.lightProbes;
        if (probes != null && probes.count > 0)
        {
            LightProbes.GetInterpolatedProbe(eye, null, out var probe);
            probe.Evaluate(_probeDirections, _probeColors);
            float sum = 0f;
            foreach (var color in _probeColors)
            {
                sum += Mathf.Max(0f, color.grayscale);
            }

            level = Mathf.Clamp01(sum / _probeColors.Length);
        }
#endif

        var sun = SunDirection();
        if (sun.sqrMagnitude > 0.5f)
        {
            float day = Mathf.Clamp01(sun.y * 4f);
            bool inSun = day > 0f && Open(eye, sun);
            level = Mathf.Max(level, ExposureResponse.Sky(day, inSun, day > 0f && !inSun && Open(eye, Vector3.up)));
        }

        if (level >= 0.6f)
        {
            return level;
        }

        int rays = 0;
        foreach (var entry in _fixtures)
        {
            var delta = eye - entry.Position;
            float squared = delta.sqrMagnitude;
            if (squared >= entry.Radius * entry.Radius)
            {
                continue;
            }

            var light = entry.Light;
            if (light == null || !light.gameObject.activeInHierarchy)
            {
                continue;
            }

            // Pooled lights leave the place they were found at when something equips them
            if ((light.transform.position - entry.Position).sqrMagnitude > 1f)
            {
                continue;
            }

            level = Mathf.Max(0f, level);
            // EFT fades some lights relative to the rendering camera. Read their logical switch
            // and uncropped intensity so a distant guest sees the same lighting as the host.
            var culling = entry.Culling;
            float power =
                culling != null ? (culling.IsLightEnabled ? culling.CurrentLightIntensity : 0f) : (light.enabled ? light.intensity : 0f);
            if (!(power > 0f))
            {
                continue;
            }

            float distance = Mathf.Sqrt(squared);
            if (
                light.type == LightType.Spot
                && distance > 0.01f
                && Vector3.Dot(delta / distance, light.transform.forward) < Mathf.Cos(light.spotAngle * Mathf.Deg2Rad * 0.5f)
            )
            {
                continue;
            }

            float falloff = 1f - distance / entry.Radius;
            float contribution = power * light.color.grayscale * falloff * falloff;
            if (!(contribution > 0.01f))
            {
                continue;
            }

            // A crowded cluster must not generate unbounded physics work or give free concealment.
            if (++rays > 8)
            {
                return -1f;
            }

            if (Physics.Linecast(eye, entry.Position, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
            {
                continue;
            }

            level = Mathf.Clamp01(level + contribution);
            if (level >= 0.6f)
            {
                break;
            }
        }

        return float.IsNaN(level) || float.IsInfinity(level) ? -1f : level;
    }

    internal void Reset()
    {
        _targets.Clear();
        _pendingAi.Clear();
        _lastAiFrame = -1;
        _fixtures.Clear();
        _building.Clear();
        _discovered = null;
        _ready = false;
        _lastRequest = 0;
        _scannedScenes = -1;
    }

    private static SceneExposure _current;
    private static object _world;
    private static float _retryAt;

    private static bool On
    {
        get { return SAIN.Preset.Shared.GlobalSettings.GlobalSettingsClass.Instance?.General?.Senses?.SceneLight == true; }
    }

    /// <summary>Once per frame from the raid's own tick; nothing is kept while the setting is off or after the raid.</summary>
    internal static void Tick(object world, float now)
    {
        if (!On || !ReferenceEquals(world, _world))
        {
            _current = null;
            _world = world;
            _retryAt = 0f;
            return;
        }
        if (_current == null || now < _retryAt)
        {
            return;
        }
        try
        {
            _current.RefreshFixtures(now);
            _current.MeasurePendingAi(now);
        }
        catch (Exception ex)
        {
            _current.Reset();
            _retryAt = now + 30f;
            Logger.LogWarning("Local lighting unavailable: " + ex.Message);
        }
    }

    /// <summary>1 = no change, up to 1.35 = that much longer to notice someone in the dark.</summary>
    internal static float Multiplier(Enemy enemy)
    {
        if (!On || _world == null || enemy.EnemyPlayer == null)
        {
            return 1f;
        }
        float now = Time.time;
        var reason = ExposureResponse.Check(
            now,
            enemy.RealDistance,
            enemy.IsVisible,
            enemy.Seen,
            enemy.Vision.TimeLastSeen,
            enemy.EnemyInfo.LastGetHitTime,
            enemy.EnemyInfo.LastDoHitTime,
            enemy.Bot.BotOwner.NightVision?.UsingNow == true,
            enemy.EnemyPlayerComponent?.Flashlight?.WhiteLight == true
        );
        if (reason != ExposureReason.Sample)
        {
            return 1f;
        }
        _current ??= new SceneExposure();
        float light = _current.Read(enemy.EnemyPlayer, enemy.EnemyTransform.EyePosition, now, enemy.IsAI);
        float factor = ExposureResponse.Multiplier(light, enemy.RealDistance);
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(light < 0f ? "sight.light.unknown" : factor > 1f ? "sight.light.dark" : "sight.light.bright");
        return factor;
    }
}
