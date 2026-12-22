using System;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using EFT;
using HarmonyLib;

namespace SAIN;

/// <summary>
/// zzap (2026-11-30): optional soft dependency on Sage's Advanced Movement (com.sage.advancedmovement, All Rights Reserved -
/// used as a soft dependency only, with the author's permission: nothing of it is copied, changed or shipped with SAIN).
/// The one place that decides what SAIN may do with it:
///  - <see cref="PlayerMoveDetect"/>: the mod is installed, so a player's slide/dive can be recognised by the name of the
///    movement state it puts the player in (AdvancedMovement.States.SlideState / DiveState) - no call into the mod.
///  - <see cref="BotMotionReady"/>: bots may slide/dive. The bot's body is posed with the mod's own installed body clips
///    through its BodyPlayer.Receive/ApplyRemote (the path its Fika add-on uses to show other players' slides); the bot's
///    movement itself is SAIN's code (BotAdvancedMoves). Off when the mod is missing, its body animation setting is off,
///    a member can't be found (other version), Fika is loaded (that add-on drives the same table), or a call failed once.
/// Without the mod nothing here is used and bots behave exactly as before. Logged once per raid as [AdvMove].
/// </summary>
public static class AdvancedMovementInterop
{
    public const string GUID = "com.sage.advancedmovement";
    private const string StateNamespace = "AdvancedMovement.States.";

    public enum EPlayerMove
    {
        None,
        Slide,
        Dive,
    }

    public static bool Checked { get; private set; }
    public static bool Installed { get; private set; }
    public static string Version { get; private set; } = "-";

    /// <summary>Why bot moves are off (empty when they are on).</summary>
    public static string BotBlockReason { get; private set; } = "";

    private static bool _bodyApi;
    private static bool _failed;
    private static MethodInfo _receive;
    private static MethodInfo _applyRemote;
    private static Type _opType;
    private static Type _opKindType;
    private static FieldInfo _opKind;
    private static FieldInfo _opClip;
    private static FieldInfo _opLoop;
    private static FieldInfo _opValue;
    private static ConfigEntryBase _bodyEnabled;
    private static readonly object[] _applyArgs = new object[1];
    private static readonly object[] _receiveArgs = new object[2];

    /// <summary>A player's slide/dive can be recognised.</summary>
    public static bool PlayerMoveDetect
    {
        get { Ensure(); return Installed; }
    }

    /// <summary>Bots may slide/dive with the mod's body clips.</summary>
    public static bool BotMotionReady
    {
        get
        {
            Ensure();
            return Installed && _bodyApi && !_failed && !ModDetection.ProjectFikaLoaded && BodyEnabled;
        }
    }

    private static bool BodyEnabled
    {
        get
        {
            try
            {
                return _bodyEnabled == null || _bodyEnabled.BoxedValue is not bool b || b;
            }
            catch
            {
                return true;
            }
        }
    }

    private static void Ensure()
    {
        if (!Checked)
        {
            Refresh();
        }
    }

    /// <summary>Once per raid (PlayerStyleRecorder raid start): find the mod again and clear a failure of the last raid.</summary>
    public static void Refresh()
    {
        Checked = true;
        Installed = false;
        _bodyApi = false;
        _failed = false;
        BotBlockReason = "";
        try
        {
            if (!Chainloader.PluginInfos.TryGetValue(GUID, out var info) || info == null)
            {
                BotBlockReason = "not installed";
                return;
            }
            Installed = true;
            Version = info.Metadata?.Version?.ToString() ?? "?";

            Type bodyPlayer = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Body.BodyPlayer");
            _opType = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Sync.BodyOp");
            _opKindType = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Sync.BodyOpType");
            _receive = bodyPlayer == null || _opType == null ? null : AccessTools.Method(bodyPlayer, "Receive", new[] { typeof(Player), _opType });
            _applyRemote = bodyPlayer == null ? null : AccessTools.Method(bodyPlayer, "ApplyRemote", new[] { typeof(Player) });
            _opKind = _opType == null ? null : AccessTools.Field(_opType, "Type");
            _opClip = _opType == null ? null : AccessTools.Field(_opType, "Clip");
            _opLoop = _opType == null ? null : AccessTools.Field(_opType, "Loop");
            _opValue = _opType == null ? null : AccessTools.Field(_opType, "Value");
            _bodyApi =
                _receive != null
                && _applyRemote != null
                && _opKindType != null
                && _opKindType.IsEnum
                && _opKind != null
                && _opClip != null
                && _opLoop != null
                && _opValue != null;

            Type settings = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Settings");
            _bodyEnabled = settings == null ? null : AccessTools.Field(settings, "BodyEnabled")?.GetValue(null) as ConfigEntryBase;

            if (!_bodyApi)
            {
                BotBlockReason = "body animation members not found (other version?)";
            }
            else if (ModDetection.ProjectFikaLoaded)
            {
                BotBlockReason = "Fika loaded";
            }
        }
        catch (Exception ex)
        {
            _bodyApi = false;
            BotBlockReason = "detection failed: " + ex.Message;
            Logger.LogWarning($"[AdvMove] detection failed: {ex.Message}");
        }
    }

