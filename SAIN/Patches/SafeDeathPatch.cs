using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using SAIN.SAINComponent.Classes.Tactics;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Generic;

/// <summary>
/// zzap fork: "corpses walking around" (user report, 3rd time 2026-09-29). Player.OnDead fires OnPlayerDead /
/// OnPlayerDeadStatic / OnPlayerDeadOrUnspawn / OnIPlayerDeadOrUnspawn first and only AFTER that turns off the animators and
/// the character controller and builds the ragdoll corpse. A multicast delegate stops at the first subscriber that throws,
/// and the exception leaves OnDead - so one faulty death handler anywhere (any mod) left the body standing with its
/// controller still on, sliding around. This calls every subscriber on its own (one throwing no longer stops the others
/// or OnDead) and logs which one threw as [DeadBug].
/// </summary>
#if SPT5
// SPT 5.0 (IL2CPP): OnDead is native code, its delegate calls can't be rewritten (no transpilers). Off there; DeathRescuePatch
// and UnprocessedDeathRescue still catch a death that never finished.
[IgnoreAutoPatch]
#endif
public class SafeDeathEventsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.OnDead));
    }

#if !SPT5
    [PatchTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var ins in instructions)
        {
            if (ins.opcode == System.Reflection.Emit.OpCodes.Callvirt && ins.operand is MethodInfo mi && mi.Name == "Invoke"
                && typeof(Delegate).IsAssignableFrom(mi.DeclaringType))
            {
                var ps = mi.GetParameters();
                MethodInfo safe = null;
                if (ps.Length == 1)
                {
                    safe = AccessTools.Method(typeof(SafeDeathEventsPatch), nameof(Safe1)).MakeGenericMethod(mi.DeclaringType, ps[0].ParameterType);
                }
                else if (ps.Length == 4)
                {
                    safe = AccessTools.Method(typeof(SafeDeathEventsPatch), nameof(Safe4))
                        .MakeGenericMethod(mi.DeclaringType, ps[0].ParameterType, ps[1].ParameterType, ps[2].ParameterType, ps[3].ParameterType);
                }
                if (safe != null)
                {
                    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, safe).MoveLabelsFrom(ins).MoveBlocksFrom(ins);
                    continue;
                }
            }
            yield return ins;
        }
    }
#endif

    public static void Safe1<TD, T1>(TD handlers, T1 a)
        where TD : Delegate
    {
        foreach (Delegate h in handlers.GetInvocationList())
        {
            try
            {
                h.DynamicInvoke(a);
            }
            catch (Exception ex)
            {
                Report(h, ex);
            }
        }
    }

    public static void Safe4<TD, T1, T2, T3, T4>(TD handlers, T1 a, T2 b, T3 c, T4 d)
        where TD : Delegate
    {
        foreach (Delegate h in handlers.GetInvocationList())
        {
            try
            {
                h.DynamicInvoke(a, b, c, d);
            }
            catch (Exception ex)
            {
                Report(h, ex);
            }
        }
    }

    private static readonly HashSet<string> _warned = new();

    internal static void Report(Delegate h, Exception ex)
    {
        Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
        string who = h?.Method == null ? "?" : $"{h.Method.DeclaringType?.FullName}.{h.Method.Name}";
        TacticDiagnostics.Count("deadBug.handlerThrew");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[DeadBug] death handler {who} threw {inner.GetType().Name}: {inner.Message} - skipped, OnDead continues");
        if (_warned.Add(who))
        {
            Logger.LogWarning($"[SAIN zzap] death handler {who} threw (skipped so the body still ragdolls): {inner}");
        }
    }
}

