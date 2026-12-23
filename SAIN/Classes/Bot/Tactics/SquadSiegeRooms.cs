using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Reflection;
using Audio.SpatialSystem;
using EFT;
using EFT.Interactive;
using SAIN.Components;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
#if SPT5
// EFT 1.3.5 interop: the room lists are Il2CppSystem lists.
using RoomList = Il2CppSystem.Collections.Generic.List<global::SpatialAudioRoom>;
#else
using RoomList = System.Collections.Generic.List<global::SpatialAudioRoom>;
#endif

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - Client/SiegeRoomCatalog.cs + Client/SiegeBuilding.cs): SquadSiege's buildings from
/// EFT's acoustic rooms. Every indoor SpatialAudioRoom reachable through room connections from the one holding the contact is the
/// building; every portal into an outdoor room is an exit - a door portal must resolve to a door of the map (DoorHandler), any other
/// opening must be walkable (navmesh on both sides, each side inside one of its two rooms). A broken link, an unverified or ambiguous
/// opening, more than 64 rooms or fewer than two exits = no siege. Buildings are cached per room until the room set or the door
/// index changes. Game only (the 1st stage reads the same rooms from its map pack).
/// </summary>
public sealed class SquadSiegeRooms : ISiegeMap
{
    // EFT keeps its initialized rooms here even when unloading an additive group clears AllCrossGroups (COMET).
#if !SPT5
    private static readonly FieldInfo StorageField = typeof(SpatialAudioSystem).GetField(
        "_audioRoomStorage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
#endif

    private readonly List<(RoomList rooms, int count)> _sources = new();
    private readonly HashSet<SpatialAudioRoom> _rooms = new();
    private readonly Dictionary<SpatialAudioRoom, (House house, string reason)> _buildings = new();
    private readonly HashSet<SpatialAudioRoom> _tooBig = new();
    private int _scenes = -1;
    private bool _doorsReady;
    private float _nextRefresh;

    public bool Outdoors(BotComponent bot) =>
        bot != null && !bot.Memory.Location.IsIndoors && bot.Player?.Environment != EnvironmentType.Indoor
        && RoomAt(bot.Position + Vector3.up) == null;

    public SiegeHouse HouseAt(Vector3 point, out string reason)
    {
        Refresh();
        var room = RoomAt(point);
        if (room == null)
        {
            reason = _sources.Count > 0 && _sources[0].count > 0 ? "outdoors" : "noRooms";
            return null;
        }
        if (_buildings.TryGetValue(room, out var cached))
        {
            reason = cached.reason;
            if (cached.house != null)
            {
                foreach (var exit in cached.house.Exits)
                {
                    if (!exit.StillValid)
                    {
                        _buildings.Clear();
                        reason = "exitDoorLost";
                        return null;
                    }
                }
            }
            return cached.house;
        }
        var doors = GameWorldComponent.Instance?.Doors;
        _tooBig.Clear();
        var house = House.Read(room, doors, _doorsReady, out reason, _tooBig);
        if (house != null)
        {
            foreach (var part in house.Rooms)
            {
                _buildings[part] = (house, reason);
            }
        }
        else if (reason != "incompleteRoomGraph")
        {
            _buildings[room] = (null, reason);
            foreach (var part in _tooBig)
            {
                _buildings[part] = (null, reason); // same connected rooms, same answer
            }
        }
        return house;
    }

#if SPT5
    /// <summary>
    /// zzap SimLab (2026-12-23): reads every building of the map once and tells how many a squad could surround and which opening
    /// spoiled the others. No siege had ever started in a 5.0 raid and the gate counters only said "unverifiedExteriorPortal".
    /// </summary>
    internal List<string> Census()
    {
        _nextRefresh = 0f;
        Refresh();
        var lines = new List<string>();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var spoilers = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var exits = new SortedDictionary<int, int>();
        var done = new HashSet<SpatialAudioRoom>();
        var doors = GameWorldComponent.Instance?.Doors;
        int rooms = 0;
        foreach (var room in _rooms)
        {
            if (room == null || !room.IsValid || room.IsOutdoor || done.Contains(room) || !room.gameObject.activeInHierarchy)
            {
                continue;
            }
            rooms++;
            House.Spoiler = null;
            var house = House.Read(room, doors, _doorsReady, out string reason);
            reasons[reason] = reasons.TryGetValue(reason, out int n) ? n + 1 : 1;
            if (house != null)
            {
                foreach (var part in house.Rooms)
                {
                    done.Add(part);
                }
                exits[house.Exits.Count] = exits.TryGetValue(house.Exits.Count, out int e) ? e + 1 : 1;
                lines.Add($"mapped: {house.Rooms.Count} rooms, {house.Exits.Count} exits, first {house.Exits[0].Center:0}");
            }
            else if (House.Spoiler != null)
            {
                spoilers[House.Spoiler] = spoilers.TryGetValue(House.Spoiler, out int k) ? k + 1 : 1;
            }
        }
        lines.Insert(0, $"{_rooms.Count} rooms, {rooms} looked at (doors indexed {_doorsReady}) | {string.Join(", ", reasons)} | buildings by exits {string.Join(", ", exits)}");
        foreach (var spoiler in spoilers)
        {
            lines.Add($"x{spoiler.Value} {spoiler.Key}");
        }
        House.Spoiler = null;
        return lines;
    }
#endif

    private void Refresh()
    {
        float now = Time.time;
        if (now < _nextRefresh && now > _nextRefresh - 5f)
        {
            return;
        }
        _nextRefresh = now + 2f;
        bool doorsReady = GameWorldComponent.Instance?.Doors?.DoorsIndexed == true;
        if (doorsReady != _doorsReady)
        {
            _doorsReady = doorsReady;
            _buildings.Clear();
        }
        var system = SpatialAudioSystem.Instance;
#if SPT5
        // Interop exposes the field as a property - reflection GetField finds nothing there.
        var storage = system == null ? null : system._audioRoomStorage;
#else
        var storage = system == null ? null : StorageField?.GetValue(system) as AudioRoomStorage;
#endif
        var validated = storage?._validSpatialAudioRooms;
        var groups = SpatialAudioCrossSceneGroup.AllCrossGroups;
        int sceneCount = SceneManager.sceneCount;
        bool changed = _scenes != sceneCount || _sources.Count != groups.Count + 1 || !Matches(0, validated);
        for (int i = 0; !changed && i < groups.Count; i++)
        {
            changed = !Matches(i + 1, groups[i] == null ? null : groups[i].AudioRooms);
        }
        if (!changed)
        {
            return;
        }
        _sources.Clear();
        _rooms.Clear();
        _buildings.Clear();
        AddSource(validated);
        foreach (var group in groups)
        {
            AddSource(group == null ? null : group.AudioRooms);
        }
        _scenes = sceneCount;
    }

    // The same room can be in both EFT registries; visit its geometry once per lookup.
    private void AddSource(RoomList source)
    {
        _sources.Add((source, source?.Count ?? 0));
        if (source != null)
        {
            foreach (var room in source)
            {
                if (room != null)
                {
                    _rooms.Add(room);
                }
            }
        }
    }

#if SPT5
    // Interop wrappers are not guaranteed to be the same managed object for the same native list - compare the native pointer.
    private bool Matches(int index, RoomList rooms) =>
        index < _sources.Count && (_sources[index].rooms?.Pointer ?? IntPtr.Zero) == (rooms?.Pointer ?? IntPtr.Zero)
        && _sources[index].count == (rooms?.Count ?? 0);
#else
    private bool Matches(int index, RoomList rooms) =>
        index < _sources.Count && ReferenceEquals(_sources[index].rooms, rooms) && _sources[index].count == (rooms?.Count ?? 0);
#endif

    /// <summary>The smallest active indoor room holding the point (instance id breaks ties, as Unity's scene order did).</summary>
    private SpatialAudioRoom RoomAt(Vector3 point)
    {
        SpatialAudioRoom best = null;
        foreach (var room in _rooms)
        {
            if (room == null || !room.IsValid || room.IsOutdoor || !Contains(room, point) || !room.gameObject.activeInHierarchy)
            {
                continue;
            }
            if (best == null || room.RoomSize < best.RoomSize || (room.RoomSize == best.RoomSize && room.GetInstanceID() < best.GetInstanceID()))
            {
                best = room;
            }
        }
        return best;
    }

    internal static bool Contains(SpatialAudioRoom room, Vector3 point)
    {
        if (!room.Bounds.Contains(point) || room.Colliders == null)
        {
            return false;
        }
        foreach (var box in room.Colliders)
        {
            if (box == null)
            {
                continue;
            }
            var local = box.transform.InverseTransformPoint(point) - box.center;
            var half = box.size * 0.5f;
            if (Math.Abs(local.x) <= half.x && Math.Abs(local.y) <= half.y && Math.Abs(local.z) <= half.z)
            {
                return true;
            }
        }
        return false;
    }

    private sealed class Exit : SiegeExit
    {
        private readonly Door _door;
        private readonly DoorHandler _doors;

        public Exit(string id, Vector3 center, Door door, DoorHandler doors)
            : base(id, center)
        {
            _door = door;
            _doors = doors;
        }

        public Door Door => _door;

        public override bool StillValid =>
            _door is null || (_door != null && _doors != null && _doors.DoorsIndexed && _doors.TryGetDoor(Id, out var now) && now == _door);

        public override bool VisibleFrom(Vector3 eye, float range)
        {
            if ((eye - Center).sqrMagnitude > range * range)
            {
                return false;
            }
            if (!Physics.Linecast(eye, Center, out var hit, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }
            return _door != null && hit.collider != null && hit.collider.GetComponentInParent<Door>() == _door;
        }
    }

    private sealed class House : SiegeHouse
    {
        private const int MAX_ROOMS = 128;

        public readonly HashSet<SpatialAudioRoom> Rooms = new();
#if SPT5
        internal static string Spoiler;

        /// <summary>Census only: the opening that failed and what each sample found.</summary>
        private static string Describe(BaseSpatialAudioPortal portal, BoxCollider box, SpatialAudioRoom a, SpatialAudioRoom b, Vector3 center)
        {
            var scale = box.transform.lossyScale;
            var size = new Vector3(Mathf.Abs(box.size.x * scale.x), Mathf.Abs(box.size.y * scale.y), Mathf.Abs(box.size.z * scale.z));
            bool alongZ = size.z > size.x;
            var normal = Vector3.ProjectOnPlane(alongZ ? box.transform.right : box.transform.forward, Vector3.up).normalized;
            var bottom = box.transform.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f);
            float offset = Mathf.Max(0.75f, Mathf.Min(size.x, size.z) * 0.5f + 0.25f);
            string side(float sign)
            {
                var at = bottom + normal * offset * sign;
                if (!NavMesh.SamplePosition(at, out var hit, 0.65f, NavMesh.AllAreas))
                {
                    return NavMesh.SamplePosition(at, out var far, 3f, NavMesh.AllAreas) ? $"walkable only {far.distance:0.0}m away" : "nothing walkable";
                }
                var p = hit.position + Vector3.up;
                return $"walkable, room {(SquadSiegeRooms.Contains(a, p) ? "in" : SquadSiegeRooms.Contains(b, p) ? "out" : "none")}";
            }
            return $"{portal.portalType} '{portal.name}' under '{portal.transform.parent?.name}' at {center:0} size {size:0.0} | front {side(1f)} | back {side(-1f)}";
        }
#endif

        public override bool Contains(Vector3 point)
        {
            foreach (var room in Rooms)
            {
                if (room != null && room.IsValid && SquadSiegeRooms.Contains(room, point))
                {
                    return true;
                }
            }
            return false;
        }

        public static House Read(SpatialAudioRoom start, DoorHandler doors, bool doorsReady, out string reason, HashSet<SpatialAudioRoom> tooBig = null)
        {
            reason = "incompleteRoomGraph";
            var house = new House();
            var pending = new Queue<SpatialAudioRoom>();
            var portals = new HashSet<BaseSpatialAudioPortal>();
            var seenDoors = new HashSet<Door>();
            pending.Enqueue(start);
            house.Rooms.Add(start);
            while (pending.Count > 0)
            {
                var room = pending.Dequeue();
                if (!room.IsValid || room.roomConnections == null || room.roomConnections.Count == 0)
                {
                    return null;
                }
                foreach (var connection in room.roomConnections)
                {
                    // zzap (SAIN rc3 54c05ae2): windows only carry sound. They neither join rooms nor need a watcher.
                    if (WindowsOnly(connection?.connectingPortals))
                    {
                        continue;
                    }
                    var next = connection?.connectedRoom;
                    if (next == null || !next.IsValid || connection.connectingPortals == null || connection.connectingPortals.Length == 0)
                    {
                        return null;
                    }
                    foreach (var portal in connection.connectingPortals)
                    {
                        if (IsWindow(portal))
                        {
                            continue;
                        }
                        if (portal == null
                            || !((portal.FrontRoom == room && portal.BackRoom == next) || (portal.BackRoom == room && portal.FrontRoom == next))
                            || !LinksBack(next, room, portal))
                        {
                            return null;
                        }
                        if (!next.IsOutdoor || !portals.Add(portal))
                        {
                            continue;
                        }
                        var box = portal.portalCollider;
                        if (box == null)
                        {
                            return null;
                        }
                        var center = box.transform.TransformPoint(box.center);
                        Door door = null;
                        if (portal.portalType == BaseSpatialAudioPortal.PortalType.Opening && Il2.Is<SpatialAudioPortal>(portal, out var native) && !string.IsNullOrEmpty(native.DoorID))
                        {
                            if (!doorsReady || doors == null || !doors.TryGetDoor(native.DoorID, out door) || door == null)
                            {
                                reason = doorsReady ? "unresolvedExitDoor" : "doorIndexPending";
                                return null;
                            }
                            if (!seenDoors.Add(door))
                            {
                                continue;
                            }
                        }
                        else if (!WalkableOpening(box, room, next, center))
                        {
                            // zzap (2026-12-23): a hole nobody can walk through (a window frame, a broken roof, a gap 1 m above the
                            // floor) is no exit. It used to discard the whole building: 281 of 309 rooms on Customs.
                            if (!FloorOnBothSides(box))
                            {
                                continue;
                            }
                            reason = "unverifiedExteriorPortal";
#if SPT5
                            if (SimLab.SimLab.Active)
                            {
                                Spoiler = Describe(portal, box, room, next, center);
                            }
#endif
                            return null;
                        }
                        // Several unlinked acoustic volumes at one opening don't prove two physical exits.
                        foreach (var prior in house.Exits)
                        {
                            if ((prior.Center - center).sqrMagnitude < 1f && (door == null || ((Exit)prior).Door == null))
                            {
                                reason = "ambiguousExteriorPortal";
                                return null;
                            }
                        }
                        house.Exits.Add(new Exit(door != null ? door.Id : "portal-" + portal.ID, center, door, doors));
                    }
                    if (!next.IsOutdoor && house.Rooms.Add(next))
                    {
                        // Bound the work on large, interconnected underground sections. zzap (2026-12-23): 64 left out the Customs
                        // dormitory, where most squad fights in a building happen.
                        if (house.Rooms.Count > MAX_ROOMS)
                        {
                            reason = "tooManyRooms";
                            tooBig?.UnionWith(house.Rooms);
                            return null;
                        }
                        pending.Enqueue(next);
                    }
                }
            }
            reason = house.Exits.Count < 2 ? "fewerThanTwoExits" : "mapped";
            return house.Exits.Count >= 2 ? house : null;
        }

        private static bool LinksBack(SpatialAudioRoom source, SpatialAudioRoom destination, BaseSpatialAudioPortal portal)
        {
            if (source.roomConnections == null)
            {
                return false;
            }
            foreach (var link in source.roomConnections)
            {
                if (link?.connectedRoom == destination && link.connectingPortals != null && Array.IndexOf(link.connectingPortals, portal) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool WindowsOnly(IReadOnlyList<BaseSpatialAudioPortal> portals)
        {
            if (portals == null || portals.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < portals.Count; i++)
            {
                if (!IsWindow(portals[i]))
                {
                    return false;
                }
            }
            return true;
        }

        // A bank of windows has its own component, and Customs keeps untyped windows under two named groups. The second group also
        // holds full-height container entrances, so only low openings count.
        private static bool IsWindow(BaseSpatialAudioPortal portal)
        {
            if (portal == null)
            {
                return false;
            }
            if (portal.portalType == BaseSpatialAudioPortal.PortalType.Window || Il2.Is<MultiWindowPortal>(portal))
            {
                return true;
            }
            if (portal.portalType != BaseSpatialAudioPortal.PortalType.Static
                && !(portal.portalType == BaseSpatialAudioPortal.PortalType.Opening
                    && Il2.Is<SpatialAudioPortal>(portal, out var opening) && string.IsNullOrEmpty(opening.DoorID)))
            {
                return false;
            }
            var box = portal.portalCollider;
            var parent = portal.transform.parent;
            if (box == null || parent == null)
            {
                return false;
            }
            float height = box.bounds.size.y;
            return height > 0f && height < 1.8f
                && (string.Equals(parent.name, "all_windows_portals", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parent.name, "window_portals", StringComparison.OrdinalIgnoreCase));
        }

        private static bool WalkableOpening(BoxCollider box, SpatialAudioRoom a, SpatialAudioRoom b, Vector3 center)
        {
            // Some volumes are authored with their long edge along local Z.
            var scale = box.transform.lossyScale;
            bool alongZ = Mathf.Abs(box.size.z * scale.z) > Mathf.Abs(box.size.x * scale.x);
            var normal = Vector3.ProjectOnPlane(alongZ ? box.transform.right : box.transform.forward, Vector3.up).normalized;
            if (normal.sqrMagnitude < 0.9f)
            {
                return false;
            }
            var bottom = box.transform.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f);
            // A recessed threshold can leave both samples in the doorway itself: look beyond the recess too.
            if (CrossesOpening(box, a, b, center, normal, bottom, 0f) || CrossesOpening(box, a, b, center, normal, bottom, 0.65f))
            {
                return true;
            }
            // Wide openings often have a pillar or a split navmesh in the middle.
            var side = box.transform.TransformVector(alongZ ? Vector3.forward * (box.size.z * 0.25f) : Vector3.right * (box.size.x * 0.25f));
            return side.sqrMagnitude > 0.09f
                && (CrossesOpening(box, a, b, center, normal, bottom + side, 0f)
                    || CrossesOpening(box, a, b, center, normal, bottom - side, 0f)
                    || CrossesOpening(box, a, b, center, normal, bottom + side, 0.65f)
                    || CrossesOpening(box, a, b, center, normal, bottom - side, 0.65f));
        }

        /// <summary>Somebody could stand right in front of the opening on both sides, at the height of its lower edge.</summary>
        private static bool FloorOnBothSides(BoxCollider box)
        {
            var scale = box.transform.lossyScale;
            float x = Mathf.Abs(box.size.x * scale.x), z = Mathf.Abs(box.size.z * scale.z);
            var normal = Vector3.ProjectOnPlane(z > x ? box.transform.right : box.transform.forward, Vector3.up).normalized;
            if (normal.sqrMagnitude < 0.9f)
            {
                return false; // a hatch in a floor or a roof
            }
            var bottom = box.transform.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f);
            var side = z > x ? box.transform.TransformVector(Vector3.forward * (box.size.z * 0.25f)) : box.transform.TransformVector(Vector3.right * (box.size.x * 0.25f));
            float offset = Mathf.Max(0.75f, Mathf.Min(x, z) * 0.5f + 0.25f);
            bool Floor(float sign)
            {
                for (int i = -1; i <= 1; i++)
                {
                    if (NavMesh.SamplePosition(bottom + side * i + normal * offset * sign, out _, 0.65f, NavMesh.AllAreas))
                    {
                        return true;
                    }
                }
                return false;
            }
            return Floor(1f) && Floor(-1f);
        }

        private static bool SameThreshold(float front, float back) =>
            Mathf.Abs(front - back) <= 0.55f && Mathf.Abs(front) <= 0.65f && Mathf.Abs(back) <= 0.65f;

        private static bool CrossesOpening(BoxCollider box, SpatialAudioRoom a, SpatialAudioRoom b, Vector3 center, Vector3 normal, Vector3 bottom, float extra)
        {
            var scale = box.transform.lossyScale;
            float depth = Mathf.Min(Mathf.Abs(scale.z * box.size.z), Mathf.Abs(scale.x * box.size.x));
            float offset = Mathf.Max(0.75f, depth * 0.5f + 0.25f) + extra;
            if (!NavMesh.SamplePosition(bottom + normal * offset, out var front, 0.65f, NavMesh.AllAreas)
                || !NavMesh.SamplePosition(bottom - normal * offset, out var back, 0.65f, NavMesh.AllAreas)
                || (extra > 0f && !SameThreshold(front.position.y - bottom.y, back.position.y - bottom.y))
                || Vector3.Dot(front.position - center, normal) <= 0f
                || Vector3.Dot(back.position - center, normal) >= 0f
                || NavMesh.Raycast(front.position, back.position, out _, NavMesh.AllAreas))
            {
                return false;
            }
            var f = front.position + Vector3.up;
            var r = back.position + Vector3.up;
            if (extra > 0f && Physics.Linecast(f, r, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            return (SquadSiegeRooms.Contains(a, f) && SquadSiegeRooms.Contains(b, r)) || (SquadSiegeRooms.Contains(a, r) && SquadSiegeRooms.Contains(b, f));
        }
    }
}
