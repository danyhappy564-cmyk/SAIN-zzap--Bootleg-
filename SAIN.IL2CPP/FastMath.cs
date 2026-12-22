using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SAIN.Helpers;

/// <summary>
/// Unity's simple math in plain C#. FastMathWeaver points SAIN's calls here after the build (see there for why), so the source
/// keeps the normal Unity names. Same formulas as Unity's; the names are Type_method, checked by signature when weaving.
/// Nothing in here may call the original: no "new Vector3(..)", no operators on the vectors - fields only.
/// </summary>
public static unsafe class FastMath
{
    // ---- Vector3 ----
    private static Vector3 V(float x, float y, float z)
    {
        Vector3 v = default;
        v.x = x;
        v.y = y;
        v.z = z;
        return v;
    }

    private static float Length(float x, float y, float z) => (float)Math.Sqrt(x * x + y * y + z * z);

    public static Vector3 Vector3_new(float x, float y, float z) => V(x, y, z);

    public static void Vector3_ctor(ref Vector3 v, float x, float y, float z)
    {
        v.x = x;
        v.y = y;
        v.z = z;
    }

    public static Vector3 Vector3_get_zero() => default;
    public static Vector3 Vector3_get_up() => V(0f, 1f, 0f);
    public static Vector3 Vector3_get_down() => V(0f, -1f, 0f);
    public static Vector3 Vector3_get_forward() => V(0f, 0f, 1f);
    public static Vector3 Vector3_get_back() => V(0f, 0f, -1f);
    public static Vector3 Vector3_get_right() => V(1f, 0f, 0f);
    public static Vector3 Vector3_get_left() => V(-1f, 0f, 0f);
    public static Vector3 Vector3_op_Addition(Vector3 a, Vector3 b) => V(a.x + b.x, a.y + b.y, a.z + b.z);
    public static Vector3 Vector3_op_Subtraction(Vector3 a, Vector3 b) => V(a.x - b.x, a.y - b.y, a.z - b.z);
    public static Vector3 Vector3_op_UnaryNegation(Vector3 a) => V(-a.x, -a.y, -a.z);
    public static Vector3 Vector3_op_Multiply(Vector3 a, float d) => V(a.x * d, a.y * d, a.z * d);
    public static Vector3 Vector3_op_Multiply(float d, Vector3 a) => V(a.x * d, a.y * d, a.z * d);
    public static Vector3 Vector3_op_Division(Vector3 a, float d) => V(a.x / d, a.y / d, a.z / d);

    public static bool Vector3_op_Equality(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float y = a.y - b.y;
        float z = a.z - b.z;
        return x * x + y * y + z * z < 9.99999944E-11f;
    }

    public static bool Vector3_op_Inequality(Vector3 a, Vector3 b) => !Vector3_op_Equality(a, b);
    public static float Vector3_get_magnitude(ref Vector3 v) => Length(v.x, v.y, v.z);
    public static float Vector3_get_sqrMagnitude(ref Vector3 v) => v.x * v.x + v.y * v.y + v.z * v.z;

    public static Vector3 Vector3_get_normalized(ref Vector3 v)
    {
        float length = Length(v.x, v.y, v.z);
        return length > 1E-05f ? V(v.x / length, v.y / length, v.z / length) : default;
    }

    public static void Vector3_Normalize(ref Vector3 v) => v = Vector3_get_normalized(ref v);
    public static float Vector3_Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    public static Vector3 Vector3_Cross(Vector3 a, Vector3 b) => V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    public static float Vector3_Distance(Vector3 a, Vector3 b) => Length(a.x - b.x, a.y - b.y, a.z - b.z);

    public static float Vector3_Angle(Vector3 from, Vector3 to)
    {
        float length = (float)Math.Sqrt(Vector3_get_sqrMagnitude(ref from) * Vector3_get_sqrMagnitude(ref to));
        if (length < 1E-15f)
        {
            return 0f;
        }
        return (float)Math.Acos(Mathf_Clamp(Vector3_Dot(from, to) / length, -1f, 1f)) * 57.29578f;
    }