/// <summary>
/// zzap fork: "standing corpses" again in the 10th sim (2026-09-30, Bot52 / Bot55): health hit 0 but there was no [Death]
/// line, no ragdoll, and the bot's brain kept switching layers for 60s (BotOwner.OnDied never ran either) until ORBIT
/// pushed the body around. Player.OnDead and BotOwner.OnDied are both subscribers of the health controller's DiedEvent,
/// fired from ActiveHealthController.Kill - one subscriber before them throwing (EFT can swallow that into its own log)
/// skips the rest. Same cure as inside OnDead: every subscriber is called on its own, a thrower is logged as [DeadBug].
/// </summary>
#if SPT5
// SPT 5.0 (IL2CPP): same as SafeDeathEventsPatch - no transpilers on native code, off there.
[IgnoreAutoPatch]
#endif
public class SafeDiedEventPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EFT.HealthSystem.ActiveHealthController), nameof(EFT.HealthSystem.ActiveHealthController.Kill));
    }

#if !SPT5
    [PatchTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return SafeDeathEventsPatch.Transpiler(instructions);
    }
#endif
}

/// <summary>
/// zzap fork: the actual cause of the "standing corpses" found in the 13th sim (2026-10-01, Bot50, full stack in LogOutput):
/// LocalPlayer.OnDead first calls BotPlayerCulling.DisableCullingOnDead() and only THEN base.OnDead (ragdoll, controller off,
/// OnPlayerDead...). DisableCullingOnDead -> Disable -> SetMode -> OfflinePlayerCulling.ApplyVisibleState - Harmony-patched by
/// another mod (DMD frame) - threw a NullReferenceException, so base.OnDead never ran. Turning culling off for a corpse is
/// cosmetic; a failure there must not cost the whole death. Swallow it here (logged once per call site) so OnDead goes on.
/// </summary>
#if !SPT5
public class SafeCullingOnDeadPatch : ModulePatch
{
    private static bool _warned;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BasePlayerCulling), nameof(BasePlayerCulling.DisableCullingOnDead));
    }

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception)
    {
        if (__exception == null)
        {
            return null;
        }
        TacticDiagnostics.Count("deadBug.cullingOnDeadThrew");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
            $"[DeadBug] {SAIN.SimLab.SimLogListener.HandledTag} disabling culling on death threw {__exception.GetType().Name} (another mod's culling patch) - ignored, death handling continues");
        if (!_warned)
        {
            _warned = true;
            Logger.LogWarning($"[SAIN zzap] {SAIN.SimLab.SimLogListener.HandledTag} BasePlayerCulling.DisableCullingOnDead threw during a death (ignored so the body still ragdolls): {__exception}");
        }
        return null;
    }
}
#endif

/// <summary>
/// zzap fork: last line for a death EFT never processed (whatever the reason): a player whose health says dead but who has
/// no corpse after 1.5s gets Player.OnDead (ragdoll, controller off) and, for a bot, BotOwner.OnDied (brain off, bot
/// removed from its zone/group) run here. Checked every second over the alive-players list (an unprocessed death stays
/// in it) and whenever a dead player gets move input. Logs [DeadBug] ... death never processed.
/// </summary>
internal static class UnprocessedDeathRescue
{
    private static readonly Dictionary<int, float> _deadSince = new();
    private static readonly HashSet<int> _rescued = new();
    private static readonly List<Player> _scan = new();
    private static float _nextScan;

    public static void Tick()
    {
        float time = UnityEngine.Time.time;
        if (time < _nextScan)
        {
            return;
        }
        _nextScan = time + 1f;
        var world = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
        if (world?.AllAlivePlayersList == null)
        {
            return;
        }
        _scan.Clear();
        _scan.AddRange(world.AllAlivePlayersList);
        foreach (Player player in _scan)
        {
            Check(player);
        }
        _scan.Clear();
    }

    private static readonly HashSet<int> _aliveCorpseBooked = new();

