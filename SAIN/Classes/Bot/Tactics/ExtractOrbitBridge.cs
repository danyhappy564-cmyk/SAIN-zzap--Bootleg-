using System;
using System.Reflection;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// zzap 8.2 (user 2026-12-04 "just put it in"): ORBIT's public read-only telemetry, Orbit.Api.OrbitTelemetry.GetBotObjective(profileId)
/// .ExtractReason - the same lookup SimLabProbe and COMET use. A bot ORBIT is walking out of the raid counts as leaving for
/// ContactAvoidance (withdrawal +15 %, avoidance +25 %). Read only: nothing in ORBIT is changed or called besides this getter.
/// Without ORBIT, or when its API no longer matches, it stays off without errors.
/// Kept in its own *OrbitBridge* file: the static check's P15 rule allows ORBIT code only in such bridges.
/// </summary>
public static class ExtractObjectiveBridge
{
    private static bool _looked;
    private static Func<string, object> _objective;
    private static FieldInfo _extractReason;

    public static bool Leaving(string profileId)
    {
        if (!_looked)
        {
            _looked = true;
            try
            {
                var method = HarmonyLib.AccessTools.TypeByName("Orbit.Api.OrbitTelemetry")?.GetMethod("GetBotObjective", [typeof(string)]);
                var field = method?.ReturnType.GetField("ExtractReason");
                if (field?.FieldType == typeof(string) && !method.ReturnType.IsValueType)
                {
                    _objective = (Func<string, object>)Delegate.CreateDelegate(typeof(Func<string, object>), method);
                    _extractReason = field;
                    TacticDiagnostics.Count("bridge.extractObjective.ready");
                }
            }
            catch
            {
                _objective = null;
            }
        }
        if (_objective == null || string.IsNullOrEmpty(profileId))
        {
            return false;
        }
        try
        {
            return _objective(profileId) is { } objective && _extractReason.GetValue(objective) is string { Length: > 0 };
        }
        catch
        {
            _objective = null;
            TacticDiagnostics.Count("bridge.extractObjective.failed");
            return false;
        }
    }
}
