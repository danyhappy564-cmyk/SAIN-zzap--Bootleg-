namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// When a bot that shoots from the open at long range takes a few steps to the side, how far and which way.
/// It stands long enough to fire and never turns round in the middle of a move, so it doesn't jitter. No game calls in here (from SAIN 5.0.0 RC5.2, MIT).
/// </summary>
public sealed class LongRangeSidestep
{
    // Closer than this, StandAndShoot already swings to the side and Combat Tactics steps between bursts.
    public const float MIN_DISTANCE = 50f;

    // From here on it moves less often and further. The same step shows less the further away it is.
    public const float FAR_DISTANCE = 100f;
    public const float FAR_PAUSE = 1.5f;
    public const float STEP_MIN = 1.5f;
    public const float STEP_MAX = 3f;
    public const float FAR_EXTRA = 1f;

    // A step ends here even when the bot never arrives.
    public const float STEP_TIME_MAX = 3f;

    // How long a move waits for the end of a burst.
    public const float BURST_WAIT = 1.5f;
    public const float RETRY = 0.75f;
    public const float SAME_SIDE_CHANCE = 0.6f;

    // Now and then it stays where it is for another round.
    public const float SKIP_CHANCE = 0.2f;

    // On most steps it doesn't fire until it stands again.
    public const float HOLD_FIRE_CHANCE = 0.65f;
    public const float HOLD_FIRE_MAX = 1.5f;
    private const float WALK_SPEED = 1.7f;

    private float _due;
    private float _ends = -1f;
    private int _side;

    public bool Moving
    {
        get { return _ends >= 0f; }
    }

    /// <param name="pause">The preset's average time between moves.</param>
    /// <param name="roll">0 to 1.</param>
    public void Start(float now, float pause, float distance, float roll)
    {
        _ends = -1f;
        Wait(now, pause * 0.75f, distance, roll);
    }

    public bool Skip(float now, float pause, float distance, float skipRoll, float roll)
    {
        if (skipRoll >= SKIP_CHANCE)
        {
            return false;
        }

        Wait(now, pause, distance, roll);
        return true;
    }

    public bool Due(float now, bool shooting)
    {
        return !Moving && now >= _due && (!shooting || now >= _due + BURST_WAIT);
    }

    /// <summary>1 is right, -1 is left. More often on the same way than back, so it doesn't swing left and right.</summary>
    public int Side(float roll)
    {
        if (_side == 0)
        {
            return roll < 0.5f ? -1 : 1;
        }

        return roll < SAME_SIDE_CHANCE ? _side : -_side;
    }

    public static float Length(float distance, float roll)
    {
        return STEP_MIN + (STEP_MAX - STEP_MIN) * roll + (distance >= FAR_DISTANCE ? FAR_EXTRA : 0f);
    }

    /// <summary>Seconds without firing for this step, 0 when it fires on the move.</summary>
    public static float HoldFire(float length, float roll)
    {
        float time = length / WALK_SPEED;
        return roll >= HOLD_FIRE_CHANCE ? 0f
            : time < HOLD_FIRE_MAX ? time
            : HOLD_FIRE_MAX;
    }

    public void Moved(float now, int side)
    {
        _side = side;
        _ends = now + STEP_TIME_MAX;
    }

    public void Blocked(float now)
    {
        _due = now + RETRY;
    }

    public bool Finish(float now, bool walking, float pause, float distance, float roll)
    {
        if (!Moving || (walking && now < _ends))
        {
            return false;
        }

        _ends = -1f;
        Wait(now, pause, distance, roll);
        return true;
    }

    private void Wait(float now, float pause, float distance, float roll)
    {
        _due = now + pause * (0.6f + 0.8f * roll) * (distance >= FAR_DISTANCE ? FAR_PAUSE : 1f);
    }
}
