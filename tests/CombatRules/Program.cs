// Rules that came with SAIN 5.0.0 RC5.2 (cases after its Tests/Unit/ModifierMaths, BulletFlyBy and LongRangeSidestep, MIT).
// The game's own types are small stand-ins at the bottom; everything under Real/ is the mod's own file.
using EFT;
using SAIN.Components;
using SAIN.Components.BotComponentSpace.Classes.EnemyClasses;
using SAIN.Helpers;
using SAIN.SAINComponent.Classes;
using SAIN.SAINComponent.Classes.Mover;
using SAIN.SAINComponent.Classes.WeaponFunction;
using UnityEngine;

int passed = 0, failed = 0;
void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
void Near(float actual, float expected, string what)
{
    if (Math.Abs(actual - expected) > .001f) throw new Exception($"{what}: expected {expected}, got {actual}");
}

Test("aim: hurt arms slow it, the bot's own stance steadies it", () =>
{
    Near(CombatModifiers.InjuryAim(1f), 1f, "healthy");
    Near(CombatModifiers.InjuryAim(1.6f), .625f, "hurt arms");
    Near(CombatModifiers.PoseAim(true, 0, 1.3f, 1.2f), 1.3f, "prone");
    Near(CombatModifiers.PoseAim(false, 0, 1.3f, 1.2f), 1.2f, "crouched");
    Near(CombatModifiers.PoseAim(false, 1, 1.3f, 1.2f), 1f, "standing");
    Near(CombatModifiers.FasterAim(.05f, .33f, .2f), .2f, "the minimum must not slow a quick bot");
    Near(CombatModifiers.FasterAim(.1f, .33f, 1f), .33f, "the minimum");
});
Test("a light dazzles by distance and never helps the bot", () =>
{
    Near(CombatModifiers.DazzleStrength(3, 40, false), 1, "in the face");
    Near(CombatModifiers.DazzleStrength(20, 40, false), 1, "half the range");
    Near(CombatModifiers.DazzleStrength(30, 40, false), .5f, "fading");
    Near(CombatModifiers.DazzleStrength(70, 40, true), 0, "past the range");
    Near(CombatModifiers.DazzleStrength(3, 0, false), 0, "range 0 turns it off");
    Near(CombatModifiers.DazzleCoef(1, 3), 3, "full");
    Near(CombatModifiers.DazzleCoef(0, 3), 1, "none");
    Near(CombatModifiers.DazzleCoef(1.5f, .25f), 1, "a weak setting");
});
Test("suppression: any strength keeps a penalty a penalty", () =>
{
    Near(CombatModifiers.SuppressionCoef(1.5f, .5f), 1.25f, "half strength");
    Near(CombatModifiers.SuppressionCoef(.8f, 1), .8f, "the presets' strength 1 changes nothing");
    Near(CombatModifiers.SuppressionCoef(.8f, 100), .01f, "floor");
    Near(CombatModifiers.Resist(1, .5f), .5f, "an amount of exactly 1 is resisted too");
});
Test("far enemy: given up, not brought back by old news or the next sound", () =>
{
    var far = new FarEnemyGiveUp();
    bool GiveUp(float now, bool known, float info) => far.ShallGiveUp(now, known, info, false, 60);
    Check(!GiveUp(10, false, 10), "first contact");
    Check(GiveUp(71, true, 50), "timer runs out despite glimpses");
    Check(GiveUp(72, false, 50), "old position alone");
    Check(GiveUp(90, false, 89), "a sound soon after");
    Check(!GiveUp(200, false, 199), "a later contact starts fresh");
    Check(!GiveUp(259, true, 220), "within the fresh minute");
    Check(GiveUp(261, true, 220), "fresh minute over");
});
Test("a target that stopped is not led", () =>
{
    var motion = new TargetMotion();
    object enemy = new();
    var run = new Vector3(5, 0, 0);
    Check(motion.Velocity(enemy, Vector3.zero, run, 1f) == run, "first look");
    Check(motion.Velocity(enemy, new Vector3(1, 0, 0), run, 1.2f) == run, "moving");
    Check(motion.Velocity(enemy, new Vector3(1, 0, 0), run, 1.35f) == run, "paused for a moment");
    Check(motion.Velocity(enemy, new Vector3(1, 0, 0), run, 1.5f) == Vector3.zero, "stopped, the game still reports speed");
    Check(motion.Velocity(new object(), new Vector3(1, 0, 0), run, 1.5f) == run, "another target");
});
Test("bullets: a close miss counts, one stopped by a wall doesn't reach the bot behind it", () =>
{
    var head = new Vector3(1.5f, 0, 40);
    Vector3 At(float z) => new(0, 0, z);
    Check(!BulletFlyBy.TryGetMiss(At(0), At(27), head, false, out _), "judged while still coming");
    Check(BulletFlyBy.TryGetMiss(At(27), At(54), head, false, out float miss) && Math.Abs(miss - 1.5f) < .001f, "between two frames");
    Check(BulletFlyBy.TryGetMiss(At(27), At(39), head, true, out miss) && miss < 1.81f, "last stretch of a hit");
    var behindWall = new Vector3(0, 0, 53);
    Vector3 end = BulletFlyBy.EndOfStretch(true, true, At(41), At(54));
    Check(BulletFlyBy.TryGetMiss(At(27), end, behindWall, true, out miss) && miss > 10, "passed through the wall");
    Check(BulletFlyBy.EndOfStretch(false, false, At(0), At(54)) == At(54), "flying");
});
Test("an aim knock that ran out doesn't halve the next hit", () =>
{
    var hits = new AimHitEffectClass(new BotComponent());
    var damage = new DamageInfo { Damage = 50, HitPoint = new Vector3(1, 0, 0) };
    Time.time = 1;
    hits.GetHit(damage);
    float first = hits.ApplyEffect(Vector3.forward).x;
    Time.time = 100;
    hits.GetHit(damage);
    Near(hits.ApplyEffect(Vector3.forward).x, first, "second hit");
});
Test("long range sidestep: stands most of the time, never jitters, never holds fire for long", () =>
{
    var random = new System.Random(7);
    float Roll() => (float)random.NextDouble();
    foreach (float distance in new[] { 60f, 130f })
    {
        double moving = 0, total = 0;
        int steps = 0, turns = 0, quick = 0;
        for (int bot = 0; bot < 200; bot++)
        {
            var step = new LongRangeSidestep();
            step.Start(0f, 2f, distance, Roll());
            float arrive = 0f, lastTurn = -10f;
            int last = 0;
            for (float now = 0f; now < 60f; now += 1f / 60f)
            {
                total++;
                if (step.Moving) { moving++; step.Finish(now, now < arrive, 2f, distance, Roll()); continue; }
                if (!step.Due(now, false) || step.Skip(now, 2f, distance, Roll(), Roll())) continue;
                int side = step.Side(Roll());
                float length = LongRangeSidestep.Length(distance, Roll());
                Check(length is >= 1.5f and <= 4f, $"step of {length} m");
                step.Moved(now, side);
                arrive = now + length / 1.7f;
                steps++;
                if (last != 0 && side != last) { turns++; if (now - lastTurn < 1f) quick++; lastTurn = now; }
                last = side;
            }
        }
        double share = moving / total;
        Check(share is >= .2 and <= .5, $"{distance} m: moving {share:P0}");
        Check(quick == 0 && turns < steps * .5, $"{distance} m: {turns} turns in {steps}, {quick} quick");
    }
    var wait = new LongRangeSidestep();
    wait.Start(0f, 2f, 60f, 0f);
    Check(!wait.Due(1f, true) && wait.Due(3f, true), "burst first, but not for ever");
    wait.Moved(10f, 1);
    Check(!wait.Finish(12f, true, 2f, 60f, 0f) && wait.Finish(13.1f, true, 2f, 60f, 0f), "stuck in a step");
    Near(LongRangeSidestep.HoldFire(4f, 0f), LongRangeSidestep.HOLD_FIRE_MAX, "hold fire");
});