    internal static void Check(Player player)
    {
        if (player == null || player.HealthController == null)
        {
            return;
        }
        // zzap (2026-12-26): a player waiting for a revive in Fika reads as "not alive, no corpse" on the host - forcing OnDead on
        // him would kill a teammate who can still get up. Human deaths are Fika's to process; only bots are rescued there.
        if (ModDetection.ProjectFikaLoaded && !player.IsAI)
        {
            return;
        }
        if (player.HealthController.IsAlive)
        {
            CheckAliveWithCorpse(player);
            return;
        }
        // A switched-off body (ORBIT 2.x Ghost Mode puts far bots to sleep that way) can't build a ragdoll until it is
        // switched back on - ORBIT wakes a ghost before killing it, so don't force a death through on a sleeping body.
        if (player.gameObject == null || !player.gameObject.activeInHierarchy)
        {
            return;
        }
        int id = player.GetInstanceID();
        if (_rescued.Contains(id) || DeathRescuePatch.CorpseRef(player) != null)
        {
            return;
        }
        float time = UnityEngine.Time.time;
        if (!_deadSince.TryGetValue(id, out float since))
        {
            _deadSince[id] = time;
            return;
        }
        // Let EFT's own death handling finish first (it runs in the same frame as the killing hit).
        if (time - since < 1.5f)
        {
            return;
        }
        _rescued.Add(id);
        BotOwner bot = player.AIData?.BotOwner;
        TacticDiagnostics.Count("deadBug.unprocessedDeathRescued");
        string line = $"[DeadBug] {player.name} dead {time - since:0.0}s with no corpse - EFT's death handling never ran (a DiedEvent handler failed?) -> running it now"
            + (bot != null ? $" (bot brain still on: {!bot.IsDead})" : "");
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(line);
        Logger.LogWarning($"[SAIN zzap] {line}");
        try
        {
            player.OnDead(EDamageType.Undefined);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[SAIN zzap] forced OnDead for {player.name} threw: {ex.Message}");
        }
        try
        {
            if (bot != null && !bot.IsDead)
            {
                bot.OnDied(EDamageType.Undefined);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[SAIN zzap] forced BotOwner.OnDied for {player.name} threw: {ex.Message}");
        }
    }

    /// <summary>
    /// zzap (user 2026-10-12, sim 001904: "living bots can be searched like corpses"). Nothing in that run's logs showed it, so
    /// this only records it: a player EFT still counts as alive (in the alive list, health alive) that already has a corpse
    /// (the thing the search/loot prompt belongs to). Once per player: deadBug.aliveWithCorpse + a [DeadBug] line with what
    /// the body is doing - no fix is attempted until a real case shows which side (health or corpse) is wrong.
    /// </summary>
    private static void CheckAliveWithCorpse(Player player)
    {
        if (DeathRescuePatch.CorpseRef(player) == null)
        {
            return;
        }
        int id = player.GetInstanceID();
        if (!_aliveCorpseBooked.Add(id))
        {
            return;
        }
        TacticDiagnostics.Count("deadBug.aliveWithCorpse");
        BotOwner bot = player.AIData?.BotOwner;
        string line = $"[DeadBug] {player.name} ({player.Profile?.Nickname}, {player.Profile?.Info?.Settings?.Role}) is ALIVE but already has a corpse (lootable while alive)"
            + $" | hp {player.HealthController.GetBodyPartHealth(EBodyPart.Common).Current:0} | bot {(bot == null ? "-" : $"state={bot.BotState} isDead={bot.IsDead} layer={bot.Brain?.ActiveLayerName()}")}"
            + $" | active={player.gameObject.activeInHierarchy} pos={player.Position}";
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(line);
        Logger.LogWarning($"[SAIN zzap] {line}");
    }

    public static void Clear()
    {
        _aliveCorpseBooked.Clear();
        _deadSince.Clear();
        _rescued.Clear();
        _scan.Clear();
        _nextScan = 0f;
    }
}

/// <summary>
/// zzap fork: second line for the same bug - if OnDead still throws somewhere else (a step we don't wrap) and the corpse was
/// never built, finish the parts that stop a "walking corpse": animators and character controller off, ragdoll corpse,
/// death coroutine. Logs [DeadBug] with the exception.
/// </summary>
public class DeathRescuePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.OnDead));
    }

    [PatchFinalizer]
    public static Exception Finalizer(Player __instance, Exception __exception)
    {
        if (__exception == null || __instance == null)
        {
            return __exception;
        }
        TacticDiagnostics.Count("deadBug.onDeadThrew");
        bool hadCorpse = CorpseRef(__instance) != null;
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat(
            $"[DeadBug] {__instance.name} OnDead threw {__exception.GetType().Name}: {__exception.Message} | corpse built: {hadCorpse}"
                + (hadCorpse ? "" : " -> rescuing (animators/controller off, ragdoll)")
        );
        Logger.LogWarning($"[SAIN zzap] {__instance.name} OnDead threw: {__exception}");
        if (hadCorpse)
        {
            return null;
        }
        Try(() => __instance.EnabledAnimators = 0);
        Try(() => DisableAnimator(__instance, "BodyAnimatorCommon"));
        Try(() => DisableAnimator(__instance, "ArmsAnimatorCommon"));
        Try(() => __instance._characterController.isEnabled = false);
#if SPT5
        Try(() => __instance.Corpse = __instance.CreateCorpse());
#else
        Try(() => CorpseRef(__instance) = __instance.CreateCorpse());
#endif
        Try(() => __instance.ApplyCorpseImpulse());
#if SPT5
        // EFT 1.3.5: OnDeadCoroutine(needDropItem); 4.1's always dropped the item in hands
        Try(() => __instance.StartCoroutine(__instance.OnDeadCoroutine(true)));
#else
        Try(() => __instance.StartCoroutine(__instance.OnDeadCoroutine()));
#endif
        TacticDiagnostics.Count(CorpseRef(__instance) != null ? "deadBug.rescued" : "deadBug.rescueFailed");
        return null;
    }

