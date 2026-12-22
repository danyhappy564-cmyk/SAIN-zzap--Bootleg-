using System.Collections.Generic;
using EFT.Interactive;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// zzap Rebuild (SAIN rc2 a24f30ac / f312ecad, by Archangel, MIT; the logic only, on top of zzap's own door code): a stuck bot walks
/// round the free end of the open leaf that holds it up instead of asking for the same path again. Two tries per spot, then it shuts
/// the leaf. Ticked from SAINMoverClass, started from BotPathDataManual.CheckStuck. Counters door.detour, door.detourShut.
/// </summary>
public sealed class DoorDetour(BotComponent bot)
{
    private const float LEAF_TOUCH_RADIUS = 0.8f;
    private const float DETOUR_TIME = 2f;
    private const float DETOUR_REACHED = 0.3f;
    private const float DETOUR_NAVMESH_RANGE = 0.5f;
    private const float DETOUR_MEMORY = 20f;
    private const int MAX_DETOURS = 2;
    private const float TRAPPED_TIME = 4f;

    // Two open leaves can hold a bot between them, so attempts count for the place and not for one door
    private const float TRAPPED_RANGE = 1.5f;

    private static readonly List<Collider> _children = [];

    private object _action;
    private Vector3 _target;
    private Vector3? _next;
    private float _start = float.NegativeInfinity;
    private float _end;
    private int _tries;
    private Vector3 _trapPosition;
    private float _trapStart;

    /// <summary>True if the bot now walks round the leaf (or shuts it) and must not ask for a new path.</summary>
    public bool TryStart(Vector3 corner, float time)
    {
        if (GlobalSettingsClass.Instance?.General?.DoorTactics?.WalkRoundOpenLeaves == false || bot.DoorOpener.Interacting)
        {
            return false;
        }
        Vector3 position = bot.Position;
        Door door = DoorLeafCheck.OpenLeafDoorNear(position, LEAF_TOUCH_RADIUS);
        if (door == null || !TryGetSwing(door, out DoorSwing swing))
        {
            return false;
        }
        if (time - _start > DETOUR_MEMORY || (position - _trapPosition).sqrMagnitude > TRAPPED_RANGE * TRAPPED_RANGE)
        {
            _trapPosition = position;
            _trapStart = time;
            _tries = 0;
        }
        if (_tries >= MAX_DETOURS)
        {
            if (time - _trapStart <= TRAPPED_TIME || !TryShut(door))
            {
                return false;
            }
            TacticDiagnostics.Count("door.detourShut");
            _trapStart = time;
            return true;
        }

        _tries++;
        _start = time;
        _action = bot.CurrentAction;
        if (
            swing.TryPassEnd(PointOf(position), PointOf(corner), out var near, out var far)
            && NavMesh.SamplePosition(VectorOf(near), out NavMeshHit nearHit, DETOUR_NAVMESH_RANGE, NavMesh.AllAreas)
            && NavMesh.SamplePosition(VectorOf(far), out NavMeshHit farHit, DETOUR_NAVMESH_RANGE, NavMesh.AllAreas)
        )
        {
            _next = farHit.position;
            BeginLeg(nearHit.position, time);
        }
        else
        {
            _next = null;
            BeginLeg(VectorOf(swing.StepOut(PointOf(position))), time);
        }
        TacticDiagnostics.Count("door.detour");
        return true;
    }

    /// <summary>Moves the bot along a running detour. False when there is none.</summary>
    public bool Tick(float time)
    {
        if (time >= _end)
        {
            return false;
        }
        if (ReferenceEquals(_action, bot.CurrentAction))
        {
            Vector3 left = _target - bot.Position;
            left.y = 0f;
            if (left.sqrMagnitude <= DETOUR_REACHED * DETOUR_REACHED && _next is Vector3 next)
            {
                _next = null;
                BeginLeg(next, time);
                left = _target - bot.Position;
                left.y = 0f;
            }
            if (left.sqrMagnitude > DETOUR_REACHED * DETOUR_REACHED)
            {
                bot.PlayerComponent.CharacterController.SetTargetMoveDirection(left, _target, bot.PlayerComponent, 0.33f, 1.33f);
                return true;
            }
        }
        _end = 0f;
        return false;
    }

    private void BeginLeg(Vector3 target, float time)
    {
        _target = target;
        _end = time + DETOUR_TIME;
    }

    private bool TryShut(Door door)
    {
        foreach (DoorDataStruct data in bot.DoorOpener.AllDoors)
        {
            if (data.Door == door)
            {
                return bot.DoorOpener.TryCloseDoorForTactic(data);
            }
        }
        return false;
    }

    // The hinge is at floor height. Both leaves run from the hinge to the free end.
    // The leaf's own angle now, not the door's open angle: a ram can leave it turned the other way (ReversedLeafUnjam).
    internal static bool TryGetSwing(Door door, out DoorSwing swing)
    {
        swing = default;
        if (door.transform.parent == null || BotDoorBreacher.IsSliding(door) || !LeafFrame(door, out Vector3 local, out float floor))
        {
            return false;
        }
        Quaternion parent = door.transform.parent.rotation;
        Vector3 shut = door.GetDoorRotation(door.GetAngle(EDoorState.Shut)) * parent * (local * 2f);
        Vector3 open = door.GetDoorRotation(door.CurrentAngle) * parent * (local * 2f);
        Vector3 hinge = door.transform.position;
        return DoorSwing.TryCreate(new(hinge.x, floor, hinge.z), new(shut.x, 0f, shut.z), new(open.x, 0f, open.z), out swing);
    }

    private static bool LeafFrame(Door door, out Vector3 local, out float floor)
    {
        local = default;
        floor = 0f;
#if SPT5
        _children.Clear();
        foreach (Collider part in door.GetComponentsInChildren<Collider>(false))
        {
            _children.Add(part);
        }
#else
        door.GetComponentsInChildren(false, _children);
#endif
        int mask = (1 << LayersMaskController.DoorLayer) | LayerMask.GetMask("DoorLowPolyCollider", "LowPolyCollider");
        bool found = false;
        foreach (Collider panel in _children)
        {
            if (panel == null || !panel.enabled || panel.isTrigger || (mask & (1 << panel.gameObject.layer)) == 0)
            {
                continue;
            }
            // Some door models lie on their side, so only world space tells which way is up
            Bounds bounds = panel.bounds;
            Vector3 flat = bounds.center - door.transform.position;
            flat.y = 0f;
            float half = flat.magnitude;
            if (half >= 0.15f && half <= 2f)
            {
                local = Quaternion.Inverse(door.transform.rotation) * flat;
                floor = bounds.min.y;
                found = true;
                break;
            }
        }
        _children.Clear();
        return found;
    }

    private static System.Numerics.Vector3 PointOf(Vector3 v) => new(v.x, v.y, v.z);

    private static Vector3 VectorOf(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
