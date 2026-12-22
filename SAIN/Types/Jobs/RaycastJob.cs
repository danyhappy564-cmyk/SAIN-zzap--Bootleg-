using SAIN.Helpers;
using System.Collections.Generic;
using EFT;
using SAIN.SAINComponent.Classes.EnemyClasses;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace SAIN.Types.Jobs;

public struct RaycastJob : IRaycastJob, IBotRaycastJobSingleOwner, IBotRaycastJobSingleTarget
{
    public RaycastJob(Vector3[] Points, Vector3 ViewPosition, LayerMask InMask, IPlayer inOwner, IPlayer inTarget)
    {
        Owner = inOwner;
        Target = inTarget;
        TotalRaycasts = Points.Length;
        Mask = InMask;
        Hits = new NativeArray<RaycastHit>(Points.Length, Allocator.TempJob);
        Commands = CreateCommands(Points.Length, Points, ViewPosition, InMask);
    }

    public RaycastJob(List<Vector3> points, Vector3 ViewPosition, LayerMask InMask, IPlayer inOwner, IPlayer inTarget)
    {
        Owner = inOwner;
        Target = inTarget;
        Mask = InMask;
        TotalRaycasts = points.Count;
        Points = points;
        Hits = new NativeArray<RaycastHit>(TotalRaycasts, Allocator.TempJob);
        Commands = CreateCommands(TotalRaycasts, Points, ViewPosition, InMask);
    }

    public RaycastJob(RandomDir[] Directions, Vector3 OriginPoint, LayerMask InMask, IPlayer inOwner, IPlayer inTarget)
    {
        Owner = inOwner;
        Target = inTarget;
        Mask = InMask;
        TotalRaycasts = Directions.Length;
        Hits = new NativeArray<RaycastHit>(TotalRaycasts, Allocator.TempJob);
        Commands = CreateCommands(Directions, OriginPoint, InMask);
    }

    public RaycastJob(List<RandomDir> Directions, Vector3 OriginPoint, LayerMask InMask, IPlayer inOwner, IPlayer inTarget)
    {
        Owner = inOwner;
        Target = inTarget;
        Mask = InMask;
        TotalRaycasts = Directions.Count;
        Hits = new NativeArray<RaycastHit>(TotalRaycasts, Allocator.TempJob);
        Commands = CreateCommands(Directions, OriginPoint, InMask);
    }

    public JobHandle Schedule(int MaxCommandsPerJob = 32)
    {
        Handle = RaycastCommand.ScheduleBatch(Commands, Hits, MaxCommandsPerJob);
        _IsScheduled = true;
        return Handle;
    }

    public void Complete()
    {
        var handle = Handle;
        if (!handle.IsCompleted)
        {
            handle.Complete();
        }

        Handle = handle;
    }

    public readonly bool IsCompleted
    {
        get { return Handle.IsCompleted; }
    }

    public readonly IPlayer Owner { get; }
    public readonly IPlayer Target { get; }
    public readonly bool IsCreated
    {
        get { return Hits.Alive() || Commands.Alive(); }
    }

    public readonly int TotalRaycasts { get; }
    public readonly bool IsScheduled
    {
        get { return !IsCompleted && _IsScheduled; }
    }

    public LayerMask Mask { get; }
    public NativeArray<RaycastHit> Hits { get; }
    public NativeArray<RaycastCommand> Commands { get; }
    public JobHandle Handle { get; private set; }

    public void Dispose()
    {
        if (!IsCompleted)
        {
            Complete();
        }

        if (Hits.Alive())
        {
            Hits.Dispose();
        }

        if (Commands.Alive())
        {
            Commands.Dispose();
        }
    }

    public int OffsetCount;
    private bool _IsScheduled;
    internal List<Vector3> Points;

    private static NativeArray<RaycastCommand> CreateCommands(int Count, Vector3[] Points, Vector3 ViewPosition, LayerMask Mask)
    {
        var Result = new NativeArray<RaycastCommand>(Count, Allocator.TempJob);
        for (int i = 0; i < Count; i++)
        {
            Vector3 Direction = Points[i] - ViewPosition;
            Result[i] = new RaycastCommand(
                ViewPosition,
                Direction.normalized,
                new QueryParameters { layerMask = Mask },
                Direction.magnitude
            );
        }
        return Result;
    }

