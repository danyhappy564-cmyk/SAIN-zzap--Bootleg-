namespace SAIN.Helpers;

// One clock per observer/target pair. The polling deadline is not a sample timestamp.
internal struct EnemyLookClock(float firstCheck)
{
    private float _next = firstCheck;
    private float _last;
    private bool _active;
    private bool _inView;

    internal readonly bool IsDue(float now) => now > _next || now < _last;

    internal float Sample(float now, float interval, bool active, bool inView)
    {
        // A scheduled long-range check can legitimately take over 250 ms.
        // Only time beyond its deadline counts towards the stale-sample limit.
        const float maxLateness = 0.25f;
        bool continuous = active && _active && now > _last && now - _next <= maxLateness;
        // Do not credit time behind cover on first exposure. While hidden,
        // keep passing elapsed time so EFT can decay its visibility levels.
        float delta = continuous && (!inView || _inView) ? now - _last : 0f;
        _next = now + interval;
        _last = now;
        _active = active;
        _inView = inView;
        return delta;
    }
}
