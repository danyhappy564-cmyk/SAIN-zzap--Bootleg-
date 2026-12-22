using Unity.Collections;

namespace SAIN.Helpers;

public static class NativeArrayExtensions
{
    /// <summary>IsCreated that also takes an array nobody has made yet (a null wrapper in some game versions).</summary>
    public static bool Alive<T>(this NativeArray<T> array)
        where T : struct
    {
#if SPT5
        return array != null && array.IsCreated;
#else
        return array.IsCreated;
#endif
    }
}