#if SPT5
    internal static readonly Func<Player, Corpse> CorpseRef = player => player.Corpse;
#else
    internal static readonly AccessTools.FieldRef<Player, Corpse> CorpseRef = AccessTools.FieldRefAccess<Player, Corpse>("Corpse");
#endif

    // The animator type lives in AnimationSystem.Types, which SAIN doesn't reference - set "enabled" by reflection.
    private static void DisableAnimator(Player player, string property)
    {
        object animator = AccessTools.Property(typeof(Player), property)?.GetValue(player);
        animator?.GetType().GetProperty("enabled")?.SetValue(animator, false);
    }

    private static void Try(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[SAIN zzap] death rescue step failed: {ex.Message}");
        }
    }
}

/// <summary>
/// zzap fork: "a dead body walking sideways and jumping for a while" (9th sim screenshots, ragdoll was built - the 3s body
/// check said all 104 deaths were fine). Something kept feeding move/jump input to a dead player. Nothing should: a dead
/// player's Move/TryJump/TryVaulting are dropped here, and the first attempt per body logs who sent it as [DeadBug].
/// </summary>
internal static class DeadInputGuard
{
    private static readonly HashSet<int> _logged = new();

    internal static bool IsDead(Player player)
    {
        return player != null && player.HealthController != null && !player.HealthController.IsAlive;
    }

    internal static void Blocked(Player player, string what)
    {
        if (TacticDiagnostics.CountOn) TacticDiagnostics.Count($"deadBug.inputBlocked.{what}");
        UnprocessedDeathRescue.Check(player);
        if (player == null || !_logged.Add(player.GetInstanceID()))
        {
            return;
        }
        string caller = "?";
        try
        {
            var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
            var names = new List<string>();
            if (frames != null)
            {
                foreach (var f in frames)
                {
                    var m = f.GetMethod();
                    var t = m?.DeclaringType;
                    if (m == null || t == null || m.Name.StartsWith("DMD<") || t.Name.Contains("Patch") || t == typeof(DeadInputGuard))
                    {
                        continue;
                    }
                    names.Add($"{t.Name}.{m.Name}");
                    if (names.Count >= 4)
                    {
                        break;
                    }
                }
            }
            caller = names.Count > 0 ? string.Join(" <- ", names) : "?";
        }
        catch
        {
        }
        if (TacticDiagnostics.LogOn) TacticDiagnostics.LogCloseCombat($"[DeadBug] {player.name} is dead but got {what} input - dropped | from {caller}");
    }
}