    private static NativeArray<RaycastCommand> CreateCommands(int Count, List<Vector3> Points, Vector3 ViewPosition, LayerMask Mask)
    {
        var Result = new NativeArray<RaycastCommand>(Count, Allocator.TempJob);
        for (int i = 0; i < Count; i++)
        {
            // zzap (2026-11-29, from COMET by Chazut, MIT - "flashlight and laser detection"): the direction was not normalized and
            // every ray stopped after 1 m, so a wall between the bot and a light point was never hit and lights read as visible
            // through walls (1st stage Factory: all rays 1 m, 90% of occluded pairs read visible). Same as the array overload now.
            Vector3 Direction = Points[i] - ViewPosition;
            Result[i] = new RaycastCommand(ViewPosition, Direction.normalized, new QueryParameters { layerMask = Mask }, Direction.magnitude);
        }
        return Result;
    }

    private static NativeArray<RaycastCommand> CreateCommands(RandomDir[] Points, Vector3 ViewPosition, LayerMask Mask)
    {
        int Count = Points.Length;
        var Result = new NativeArray<RaycastCommand>(Count, Allocator.TempJob);
        for (int i = 0; i < Count; i++)
        {
            RandomDir Direction = Points[i];
            Result[i] = new RaycastCommand(
                ViewPosition,
                Direction.DirectionNormal,
                new QueryParameters { layerMask = Mask },
                Direction.Magnitude
            );
        }
        return Result;
    }

    private static NativeArray<RaycastCommand> CreateCommands(List<RandomDir> Points, Vector3 ViewPosition, LayerMask Mask)
    {
        int Count = Points.Count;
        var Result = new NativeArray<RaycastCommand>(Count, Allocator.TempJob);
        for (int i = 0; i < Count; i++)
        {
            RandomDir Direction = Points[i];
            Result[i] = new RaycastCommand(
                ViewPosition,
                Direction.DirectionNormal,
                new QueryParameters { layerMask = Mask },
                Direction.Magnitude
            );
        }
        return Result;
    }
}

public struct PathVisionJob
{
    // zzap Rebuild (SAIN rc2 8b5ca791): Unity needs a direction of unit length. A full length direction with a range of 1 only checks 1 m.
    internal static RaycastCommand PathRay(Vector3 origin, Vector3 target, QueryParameters query)
    {
        Vector3 delta = target - origin;
        float distance = delta.magnitude;
        return new RaycastCommand(origin, distance > 0f ? delta / distance : Vector3.zero, query, distance);
    }

    public PathVisionJob(BotVisiblePathNode[] allPathNodes, int nodeCount, Vector3 origin, Enemy enemy, QueryParameters queryParameters)
    {
        Enemy = enemy;
        NativeArray<RaycastCommand> commands = new(nodeCount, Allocator.TempJob);
        for (int i = 0; i < nodeCount; i++)
        {
            // zzap (from liquidwarp/SPT-SAIN 0eec6371, MIT): the ray was a non-normalized direction with a 1 m range, so only the
            // first metre toward each path node was checked. Normalized, over the whole segment.
            Vector3 toNode = allPathNodes[i].Point - origin;
            commands[i] = new RaycastCommand(origin, toNode.normalized, queryParameters, toNode.magnitude);
        }
        Commands = commands;
        Hits = new NativeArray<RaycastHit>(nodeCount, Allocator.TempJob);
    }

    public PathVisionJob(List<BotVisiblePathNode> nodes, Vector3 origin, Enemy enemy, QueryParameters queryParameters)
    {
        Enemy = enemy;
        int nodeCount = nodes.Count;
        NativeArray<RaycastCommand> commands = new(nodeCount, Allocator.TempJob);
        for (int i = 0; i < nodeCount; i++)
        {
            Vector3 toNode = nodes[i].Point - origin; // zzap (liquidwarp 0eec6371): whole segment, not the first metre
            commands[i] = new RaycastCommand(origin, toNode.normalized, queryParameters, toNode.magnitude);
        }
        Commands = commands;
        Hits = new NativeArray<RaycastHit>(nodeCount, Allocator.TempJob);
    }

    public readonly Enemy Enemy { get; }

    public JobHandle Handle { get; set; } = default;
    public NativeArray<RaycastHit> Hits { get; private set; }
    public NativeArray<RaycastCommand> Commands { get; private set; }

    public void Dispose()
    {
        if (!Handle.IsCompleted)
        {
            Handle.Complete();
        }

        if (Hits.Alive())
        {
            Hits.Dispose();
        }

        if (Commands.Alive())
        {
            Commands.Dispose();
        }
    }
}