    /// <summary>What a player is doing right now, read from the type name of its movement state.</summary>
    public static EPlayerMove PlayerMove(Player player)
    {
        if (!PlayerMoveDetect || player == null)
        {
            return EPlayerMove.None;
        }
        object state = player.MovementContext?.CurrentState;
        if (state == null)
        {
            return EPlayerMove.None;
        }
        string name = state.GetType().FullName;
        if (name == null || !name.StartsWith(StateNamespace, StringComparison.Ordinal))
        {
            return EPlayerMove.None;
        }
        return name.EndsWith("DiveState", StringComparison.Ordinal) ? EPlayerMove.Dive
            : name.EndsWith("SlideState", StringComparison.Ordinal) ? EPlayerMove.Slide
            : EPlayerMove.None;
    }

    // Body ops (BodyOpType order in the mod: Play, Then, Release, Stop).
    public static bool Play(Player bot, string clip, bool loop = false, float fadeIn = -1f) => Send(bot, 0, clip, loop, fadeIn);

    public static bool Then(Player bot, string clip, bool loop = false) => Send(bot, 1, clip, loop, 0f);

    public static bool Release(Player bot, float holdSeconds = 0f) => Send(bot, 2, "", false, holdSeconds);

    public static bool Stop(Player bot) => Send(bot, 3, "", false, 0f);

    private static bool Send(Player bot, byte kind, string clip, bool loop, float value)
    {
        if (!_bodyApi || _failed || bot == null)
        {
            return false;
        }
        try
        {
            object op = Activator.CreateInstance(_opType);
            _opKind.SetValue(op, Enum.ToObject(_opKindType, kind));
            _opClip.SetValue(op, clip ?? "");
            _opLoop.SetValue(op, loop);
            _opValue.SetValue(op, value);
            _receiveArgs[0] = bot;
            _receiveArgs[1] = op;
            _receive.Invoke(null, _receiveArgs);
            return true;
        }
        catch (Exception ex)
        {
            Fail("body op", ex);
            return false;
        }
        finally
        {
            _receiveArgs[0] = null;
            _receiveArgs[1] = null;
        }
    }

    /// <summary>Every frame while a bot's clip plays (Player.VisualPass prefix, bots only).</summary>
    public static void ApplyBody(Player bot)
    {
        if (!_bodyApi || _failed || bot == null)
        {
            return;
        }
        try
        {
            _applyArgs[0] = bot;
            _applyRemote.Invoke(null, _applyArgs);
        }
        catch (Exception ex)
        {
            Fail("apply", ex);
        }
        finally
        {
            _applyArgs[0] = null;
        }
    }

    private static System.Collections.IDictionary _remote;
    private static PropertyInfo _animatorActive;
    private static bool _remoteLooked;

    /// <summary>
    /// zzap 12-01 (journal only): is the mod's clip really running on this bot right now - its per-player animator table,
    /// read by reflection. Null when that can't be read (other version).
    /// </summary>
    public static bool? ClipActive(Player bot)
    {
        if (!_bodyApi || bot == null)
        {
            return null;
        }
        try
        {
            if (!_remoteLooked)
            {
                _remoteLooked = true;
                Type bodyPlayer = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Body.BodyPlayer");
                _remote = bodyPlayer == null ? null : AccessTools.Field(bodyPlayer, "Remote")?.GetValue(null) as System.Collections.IDictionary;
                Type animator = SAIN.Helpers.ModTypes.Find("AdvancedMovement.Body.BodyAnimator");
                _animatorActive = animator == null ? null : AccessTools.Property(animator, "Active");
            }
            if (_remote == null || _animatorActive == null)
            {
                return null;
            }
            object a = _remote.Contains(bot) ? _remote[bot] : null;
            return a != null && _animatorActive.GetValue(a) is bool b && b;
        }
        catch
        {
            return null;
        }
    }

    private static void Fail(string what, Exception ex)
    {
        _failed = true;
        BotBlockReason = $"{what} failed - bot moves off for this raid";
        Logger.LogError($"[AdvMove] {what} failed, bot slides/dives are off for the rest of the raid: {ex.GetBaseException().Message}");
    }

    public static string Describe()
    {
        Ensure();
        if (!Installed)
        {
            return "Advanced Movement not installed - bots behave as before";
        }
        return $"Advanced Movement v{Version} installed: player slide/dive detection on, bot moves {(BotMotionReady ? "available" : "OFF (" + (BotBlockReason.Length > 0 ? BotBlockReason : "body animation setting off") + ")")}";
    }
}
