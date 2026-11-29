using SAIN.Models.Enums;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - "exposed cover", Client/ExposedCoverEscape.cs + CoverExposureAdapter.cs):
/// a player kept hitting a PMC behind the Ground Zero bank billboard until it died. SAIN counts hits in cover and marks the point
/// Spotted (CoverPoint.GetHit, 2 s), but UpdateCover kept holding a spotted point (only IsBad let go), FindCoverPoint could pick it
/// again, and with no other cover the fallback was DogFightMove in place. Now:
/// 1. a spotted point held or being run to is released, and the cover search skips spotted points and the escape's origin;
/// 2. when the same bot, not having moved 2 m, is hit AGAIN by a bullet after its cover was spotted, and the cover search finds
///    nothing, it sprints to a reachable navmesh point 9 m to a side / back (then 4 m), preferring one screened from where it
///    last knew the shooter, instead of DogFightMove. One route per attempt; native cover takes over on the next search.
/// No new hit threshold, no blacklist (6 s per escape), no forced dog fight. Engine calls are the mover's own, so the 1st stage
/// links this file as is.
/// </summary>
public sealed class ExposedCoverEscape
{
    private const float WINDOW = 6f;

    private bool _armed;
    private Vector3 _coverPosition, _anchor, _away, _destination;
    private object _contact;
    private int _armedFrame, _candidate;
    private float _until, _started;
    private bool _repeated;
    public bool Running { get; private set; }
    private Vector3? _knownShooter;
    private NavMeshPath _firstOpenRoute;

    private bool AtOrigin(CoverPoint p) => p != null && (p.Position - _coverPosition).sqrMagnitude < 1f;

    /// <summary>The escape's origin cover is off limits once it was hit again there.</summary>
    public bool Rejects(CoverPoint p) => _armed && _repeated && AtOrigin(p);

    private bool IsOtherCover(CoverPoint p) => p != null && !AtOrigin(p) && !p.Spotted && !p.CoverData.IsBad;

    /// <summary>Still about the same contact, in time, and the bot is at the spot (or running away from it) without other cover.</summary>
    public bool Current(object contact, Vector3 botPosition, float now, CoverPoint inUse, CoverPoint movingTo)
    {
        if (!_armed)
        {
            return false;
        }
        if (ReferenceEquals(_contact, contact) && now <= _until && (Running || (botPosition - _anchor).sqrMagnitude <= 4f)
            && !IsOtherCover(inUse) && !IsOtherCover(movingTo))
        {
            return true;
        }
        Reset();
        return false;
    }

    public bool Repeated(object contact, Vector3 botPosition, float now, CoverPoint inUse, CoverPoint movingTo) =>
        Current(contact, botPosition, now, inUse, movingTo) && _repeated;

    public void Reset()
    {
        _armed = _repeated = Running = false;
        _knownShooter = null;
        _firstOpenRoute = null;
        _candidate = 0;
        _contact = null;
    }

    /// <summary>A bullet that did body damage, after SAIN counted it in the cover point (Spotted is up to date).</summary>
    public void OnBulletHit(object contact, Vector3 botPosition, CoverPoint held, CoverPoint movingTo, Vector3? shooterKnownPosition,
        Vector3 hitDirection, Vector3 lookDirection, float now, int frame)
    {
        if (Current(contact, botPosition, now, held, movingTo))
        {
            if (!Running && frame != _armedFrame)
            {
                if (!_repeated)
                {
                    // the damage names the shooter, but only where the bot believed him to be is fair to use
                    _knownShooter = shooterKnownPosition;
                    _away = _knownShooter.HasValue ? _anchor - _knownShooter.Value : hitDirection;
                    _away.y = 0f;
                    if (_away.sqrMagnitude < 0.001f)
                    {
                        _away = -lookDirection;
                        _away.y = 0f;
                    }
                    _away = _away.sqrMagnitude > 0.001f ? _away.normalized : Vector3.forward;
                    _repeated = true;
                }
                _until = now + WINDOW;
            }
            return;
        }
        if (held != null && held.Spotted && !IsOtherCover(movingTo))
        {
            Reset();
            _armed = true;
            _coverPosition = held.Position;
            _anchor = botPosition;
            _contact = contact;
            _armedFrame = frame;
            _until = now + WINDOW;
        }
    }

    /// <summary>
    /// In place of DogFightMove after the cover search found nothing. True = a sprint away is under way (skip the fallback).
    /// One probe per call: left / right / back at 9 m, then at 4 m; the first point screened from the known shooter wins, else
    /// the first open one once a ring is done.
    /// </summary>
    public bool TryEscape(SAINMoverClass mover, bool leftHanded, int frame, float now)
    {
        if (Running)
        {
            // SAIN queues the new path behind the one it cancels: give it one hand-off, never restart a lost path
            var active = mover.ActivePath;
            if ((mover.Bot.Position - _destination).sqrMagnitude > 1f
                && (now - _started < 0.35f || (active != null && active.Moving && (active.Destination - _destination).sqrMagnitude < 1f)))
            {
                return true;
            }
            Reset();
            return false;
        }
        if (_lastProbeFrame == frame)
        {
            return false;
        }
        _lastProbeFrame = frame;

        Vector3 side = new(-_away.z, 0f, _away.x);
        if (leftHanded)
        {
            side = -side;
        }
        Vector3 offset = (_candidate % 3) switch { 0 => side, 1 => -side, _ => _away };
        float distance = _candidate < 3 ? 9f : 4f;
        _candidate++;
        NavMeshPath route = null;
        if (mover.CanGoToPoint(_anchor + offset * distance, out NavMeshPath candidate, true, 1f) && candidate.status == NavMeshPathStatus.PathComplete)
        {
            var corners = candidate.corners;
            if (corners.Length >= 2)
            {
                Vector3 end = corners[corners.Length - 1];
                if (_knownShooter.HasValue && Physics.Linecast(end + Vector3.up, _knownShooter.Value + Vector3.up, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
                {
                    route = candidate;
                }
                else
                {
                    _firstOpenRoute ??= candidate;
                }
            }
        }
        bool ringDone = _candidate == 3 || _candidate == 6;
        if (route == null && (!ringDone || (_candidate == 3 && _firstOpenRoute == null)))
        {
            return false;
        }
        route ??= _firstOpenRoute;
        if (route != null && mover.RunToPointByWay(route, true, 0.75f, ESprintUrgency.High, false))
        {
            var corners = route.corners;
            _destination = corners[corners.Length - 1];
            Running = true;
            _started = now;
            _until = now + WINDOW;
            Tactics.TacticDiagnostics.Count("cover.escape.started");
            return true;
        }
        Tactics.TacticDiagnostics.Count(route == null ? "cover.escape.noPoint" : "cover.escape.moveRefused");
        // retry only on a fresh hit at this spot; the native fallback runs meanwhile
        _repeated = false;
        _armedFrame = frame;
        _knownShooter = null;
        _firstOpenRoute = null;
        _candidate = 0;
        return false;
    }

    private static int _lastProbeFrame = -1;
}
