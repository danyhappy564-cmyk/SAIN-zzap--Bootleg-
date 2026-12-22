using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.SubComponents.CoverFinder;

public class PathData
{
    public NavMeshPath Path { get; private set; }
    public float PathLength { get; private set; }
    public int RoundedPathLength { get; private set; }
    public float TimeSinceLastUpdated
    {
        get { return Time.time - TimeLastUpdated; }
    }

    public float TimeLastUpdated { get; private set; }

    public void CalcPath(Vector3 origin, Vector3 destination) => CalcPath(origin, destination, out _);

    /// <summary>The corners are a copy made by the engine on every read: read once, for the length and for the caller.</summary>
    public void CalcPath(Vector3 origin, Vector3 destination, out Vector3[] corners)
    {
        corners = null;
        Path ??= new NavMeshPath();
        Path.ClearCorners();
        NavMesh.CalculatePath(origin, destination, NavMesh.AllAreas, Path);
        if (Path.status == NavMeshPathStatus.PathComplete)
        {
            corners = Path.corners;
            float length = 0f;
            for (int i = 1; i < corners.Length; i++)
            {
                length += (corners[i - 1] - corners[i]).magnitude;
            }
            PathLength = length;
            RoundedPathLength = Mathf.FloorToInt(PathLength);
        }
        else
        {
            PathLength = float.MaxValue;
            RoundedPathLength = int.MaxValue;
        }
        TimeLastUpdated = Time.time;
    }
}