public class DeadMovePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.Move), new[] { typeof(UnityEngine.Vector2) });
    }

    [PatchPrefix]
    public static bool PatchPrefix(Player __instance, UnityEngine.Vector2 direction)
    {
        if (direction.sqrMagnitude < 0.0001f || !DeadInputGuard.IsDead(__instance))
        {
            return true;
        }
        DeadInputGuard.Blocked(__instance, "move");
        return false;
    }
}

public class DeadJumpPatch : ModulePatch
{
#if SPT5
    internal static readonly Func<MovementContext, Player> PlayerRef = context => context._player;
#else
    internal static readonly AccessTools.FieldRef<MovementContext, Player> PlayerRef = AccessTools.FieldRefAccess<MovementContext, Player>("_player");
#endif

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MovementContext), nameof(MovementContext.TryJump));
    }

    [PatchPrefix]
    public static bool PatchPrefix(MovementContext __instance)
    {
        Player player = PlayerRef(__instance);
        if (!DeadInputGuard.IsDead(player))
        {
            return true;
        }
        DeadInputGuard.Blocked(player, "jump");
        return false;
    }
}

public class DeadVaultPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MovementContext), nameof(MovementContext.TryVaulting));
    }

    [PatchPrefix]
    public static bool PatchPrefix(MovementContext __instance, ref bool __result)
    {
        Player player = DeadJumpPatch.PlayerRef(__instance);
        if (!DeadInputGuard.IsDead(player))
        {
            return true;
        }
        DeadInputGuard.Blocked(player, "vault");
        __result = false;
        return false;
    }
}

/// <summary>
/// zzap fork (sim 2026-10-10: "NullReferenceException in MuzzleSmoke.OnRenderObject" 401 / 709 / 1275 times on Factory /
/// Customs / Shoreline, first at t=459s / 1005s / 164s - long before any sim corpse was removed): EFT's muzzle smoke draws itself
/// every rendered frame while it has smoke points; once one of them throws it keeps throwing every frame (log spam, frame
/// cost). The throwing component is switched off and cleared (the next shot starts its smoke again), and the first one is
/// described once in the log - whose weapon, alive or not, material / camera present - to find the cause.
/// </summary>
public class SafeMuzzleSmokePatch : ModulePatch
{
    private static int _described;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(MuzzleSmoke), nameof(MuzzleSmoke.OnRenderObject));
    }

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, MuzzleSmoke __instance)
    {
        if (__exception == null)
        {
            return null;
        }
        TacticDiagnostics.Count("deadBug.muzzleSmokeThrew");
        try
        {
            if (_described < 3)
            {
                _described++;
                Player owner = __instance != null ? __instance.GetComponentInParent<Player>() : null;
                string who = owner == null ? "no player above it (dropped/loose weapon?)"
                    : $"{owner.Profile?.Nickname} ({owner.Profile?.Info?.Settings?.Role}) alive={owner.HealthController?.IsAlive} ai={owner.IsAI}";
                Logger.LogWarning(
                    $"[SAIN zzap] MuzzleSmoke.OnRenderObject threw {__exception.GetType().Name} - smoke switched off. On: {(__instance != null ? __instance.gameObject.name : "destroyed")}, "
                        + $"{who}, material {(__instance != null && __instance.Material != null ? "ok" : "MISSING")}, main camera {(EFT.CameraControl.CameraManager.Instance.Camera != null ? "ok" : "MISSING")}");
            }
            if (__instance != null)
            {
                __instance.Clear(); // empties the points and disables it
            }
        }
        catch
        {
        }
        return null;
    }
}

