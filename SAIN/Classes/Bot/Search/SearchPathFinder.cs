using SAIN.SAINComponent;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.Classes.Bot.Search;

public class SearchPathFinder : BotSubClass<SearchClass>
{
    public EnemyPlace TargetPlace { get; private set; }
    public bool SearchedTargetPosition
    {
        get { return TargetPlace == null || TargetPlace.HasArrivedPersonal || TargetPlace.HasArrivedSquad; }
    }

    public bool FinishedPeeking { get; set; }

    /// <summary>The search has a new place to go to and its path isn't calculated yet.</summary>
    internal bool WaitingForPath { get; private set; }

    public SearchPathFinder(SearchClass searchClass)
        : base(searchClass) { }

    public bool HasPathToSearchTarget(Enemy enemy, out string failReason)
    {
        return CheckEnemyPath(enemy, out failReason);
    }

    /// <summary>zzap (from liquidwarp/SPT-SAIN cfa278f5 + c2b38dd1, MIT): a search in progress still has a walkable path. A
    /// failed or cleared path keeps its previous status but has no corners left to walk.</summary>
    public bool CanStillReachTarget(Enemy enemy)
    {
        return enemy.Path.HasUsablePath;
    }

    public void UpdateSearchDestination(Enemy enemy)
    {
        CheckNewerPlace(enemy);
        if (!SearchedTargetPosition)
        {
            checkFinishedSearch(enemy);
        }

        if (_nextCheckPosTime < Time.time || SearchedTargetPosition || TargetPlace == null)
        {
            _nextCheckPosTime = Time.time + 4f;
        }
    }

    /// <summary>zzap (from SAIN 5.0.0 RC5.2, MIT): a new sound or sighting moves a running search there. It used to end the search and start
    /// another one from scratch.</summary>
    private void CheckNewerPlace(Enemy enemy)
    {
        EnemyPlace lastKnown = enemy.KnownPlaces.LastKnownPlace;
        if (TargetPlace == null || lastKnown == null || lastKnown == TargetPlace || lastKnown.HasArrivedPersonal || lastKnown.HasArrivedSquad)
        {
            return;
        }
        TargetPlace = lastKnown;
        FinishedPeeking = false;
        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("search.movedToNewerPlace");
    }

    private void checkFinishedSearch(Enemy enemy)
    {
        if (SearchedTargetPosition)
        {
            return;
        }
        var lastKnown = enemy.KnownPlaces.LastKnownPlace;
        if (lastKnown == null)
        {
            Reset();
            return;
        }
        if (lastKnown.HasArrivedPersonal || lastKnown.HasArrivedSquad)
        {
            Reset();
            return;
        }
        EnemyPlace targetPlace = TargetPlace;
        // Not until the path to the new place is there: the corners of the old one would count it as searched without going.
        WaitingForPath = !enemy.Path.TryUseSearchPath(targetPlace.Position);
        if (WaitingForPath)
        {
            return;
        }

        if (targetPlace.DistanceToBot <= ARRIVE_DISTANCE && enemy.Path.PathCornerCount <= 2)
        {
            enemy.KnownPlaces.SetPlaceAsSearched(targetPlace);
            Reset();
            return;
        }

        if (ReachedEndOfPath(enemy))
        {
            enemy.KnownPlaces.SetPlaceAsSearched(targetPlace);
            Reset();
        }
    }

    // zzap (from liquidwarp/SPT-SAIN 62e36a0b, MIT): a complete path whose last leg is reached (two corners left) finishes the
    // search too - only partial paths did, so a bot at the end of a complete path kept searching the same place.
    private bool ReachedEndOfPath(Enemy enemy)
    {
        int cornerCount = enemy.Path.PathCornerCount;
        if (cornerCount < 1)
        {
            return false;
        }
        if (enemy.Path.PathToEnemyStatus == NavMeshPathStatus.PathComplete && cornerCount > 2)
        {
            return false;
        }
        Vector3 pathEnd = enemy.Path.PathCorners[cornerCount - 1];
        return (pathEnd - Bot.Position).sqrMagnitude <= ARRIVE_DISTANCE * ARRIVE_DISTANCE;
    }

    private const float ARRIVE_DISTANCE = 2f;

    public void Reset()
    {
        TargetPlace = null;
        FinishedPeeking = false;
        WaitingForPath = false;
    }

    public bool CheckEnemyPath(Enemy enemy, out string failReason)
    {
        EnemyPlace lastKnownPlace = enemy.KnownPlaces.LastKnownPlace;
        if (lastKnownPlace == null)
        {
            failReason = "lastKnown null";
            return false;
        }
        NavMeshPath path = enemy.Path.PathToEnemy;
        if (path == null || path.status == NavMeshPathStatus.PathInvalid)
        {
            failReason = "path Invalid";
            return false;
        }
        if (!enemy.Path.TryUseSearchPath(lastKnownPlace.Position))
        {
            failReason = "path pending";
            return false;
        }
        Vector3[] corners = enemy.Path.PathCorners;
        int length = enemy.Path.PathCornerCount;
        // zzap (from liquidwarp/SPT-SAIN adc097e4, MIT): also the full corner read, as the mover does it.
        if (length < 2 || !enemy.Path.HasUsablePath)
        {
            failReason = "path Invalid corner length";
            return false;
        }
        Vector3 destination = corners[length - 1];
        if ((destination - Bot.Position).sqrMagnitude <= 0.33f)
        {
            failReason = "tooClose";
            return false;
        }

        if (
            (destination - lastKnownPlace.Position).sqrMagnitude > 0.5f
            && Physics.SphereCast(destination + Vector3.up, 0.1f, lastKnownPlace.Position - destination, out _, 1f)
        )
        {
            failReason = "path not complete";
            return false;
        }

        BaseClass.Reset();
        TargetPlace = lastKnownPlace;
        failReason = string.Empty;
        return true;
    }

    private float _nextCheckPosTime;
}
