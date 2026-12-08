using System;
using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppList = Il2CppSystem.Collections.Generic;

namespace SAIN
{
    /// <summary>
    /// SPT 5.0 (IL2CPP): game helpers SAIN calls with its own managed lists/arrays. In the 1.3.5 interop the game's versions take
    /// Il2CppSystem collections only, so these keep the 4.1 names and managed signatures (nearer namespace wins, the shared
    /// source stays as it is). The game call gets a reused native list per element type; results are copied into SAIN's list.
    /// </summary>
    public static class Spt5CollectionExtensions
    {
        // ---- 4.1 EFT.EnumerableExtensions / MyExtensions (generic, managed) ----

        public static T PickRandom<T>(this IEnumerable<T> enumerable)
        {
            int index = UnityEngine.Random.Range(0, enumerable.Count());
            return enumerable.ElementAt(index);
        }

        public static T PickRandom<T>(this IReadOnlyList<T> options)
        {
            return options[UnityEngine.Random.Range(0, options.Count)];
        }

        /// <summary>4.1 game Dictionary.Random(): one entry at random (BotExtractManager's exfil pick).</summary>
        public static KeyValuePair<TKey, TValue> Random<TKey, TValue>(this Dictionary<TKey, TValue> dictionary)
        {
            return dictionary.ElementAt(UnityEngine.Random.Range(0, dictionary.Count));
        }

        public static void ExecuteForEach<T>(this IEnumerable<T> collection, Action<T> action)
        {
            foreach (T item in collection)
            {
                action(item);
            }
        }

        public static void ExecuteForEach<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dictionary, Action<TKey, TValue> action)
        {
            foreach (var pair in dictionary)
            {
                action(pair.Key, pair.Value);
            }
        }

        public static void AddRange<T>(this HashSet<T> set, IEnumerable<T> items)
        {
            foreach (T item in items)
            {
                set.Add(item);
            }
        }

        /// <summary>4.1 EnumerableExtensions.AddRange for dictionaries: adds the keys the source doesn't have yet.</summary>
        public static void AddRange<T, S>(this IDictionary<T, S> source, IDictionary<T, S> collection)
        {
            if (collection == null)
            {
                throw new ArgumentNullException(nameof(collection));
            }
            foreach (var pair in collection)
            {
                if (!source.ContainsKey(pair.Key))
                {
                    source.Add(pair.Key, pair.Value);
                }
            }
        }

        /// <summary>4.1 EFT.StringExtensions.IsNullOrEmpty(this string).</summary>
        public static bool IsNullOrEmpty(this string value) => string.IsNullOrEmpty(value);

        private static Il2CppSystem.Predicate<T> ToNative<T>(Predicate<T> predicate)
        {
            // The interop Predicate converts from Func<T, bool> only.
            return predicate == null ? null : (Il2CppSystem.Predicate<T>)new Func<T, bool>(x => predicate(x));
        }

        /// <summary>HarmonyLib's AddRangeToArray for 4.1 arrays; on 5.0 the game hands out Il2Cpp arrays (IEnumerable).</summary>
        public static T[] AddRangeToArray<T>(this IEnumerable<T> first, IEnumerable<T> second)
        {
            return first.Concat(second).ToArray();
        }

        // ---- game inventory queries (EFT.InventoryLogic) with managed buffers ----

        private static class NativeBuffer<T>
        {
            internal static readonly Il2CppList.List<T> List = new();
        }

        // SAIN passes static readonly slot arrays - one native copy per array, not one per call.
        private static readonly Dictionary<EquipmentSlot[], Il2CppStructArray<EquipmentSlot>> _nativeSlots = new();

        private static Il2CppStructArray<EquipmentSlot> NativeSlots(EquipmentSlot[] slots)
        {
            if (!_nativeSlots.TryGetValue(slots, out var native))
            {
                native = new Il2CppStructArray<EquipmentSlot>(slots);
                _nativeSlots[slots] = native;
            }
            return native;
        }

        private static void CopyOut<T>(Il2CppList.List<T> from, List<T> to)
        {
            int count = from.Count;
            for (int i = 0; i < count; i++)
            {
                to.Add(from[i]);
            }
            from.Clear();
        }

        public static void GetItemComponentsInChildrenNonAlloc<T>(this Item thisItem, List<T> preAllocatedList, bool onlyMerged = true)
            where T : ItemComponent
        {
            var buffer = NativeBuffer<T>.List;
            buffer.Clear();
            ItemExtensions.GetItemComponentsInChildrenNonAlloc(thisItem, buffer, onlyMerged);
            CopyOut(buffer, preAllocatedList);
        }

        public static void GetAllItemsNonAlloc<T>(this Item thisItem, List<T> preAllocatedList, bool onlyMerged = false, bool includeParent = true)
            where T : Item
        {
            var buffer = NativeBuffer<T>.List;
            buffer.Clear();
            ItemExtensions.GetAllItemsNonAlloc(thisItem, buffer, onlyMerged, includeParent);
            CopyOut(buffer, preAllocatedList);
        }

        public static void GetReachableItemsOfTypeNonAlloc<TItem>(this InventoryController inventory, List<TItem> preAllocatedList, Predicate<TItem> predicate = null)
            where TItem : Item
        {
            var buffer = NativeBuffer<TItem>.List;
            buffer.Clear();
            inventory.GetReachableItemsOfTypeNonAlloc(buffer, ToNative(predicate));
            CopyOut(buffer, preAllocatedList);
        }

        public static void GetAcceptableItemsNonAlloc<TItem>(this InventoryController inventory, EquipmentSlot[] equipmentSlots, List<TItem> preAllocatedList, Predicate<TItem> predicate = null)
            where TItem : Item
        {
            var buffer = NativeBuffer<TItem>.List;
            buffer.Clear();
            inventory.GetAcceptableItemsNonAlloc(
                NativeSlots(equipmentSlots),
                buffer,
                ToNative(predicate),
                null
            );
            CopyOut(buffer, preAllocatedList);
        }
    }
}