/// <summary>
/// zzap fork (sim 2026-10-10 Labs: 13x "NullReferenceException in Player.UpdateSourcePriority" from PlaySoundBank, first at
/// t=1723s): the prone sound (an animation event) uses the player's step sound source, which EFT takes from its audio source
/// pool when the player is created - with many bots in a long raid the pool can run dry and the player gets none (null).
/// Skip that one sound for such a player instead of throwing on every prone step.
/// </summary>
public class SafeProneSoundPatch : ModulePatch
{
#if SPT5
    private static readonly Func<Player, BetterSource> _stepSource = player => player.NestedStepSoundSource;
#else
    private static readonly AccessTools.FieldRef<Player, BetterSource> _stepSource = AccessTools.FieldRefAccess<Player, BetterSource>("NestedStepSoundSource");
#endif

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player), nameof(Player.PlaySoundBank));
    }

    // 10/12 sim Factory: still 8x the same NRE with deadBug.proneSoundNoSource = 0 - the source was there; the other thing
    // UpdateSourcePriority uses is the priority calculator, made on the LAST line of InitAudioController (null if that init
    // stopped early for this player). Skip on that too, and if it still throws, swallow it for the prone sound only and say
    // once what was missing (deadBug.proneSoundThrew + a [SAIN zzap] warning line).
#if SPT5
    private static readonly Func<Player, object> _priority = player => player._priorityCalculator;
#else
    private static readonly AccessTools.FieldRef<Player, object> _priority = AccessTools.FieldRefAccess<Player, object>("_priorityCalculator");
#endif
    private static int _described;

    [PatchPrefix]
    public static bool Prefix(Player __instance, string soundBank)
    {
        if (soundBank != "Prone" || __instance == null)
        {
            return true;
        }
#if SPT5
        // Labs: the range check in front of the sound reads the player's body to tell first person from third. No body yet
        // (or no longer), no one to hear it from.
        if (__instance._playerBody == null)
        {
            TacticDiagnostics.Count("deadBug.proneSoundNoBody");
            return false;
        }
#endif
        if (_stepSource(__instance) == null)
        {
            TacticDiagnostics.Count("deadBug.proneSoundNoSource");
            return false;
        }
        if (_priority(__instance) == null)
        {
            TacticDiagnostics.Count("deadBug.proneSoundNoPriority");
            return false;
        }
        return true;
    }

    // The game is native code on IL2CPP: its null references arrive wrapped as Il2CppException with the original name in the
    // text, so a plain type check never matched and every one of these went to the log.
    internal static bool IsNullReference(Exception e)
    {
#if SPT5
        return e is NullReferenceException
            || (e is Il2CppInterop.Runtime.Il2CppException && e.Message != null && e.Message.Contains("System.NullReferenceException"));
#else
        return e is NullReferenceException;
#endif
    }

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, Player __instance, string soundBank)
    {
        if (__exception == null)
        {
            return null;
        }
        if (soundBank != "Prone" || !IsNullReference(__exception))
        {
            return __exception;
        }
        TacticDiagnostics.Count("deadBug.proneSoundThrew");
        try
        {
            if (_described < 3)
            {
                _described++;
                Logger.LogWarning($"[SAIN zzap] prone sound threw NRE - skipped. {__instance?.Profile?.Nickname} ({__instance?.Profile?.Info?.Settings?.Role}) "
                    + $"alive={__instance?.HealthController?.IsAlive} ai={__instance?.IsAI}; at: {__exception.StackTrace?.Split('\n')[0]?.Trim()}");
            }
        }
        catch
        {
        }
        return null;
    }
}

