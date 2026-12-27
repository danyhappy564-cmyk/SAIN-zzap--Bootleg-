using System;

namespace SAIN.Helpers;

public static class MathHelpers
{
    /// <summary>
    /// Clamps a boxed float or int and keeps its type. zzap 1.1.3: an int was unboxed as a float, which threw and stopped the F6 window from
    /// drawing on the page with "Low Ammo Rounds"; a float result could not be written back to an int setting either.
    /// </summary>
    public static object ClampObject(object value, float min, float max)
    {
        if (value != null)
        {
            if (value is float number)
            {
                return Math.Max(min, Math.Min(max, number));
            }
            if (value is int whole)
            {
                return Math.Max((int)Math.Round(min), Math.Min((int)Math.Round(max), whole));
            }
            Logger.LogError($"{value.GetType()}");
        }
        else
        {
            Logger.LogError($"Null!?");
        }
        return value;
    }
}
