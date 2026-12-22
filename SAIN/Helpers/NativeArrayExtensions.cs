using Unity.Collections;

namespace SAIN.Helpers;

public static class NativeArrayExtensions
{
    /// <summary>IsCreated that also takes an array nobody has made yet (a null wrapper in some game versions).</summary>
    public static bool Alive<T>(this NativeArray<T> array)
        where T : struct
    {
#if SPT5
        return array is not null && array.IsCreated; // not "!=": the wrapper overloads it and throws on null
#else
        return array.IsCreated;
#endif
    }
}
