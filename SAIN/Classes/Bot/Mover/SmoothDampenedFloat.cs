using UnityEngine;

namespace SAIN.SAINComponent.Classes.Mover;

public class SmoothDampenedFloat(float smoothing, float maxVelocity = 50)
{
    public float LastSmoothedValue { get; private set; }
    public float TargetValue { get; private set; }

    public float Get(float deltaTime)
    {
        if (Mathf.Abs(LastSmoothedValue - TargetValue) < 0.001f)
        {
            LastSmoothedValue = TargetValue;
            _velocity = 0;
            return LastSmoothedValue;
        }
        LastSmoothedValue = Mathf.SmoothDamp(LastSmoothedValue, TargetValue, ref _velocity, _smoothingValue, _maxVelocity, deltaTime);
        return LastSmoothedValue;
    }

    /// <summary>zzap (from liquidwarp/SPT-SAIN 7563d1f5, MIT): smooths over the real time since the last call (at most 0.25 s), so
    /// the speed doesn't follow the frame rate or the AI limit's tick rate. Callers used to pass the fixed physics step on every
    /// tick, which made a pose or lean change twice as fast at 120 fps as at 60.</summary>
    public float GetSinceLastCall()
    {
        float now = Time.time;
        float elapsed = _lastGetTime < 0f ? 0f : Mathf.Min(now - _lastGetTime, MAX_STEP_TIME);
        _lastGetTime = now;
        return Get(elapsed);
    }

    private const float MAX_STEP_TIME = 0.25f;
    private float _lastGetTime = -1f;

    public void Set(float targetValue)
    {
        TargetValue = targetValue;
    }

    private readonly float _smoothingValue = smoothing;
    private readonly float _maxVelocity = maxVelocity;
    private float _velocity = 0;
}
