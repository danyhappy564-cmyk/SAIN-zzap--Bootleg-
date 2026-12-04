using UnityEngine;

namespace SAIN.Components.BotComponentSpace.Classes.EnemyClasses;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - "inaccessible contact in native SeekCover", Shared/StalledCoverContact.cs):
/// in a Shoreline raid a PMC sat in cover for over nine minutes holding the same sniper it could not reach as its goal enemy (1st
/// stage: 45 s+ such stalls on most maps). The caller says whether the bot is idle on that contact right now (SeekCover, standing,
/// no path to him, not seeing, aiming, shooting nor shot at); after an unbroken idle stretch of 'wait' seconds with no new
/// evidence (the last-known stamp unchanged, the bot not moved 0.5 m) the contact is released - SAIN's known-enemy check
/// forgets him and seeing or hearing him again brings him straight back. Pure, so the 1st stage links it as is.
/// </summary>
public sealed class UnreachableContactWatch
{
    private float _since = -1f, _lastObserved = -100f, _stamp;
    private Vector3 _anchor, _destination;

    /// <summary>True = release the contact now. Calls more than 2 s apart start over.</summary>
    public bool Observe(float now, float evidenceStamp, Vector3 position, bool idle, float wait) =>
        Observe(now, evidenceStamp, position, Vector3.zero, idle, wait);

    /// <summary>As above; a destination that moves more than 0.5 m also starts over (zzap 8.2, COMET 1.3.0 P09: a search that
    /// never starts moving - same evidence, same spot, same destination).</summary>
    public bool Observe(float now, float evidenceStamp, Vector3 position, Vector3 destination, bool idle, float wait)
    {
        if (now - _lastObserved > 2f || now < _lastObserved)
        {
            _since = -1f;
        }
        _lastObserved = now;
        if (!idle || wait <= 0f)
        {
            _since = -1f;
            return false;
        }
        if (_since < 0f || evidenceStamp != _stamp || (position - _anchor).sqrMagnitude > 0.25f
            || (destination - _destination).sqrMagnitude > 0.25f)
        {
            _since = now;
            _stamp = evidenceStamp;
            _anchor = position;
            _destination = destination;
        }
        if (now - _since < wait || now - evidenceStamp < wait)
        {
            return false;
        }
        _since = -1f;
        return true;
    }
}
