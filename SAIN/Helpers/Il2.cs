using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.AI;
#if SPT5
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif

namespace SAIN.Helpers;

/// <summary>
/// Type and identity checks on game objects, written once for both game versions. Under IL2CPP a wrapper only knows the type
/// it was declared with (so C#'s is / as can be wrong) and one game object can arrive in two wrappers (so ReferenceEquals can
/// be wrong). On 4.1 these are the plain C# operators.
/// </summary>
internal static class Il2
{
#if SPT5
    /// <summary>Works for game classes and game interfaces alike.</summary>
    internal static T As<T>(object o)
        where T : class => o as T ?? (o is Il2CppObjectBase b ? b.TryCast<T>() : (o as IIl2CppObjectBase)?.TryCast<T>());

    internal static bool Is<T>(object o)
        where T : class => As<T>(o) != null;

    internal static bool Is<T>(object o, out T value)
        where T : class => (value = As<T>(o)) != null;

    internal static IntPtr PointerOf(object o) => o is Il2CppObjectBase b ? b.Pointer : (o as IIl2CppObjectBase)?.Pointer ?? IntPtr.Zero;

    internal static bool Same(object a, object b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }
        IntPtr pointer = PointerOf(a);
        return pointer != IntPtr.Zero && pointer == PointerOf(b);
    }

    /// <summary>Name of the real game class, for logs.</summary>
    internal static string TypeName(object o) => o is Il2CppObjectBase x ? x.Cast<Il2CppSystem.Object>().GetIl2CppType().Name : o?.GetType().Name;
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static T As<T>(object o)
        where T : class => o as T;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Is<T>(object o)
        where T : class => o is T;

    internal static bool Is<T>(object o, out T value)
        where T : class => (value = o as T) != null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Same(object a, object b) => ReferenceEquals(a, b);

    internal static string TypeName(object o) => o?.GetType().Name;
#endif
}

/// <summary>
/// Values kept per game object. 4.1 keeps the weak table; under IL2CPP a weak table on wrappers forgets at once (the wrapper
/// is thrown away, the game object lives on), so the native pointer is the key and the raid's end clears it.
/// </summary>
internal sealed class GameTable<TKey, TValue>
#if SPT5
    where TKey : Il2CppObjectBase
#else
    where TKey : class
#endif
    where TValue : class, new()
{
#if SPT5
    private readonly Dictionary<IntPtr, (TKey Key, TValue Value)> _map = [];

    internal GameTable() => GameTables.All.Add(_map.Clear);

    internal bool TryGetValue(TKey key, out TValue value)
    {
        value = null;
        if (key == null || !_map.TryGetValue(key.Pointer, out var entry))
        {
            return false;
        }
        value = entry.Value;
        return true;
    }

    internal TValue GetOrCreateValue(TKey key)
    {
        if (!TryGetValue(key, out var value))
        {
            _map[key.Pointer] = (key, value = new TValue());
        }
        return value;
    }

    internal void Clear() => _map.Clear();
#else
    private ConditionalWeakTable<TKey, TValue> _map = new();

    internal bool TryGetValue(TKey key, out TValue value) => _map.TryGetValue(key, out value);

    internal TValue GetOrCreateValue(TKey key) => _map.GetOrCreateValue(key);

    internal void Clear() => _map = new();
#endif
}

/// <summary>Every <see cref="GameTable{TKey, TValue}"/> made (static ones), so the raid's end can empty them.</summary>
internal static class GameTables
{
    internal static readonly List<Action> All = [];

    internal static void ClearRaid()
    {
        foreach (var clear in All)
        {
            clear();
        }
#if SPT5
        NativeEvents.ClearRaid();
#endif
    }
}

/// <summary>
/// Engine calls that fill an array. Under IL2CPP a C# array is copied on the way in and the results never come back, so a
/// native array takes them and only the filled part is copied out.
/// </summary>
internal static class GameArrays
{
#if SPT5
    private static Il2CppReferenceArray<Collider> _colliders = new(64);
    private static Il2CppStructArray<RaycastHit> _hits = new(32);
    private static Il2CppStructArray<Vector3> _corners = new(64);