Console.WriteLine($"combat rules: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

namespace UnityEngine
{
    public record struct Vector3(float x, float y, float z)
    {
        public static Vector3 zero => default;
        public static Vector3 forward => new(0, 0, 1);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public Vector3 normalized => magnitude > 1e-5f ? this * (1 / magnitude) : zero;
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
    }
    public static class Time { public static float time; }
    public static class Random { public static float Range(float a, float b) => (a + b) / 2; }
    public static class Mathf
    {
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Clamp(float v, float a, float b) => Math.Clamp(v, a, b);
        public static float Clamp01(float v) => Math.Clamp(v, 0, 1);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a, float b, float v) => Clamp01((v - a) / (b - a));
    }
}
namespace EFT
{
    public struct DamageInfo { public float Damage; public Vector3 HitPoint; }
    public static class EFTMath { public static int RandomSing() => 1; }
}
namespace EFT.Ballistics { }
namespace SAIN.Helpers { public static class Vector { public static Vector3 Rotate(Vector3 v, float x, float y, float z) => v; } }
namespace SAIN.Preset.Shared.GlobalSettings
{
    public class GlobalSettingsClass
    {
        public static GlobalSettingsClass Instance = new();
        public Categories.Aim Aiming = new();
    }
}
namespace SAIN.Preset.Shared.GlobalSettings.Categories
{
    public class Aim { public HitEffectSettings HitEffects = new(); }
    public class HitEffectSettings
    {
        public float DAMAGE_BASE_MIN_ANGLE, DAMAGE_BASE_MAX_ANGLE, DAMAGE_RECEIVED_BASELINE = 50;
        public float DAMAGE_MIN_MOD = .5f, DAMAGE_MAX_MOD = 2, DAMAGE_MANUAL_MODIFIER = 1;
        public float HIT_POINT_DIRECTION_BASE_DISTANCE = 1;
        public bool USE_HIT_POINT_DIRECTION = true;
    }
}
namespace SAIN.Components
{
    public class BotComponent
    {
        public Body Transform = new();
        public Owner BotOwner = new();
    }
    public class Body { public Vector3 BodyPosition, LookDirection; }
    public class Owner { public OwnerSettings Settings = new(); }
    public class OwnerSettings { public FileSettings FileSettings = new(); }
    public class FileSettings { public AimingFile Aiming = new(); }
    public class AimingFile { public float BASE_HIT_AFFECTION_DELAY_SEC = 1; }
}
namespace SAIN.SAINComponent.Classes
{
    public class BotBase(BotComponent bot)
    {
        protected BotComponent Bot => bot;
        protected Owner BotOwner => bot.BotOwner;
    }
}
