namespace SAIN.Components.BotComponentSpace.Classes.EnemyClasses;

/// <summary>When a bot lets go of a far enemy, and when it may learn of him again (from SAIN 5.0.0 RC5.2, MIT).</summary>
internal struct FarEnemyGiveUp
{
    private bool _started;
    private float _lastNearOrThreat;
    private float _lastInfoTime;
    private float _lastKnownTime;

    // knownLastTick is this check's own last result. Enemy.EnemyKnown can't be used: new information sets it before this runs.
    public bool ShallGiveUp(float currentTime, bool knownLastTick, float infoTime, bool nearOrThreat, float giveUpAfter)
    {
        if (knownLastTick)
        {
            _lastKnownTime = currentTime;
        }

        // A bot that has been without this enemy for a whole give-up time may learn of it again. Without that wait,
        // the next far-off sound would bring it straight back; without the reset it would stay ignored for the whole raid.
        bool learnedAgain = !knownLastTick && infoTime > _lastInfoTime && currentTime - _lastKnownTime > giveUpAfter;
        _lastInfoTime = infoTime;
        if (!_started || learnedAgain || nearOrThreat)
        {
            _started = true;
            _lastNearOrThreat = currentTime;
            return false;
        }

        return currentTime - _lastNearOrThreat > giveUpAfter;
    }
}