    private static int TakeColliders(int count, Collider[] into)
    {
        for (int i = 0; i < count; i++)
        {
            into[i] = _colliders[i];
            _colliders[i] = null;
        }
        return count;
    }

    private static void Fit(Collider[] into)
    {
        // The engine must not find more than the caller's array holds
        if (_colliders.Length != into.Length)
        {
            _colliders = new(into.Length);
        }
    }
#endif

    internal static int OverlapSphere(Vector3 point, float radius, Collider[] into, int mask, QueryTriggerInteraction triggers = QueryTriggerInteraction.UseGlobal)
    {
#if SPT5
        Fit(into);
        return TakeColliders(Physics.OverlapSphereNonAlloc(point, radius, _colliders, mask, triggers), into);
#else
        return Physics.OverlapSphereNonAlloc(point, radius, into, mask, triggers);
#endif
    }

    internal static int OverlapBox(Vector3 center, Vector3 halfExtents, Collider[] into, Quaternion rotation, int mask)
    {
#if SPT5
        Fit(into);
        return TakeColliders(Physics.OverlapBoxNonAlloc(center, halfExtents, _colliders, rotation, mask), into);
#else
        return Physics.OverlapBoxNonAlloc(center, halfExtents, into, rotation, mask);
#endif
    }

    internal static int SphereCast(Vector3 from, float radius, Vector3 direction, RaycastHit[] into, float distance, int mask)
    {
#if SPT5
        if (_hits.Length != into.Length)
        {
            _hits = new(into.Length);
        }
        int count = Physics.SphereCastNonAlloc(from, radius, direction, _hits, distance, mask);
        for (int i = 0; i < count; i++)
        {
            into[i] = _hits[i];
        }
        return count;
#else
        return Physics.SphereCastNonAlloc(from, radius, direction, into, distance, mask);
#endif
    }

    internal static int Corners(NavMeshPath path, Vector3[] into)
    {
#if SPT5
        if (_corners.Length < into.Length)
        {
            _corners = new(into.Length);
        }
        int count = Math.Min(path.GetCornersNonAlloc(_corners), into.Length);
        for (int i = 0; i < count; i++)
        {
            into[i] = _corners[i];
        }
        return count;
#else
        return path.GetCornersNonAlloc(into);
#endif
    }
}

#if SPT5
/// <summary>
/// Game events under IL2CPP: "obj.X -= handler" builds a new native delegate each time and so removes nothing. The native
/// delegate made when subscribing is kept here per game object, event and handler, and the same one is taken off again.
/// </summary>
internal static class NativeEvents
{
    private readonly record struct Key(IntPtr Source, string Name, Delegate Handler);

    private static readonly Dictionary<Key, List<Il2CppObjectBase>> _links = [];

    internal static int Count => _links.Count;

    internal static void Add<T>(object source, string name, Action<T> add, Delegate handler)
        where T : Il2CppObjectBase
    {
        T native = DelegateSupport.ConvertDelegate<T>(handler);
        add(native);
        var key = new Key(Il2.PointerOf(source), name, handler);
        if (!_links.TryGetValue(key, out var list))
        {
            _links[key] = list = [];
        }
        list.Add(native);
    }

    internal static void Remove<T>(object source, string name, Action<T> remove, Delegate handler)
        where T : Il2CppObjectBase
    {
        var key = new Key(Il2.PointerOf(source), name, handler);
        if (!_links.TryGetValue(key, out var list))
        {
            return;
        }
        T native = (T)list[^1];
        list.RemoveAt(list.Count - 1);
        if (list.Count == 0)
        {
            _links.Remove(key);
        }
        remove(native);
    }

    /// <summary>Raid end: let go of what the raid's objects never took off (static events stay, they outlive the raid).</summary>
    internal static void ClearRaid()
    {
        foreach (var key in new List<Key>(_links.Keys))
        {
            if (key.Source != IntPtr.Zero)
            {
                _links.Remove(key);
            }
        }
    }
}
#endif