    public static float Vector3_SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
    {
        return Vector3_Angle(from, to) * Mathf_Sign(Vector3_Dot(axis, Vector3_Cross(from, to)));
    }

    public static Vector3 Vector3_Lerp(Vector3 a, Vector3 b, float t)
    {
        t = Mathf_Clamp01(t);
        return V(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    }

    // ---- Vector2 ----
    private static Vector2 V(float x, float y)
    {
        Vector2 v = default;
        v.x = x;
        v.y = y;
        return v;
    }

    public static Vector2 Vector2_new(float x, float y) => V(x, y);

    public static void Vector2_ctor(ref Vector2 v, float x, float y)
    {
        v.x = x;
        v.y = y;
    }

    public static void Vector2_Set(ref Vector2 v, float x, float y)
    {
        v.x = x;
        v.y = y;
    }

    public static Vector2 Vector2_get_zero() => default;
    public static Vector2 Vector2_op_Subtraction(Vector2 a, Vector2 b) => V(a.x - b.x, a.y - b.y);
    public static Vector2 Vector2_op_Multiply(Vector2 a, float d) => V(a.x * d, a.y * d);
    public static float Vector2_get_magnitude(ref Vector2 v) => (float)Math.Sqrt(v.x * v.x + v.y * v.y);
    public static float Vector2_get_sqrMagnitude(ref Vector2 v) => v.x * v.x + v.y * v.y;
    public static float Vector2_Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;

    // ---- Mathf ----
    public static float Mathf_Max(float a, float b) => a > b ? a : b;
    public static float Mathf_Min(float a, float b) => a < b ? a : b;
    public static int Mathf_Max(int a, int b) => a > b ? a : b;
    public static int Mathf_Min(int a, int b) => a < b ? a : b;
    public static float Mathf_Abs(float f) => Math.Abs(f);
    public static float Mathf_Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
    public static int Mathf_Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    public static float Mathf_Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    public static float Mathf_Lerp(float a, float b, float t) => a + (b - a) * Mathf_Clamp01(t);
    public static float Mathf_InverseLerp(float a, float b, float value) => a != b ? Mathf_Clamp01((value - a) / (b - a)) : 0f;
    public static float Mathf_Sign(float f) => f >= 0f ? 1f : -1f;
    public static float Mathf_Sqrt(float f) => (float)Math.Sqrt(f);
    public static float Mathf_Sin(float f) => (float)Math.Sin(f);
    public static float Mathf_Cos(float f) => (float)Math.Cos(f);
    public static float Mathf_Asin(float f) => (float)Math.Asin(f);
    public static float Mathf_Atan2(float y, float x) => (float)Math.Atan2(y, x);
    public static float Mathf_Exp(float f) => (float)Math.Exp(f);
    public static float Mathf_Round(float f) => (float)Math.Round(f);
    public static float Mathf_Floor(float f) => (float)Math.Floor(f);
    public static int Mathf_RoundToInt(float f) => (int)Math.Round(f);
    public static int Mathf_FloorToInt(float f) => (int)Math.Floor(f);
    public static int Mathf_CeilToInt(float f) => (int)Math.Ceiling(f);
    public static float Mathf_Repeat(float t, float length) => Mathf_Clamp(t - (float)Math.Floor(t / length) * length, 0f, length);

    public static float Mathf_DeltaAngle(float current, float target)
    {
        float delta = Mathf_Repeat(target - current, 360f);
        return delta > 180f ? delta - 360f : delta;
    }

    // ---- Quaternion ----
    public static Vector3 Quaternion_op_Multiply(Quaternion q, Vector3 p)
    {
        float x = q.x * 2f;
        float y = q.y * 2f;
        float z = q.z * 2f;
        float xx = q.x * x;
        float yy = q.y * y;
        float zz = q.z * z;
        float xy = q.x * y;
        float xz = q.x * z;
        float yz = q.y * z;
        float wx = q.w * x;
        float wy = q.w * y;
        float wz = q.w * z;
        return V(
            (1f - (yy + zz)) * p.x + (xy - wz) * p.y + (xz + wy) * p.z,
            (xy + wz) * p.x + (1f - (xx + zz)) * p.y + (yz - wx) * p.z,
            (xz - wy) * p.x + (yz + wx) * p.y + (1f - (xx + yy)) * p.z
        );
    }

    // ---- Color ----
    private static Color C(float r, float g, float b, float a)
    {
        Color c = default;
        c.r = r;
        c.g = g;
        c.b = b;
        c.a = a;
        return c;
    }

    public static Color Color_new(float r, float g, float b) => C(r, g, b, 1f);
    public static Color Color_new(float r, float g, float b, float a) => C(r, g, b, a);
    public static Color Color_get_white() => C(1f, 1f, 1f, 1f);
    public static Color Color_get_red() => C(1f, 0f, 0f, 1f);
    public static Color Color_get_green() => C(0f, 1f, 0f, 1f);
    public static Color Color_get_blue() => C(0f, 0f, 1f, 1f);
    public static Color Color_get_magenta() => C(1f, 0f, 1f, 1f);

    // ---- Object: "==" is true for a destroyed object and null ----
    private static bool Alive(Object o) => o.m_CachedPtr != IntPtr.Zero;

    public static bool Object_op_Equality(Object a, Object b)
    {
        if (a is null)
        {
            return b is null || !Alive(b);
        }
        return b is null ? !Alive(a) : a.Pointer == b.Pointer;
    }

    public static bool Object_op_Inequality(Object a, Object b) => !Object_op_Equality(a, b);
    public static bool Object_op_Implicit(Object o) => o is not null && Alive(o);

    // ---- Raycast results: read and written in place instead of one boxed copy per element ----
    public static T NativeArray_get_Item<T>(NativeArray<T> array, int index)
        where T : new() => Unsafe.Read<T>(Element(array, index));

    public static void NativeArray_set_Item<T>(NativeArray<T> array, int index, T value)
        where T : new() => Unsafe.Write(Element(array, index), value);

    public static int NativeArray_get_Length<T>(NativeArray<T> array)
        where T : new() => array.m_Length;

    private static void* Element<T>(NativeArray<T> array, int index)
        where T : new()
    {
        if ((uint)index >= (uint)array.m_Length)
        {
            throw new IndexOutOfRangeException();
        }
        return (byte*)array.m_Buffer + (long)index * Unsafe.SizeOf<T>();
    }

    /// <summary>A ray that hit nothing has no collider id: no need to ask the game for the object.</summary>
    public static Collider RaycastHit_get_collider(ref RaycastHit hit) => hit.m_Collider.m_rawData == 0UL ? null : hit.collider;

    // ---- Time: straight to the engine function, which returns a plain number (Time.time itself boxes it) ----
    private static readonly delegate* unmanaged<float> _time = (delegate* unmanaged<float>)Engine("UnityEngine.Time::get_time");
    private static readonly delegate* unmanaged<float> _deltaTime = (delegate* unmanaged<float>)Engine("UnityEngine.Time::get_deltaTime");
    private static readonly delegate* unmanaged<int> _frameCount = (delegate* unmanaged<int>)Engine("UnityEngine.Time::get_frameCount");
    private static readonly delegate* unmanaged<float> _realtime = (delegate* unmanaged<float>)Engine("UnityEngine.Time::get_realtimeSinceStartup");

    private static IntPtr Engine(string name) => IL2CPP.il2cpp_resolve_icall(name);

    public static float Time_get_time() => _time != null ? _time() : Time.time;
    public static float Time_get_deltaTime() => _deltaTime != null ? _deltaTime() : Time.deltaTime;
    public static int Time_get_frameCount() => _frameCount != null ? _frameCount() : Time.frameCount;
    public static float Time_get_realtimeSinceStartup() => _realtime != null ? _realtime() : Time.realtimeSinceStartup;

    /// <summary>Which Time functions were found in the engine (for the in-game check).</summary>
    public static string EngineTime => $"time={_time != null} delta={_deltaTime != null} frame={_frameCount != null} real={_realtime != null}";
}
