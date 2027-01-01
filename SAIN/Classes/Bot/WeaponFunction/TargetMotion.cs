using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// How fast a target really moves. The game can keep reporting the last speed of a player who has stopped, and bots then led their shots over a standing target (from SAIN 5.0.0 RC5.2, MIT).
/// </summary>
internal struct TargetMotion
{
    private const float STILL_AFTER = 0.2f;
    private const float STILL_DISTANCE_SQR = 0.0001f;

    private object _target;
    private Vector3 _position;
    private float _movedAt;

    internal Vector3 Velocity(object target, Vector3 position, Vector3 reported, float time)
    {
        if (!ReferenceEquals(target, _target) || (position - _position).sqrMagnitude > STILL_DISTANCE_SQR)
        {
            _target = target;
            _position = position;
            _movedAt = time;
        }

        return time - _movedAt > STILL_AFTER ? Vector3.zero : reported;
    }
}