/// <summary>
/// zzap fork (user 2026-10-20 screenshot: "this one is dead - why is it still healing? fix the thing circled in the air"):
/// a body that died with meds (or food) in its hands left the med kit hanging in the air where its hands had been. EFT's
/// Player.OnDeadCoroutine runs DropItemDead on whatever the hands hold: rigidbody, then CorpseRagdoll.AttachWeapon, which
/// reads the GUN's bone links (TransformLinks weapon_R_IK_marker) - a meds model has none, so the attach fails and the model
/// stays put. A med kit isn't a dropped gun: it is still in the inventory (the corpse's loot has it). Clear the hands the way
/// EFT does when that item is taken off a body (Player.ReleaseHand: hands controller destroyed, hand pose back) - nothing
/// switched off or destroyed by hand (P7, as CorpseCleanup.ReleaseGunInHands).
/// </summary>
public class DeadMedsInHandsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
#if SPT5
        // DropItemDead only jumps on to this one.
        return AccessTools.Method(typeof(Player), nameof(Player.DropItemDeadInternal));
#else
        return AccessTools.Method(typeof(Player), nameof(Player.DropItemDead));
#endif
    }

    [PatchPrefix]
    public static bool Prefix(Player __instance)
    {
        if (__instance == null || !Il2.Is<IMedsController>(__instance.HandsController))
        {
            return true;
        }
        try
        {
            __instance.ReleaseHand();
            TacticDiagnostics.Count("deadBug.medsInHandsReleased");
        }
        catch (Exception ex)
        {
            TacticDiagnostics.Count("deadBug.medsInHandsReleaseFailed");
            Logger.LogWarning($"[SAIN zzap] clearing the meds in a dead player's hands failed: {ex.Message}");
        }
        return false;
    }
}

#if SPT5
/// <summary>
/// zzap fork (2026-12-27): the other half of DeadMedsInHandsPatch. A bot that has just finished healing already asked for its
/// gun; if it dies while the meds are being put away, that swap still ends about a second later and reads the hands that were
/// cleared above (Player.DestroyController on nothing: 6 of 6 such deaths, none with the clearing off). There is nothing left
/// to put away and a dead body takes no gun, so the late call only ends the meds operation.
/// </summary>
public class LateMedsHidePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Player.MedsController.MedsInHandsOperation), nameof(Player.MedsController.MedsInHandsOperation.HideWeapon));
    }

    [PatchPrefix]
    public static void Prefix(Player.MedsController.MedsInHandsOperation __instance, ref Il2CppSystem.Action onHiddenCallback)
    {
        Player player = __instance?._controller?._player;
        if (player == null || player._handsController != null || player.HealthController?.IsAlive != false)
        {
            return;
        }
        onHiddenCallback = null;
        // "meds used" would tell the bot to take its previous weapon - its weapon manager is gone by now
        __instance._onUsedCallback = null;
        TacticDiagnostics.Count("deadBug.lateMedsHide");
    }
}
#endif

/// <summary>
/// zzap fork (sim 2026-10-10 Factory: 14x "NullReferenceException in BotWeaponManager.UpdateHandsController" from
/// BotWeaponSelector.OnWeaponTaken, first at t=1135s): a weapon draw that finishes after the bot's weapon manager was
/// disposed (killed mid-swap - Dispose sets Melee to null) still runs EFT's "weapon taken" callback, which uses it.
/// Nothing is left to update on a disposed bot: end the swap quietly.
/// </summary>
public class SafeWeaponTakenPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotWeaponSelector), nameof(BotWeaponSelector.OnWeaponTaken));
    }

    [PatchPrefix]
    public static bool Prefix(BotWeaponSelector __instance)
    {
        var wm = __instance?._owner?.WeaponManager;
        if (wm == null || wm._disposed || wm.Melee == null)
        {
            if (__instance != null)
            {
                __instance.IsChanging = false;
            }
            TacticDiagnostics.Count("deadBug.weaponTakenAfterDispose");
            return false;
        }
        return true;
    }
}
