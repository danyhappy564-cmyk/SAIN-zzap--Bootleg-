global using EFTMath = MyExtensions;
using BepInEx;
using BepInEx.Configuration;
using SAIN.Components.BotController;
using SAIN.Editor;
using SAIN.Helpers;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.Server;
using SAIN.Preset.Shared;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SPT.Reflection.Patching;
using UnityEngine;
using static SAIN.AssemblyInfoClass;
#if SPT5
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
#endif

namespace SAIN;

[BepInPlugin(SAINGUID, SAINName, SAINVersionInfo.SAINVersion)]
[BepInDependency(BigBrainGUID, BigBrainVersion)]
//[BepInDependency(SPTGUID, SPTVersion)]
[BepInProcess(EscapeFromTarkov)]
[BepInIncompatibility("com.dvize.BushNoESP")]
[BepInIncompatibility("com.dvize.NoGrenadeESP")]
#if SPT5
public class SAINPlugin : BasePlugin
#else
public class SAINPlugin : BaseUnityPlugin
#endif
{
#if SPT5
    /// <summary>SPT 5.0 (IL2CPP): the plugin is not a MonoBehaviour any more - SAINPluginRunner forwards Unity's
    /// Update/Start/LateUpdate/OnGUI/OnDestroy to this instance.</summary>
    public static SAINPlugin Instance { get; private set; }

    public override void Load()
    {
        Instance = this;
        // Added before Awake like 4.1, where the plugin's own Update ran even when the startup was aborted.
        AddComponent<SAINPluginRunner>();
        Awake();
    }
#endif

    private PatchManager _patchManager;

    public static DebugSettings DebugSettings
    {
        get { return LoadedPreset.GlobalSettings.General.Debug; }
    }

    public static bool DebugMode
    {
        get { return DebugSettings.Logs.GlobalDebugMode; }
    }

    public static bool ProfilingMode
    {
        get { return DebugSettings.Logs.GlobalProfilingToggle; }
    }

    public static bool DrawDebugGizmos
    {
        get { return DebugSettings.Gizmos.DrawDebugGizmos; }
    }

    public static PresetEditorDefaults EditorDefaults
    {
        get { return PresetHandler.EditorDefaults; }
    }

    public static ECombatDecision ForceSoloDecision = ECombatDecision.None;

    public static ESquadDecision ForceSquadDecision = ESquadDecision.None;

    public static ESelfActionType ForceSelfDecision = ESelfActionType.None;

    public void Awake()
    {
        LogBuildStamp();
        _patchManager = new(this, true);

        if (!PresetHandler.Init() || !EFTCoreSettings.Load())
        {
            Logger.LogError(
                "[SAIN] Startup aborted: could not load the presets and core overrides from the SAIN server mod, re-install SAIN correctly and restart."
            );

            return;
        }
        BotSpawnController.LoadExclusionList();
        BindConfigs();
#if SPT5
        // After the preset: some components read it in their static constructor.
        Spt5Types.Register();
#endif
        _patchManager.EnablePatches();
        BigBrainHandler.Init();
        // zzap SimLab: map rotation runner (idle unless the simulation preset is loaded)
#if SPT5
        AddComponent<SAIN.SimLab.SimLabRunner>();
#else
        gameObject.AddComponent<SAIN.SimLab.SimLabRunner>();
#endif
    }

    /// <summary>
    /// Writes the loaded SAIN DLL's file timestamp to the log, so a field log can be matched to the
    /// exact build that produced it (2026-09-24: a log was misjudged as coming from an older build
    /// because nothing in it identified which DLL was actually loaded).
    /// </summary>
    private void LogBuildStamp()
    {
        try
        {
            string dllPath = typeof(SAINPlugin).Assembly.Location;
            Logger.LogInfo(
                $"[SAIN] zzap {SAIN.Preset.Shared.SAINVersionInfo.ZzapRelease} (SAIN {SAIN.Preset.Shared.SAINVersionInfo.SAINVersion}) - "
                    + $"loaded DLL {System.IO.Path.GetFileName(dllPath)} built/modified at "
                    + $"{System.IO.File.GetLastWriteTime(dllPath):yyyy-MM-dd HH:mm:ss} (local time)"
            );
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[SAIN] Could not read DLL timestamp: {ex.Message}");
        }
    }

    private void BindConfigs()
    {
        string category = "SAIN Editor";
        OpenEditorButton = Config.Bind(category, "Open Editor", false, "Opens the Editor on press");
        OpenEditorConfigEntry = Config.Bind(
            category,
            "Open Editor Shortcut",
            new KeyboardShortcut(KeyCode.F6),
            "The keyboard shortcut that toggles editor"
        );
        // zzap (2026-10-14): mark the scene on screen in the raid journal (SimLabSceneMark)
        MarkSceneShortcut = Config.Bind(
            category,
            "Mark Scene Shortcut",
            new KeyboardShortcut(KeyCode.F8),
            "Writes the full state of the bots in front of the camera into the raid journal ([Mark] lines) and the sim summary - press it when something looks wrong, so the screenshot and the log line match"
        );
    }

    public static ConfigEntry<KeyboardShortcut> MarkSceneShortcut { get; private set; }

    public static ConfigEntry<bool> OpenEditorButton { get; private set; }

    public static ConfigEntry<KeyboardShortcut> OpenEditorConfigEntry { get; private set; }

    public static SAINPresetClass LoadedPreset
    {
        get { return PresetHandler.LoadedPreset; }
    }

    public void Update()
    {
        if (MarkSceneShortcut != null && MarkSceneShortcut.Value.IsDown())
        {
            SAIN.SimLab.SimLabSceneMark.Mark();
        }
        SAIN.SimLab.SimLabSceneMark.Tick();
        SAIN.SAINComponent.Classes.Mover.BotAdvancedMoves.Tick();
        PresetSyncWebSocket.Resync();

        ModDetection.ManualUpdate();
        SAINEditor.ManualUpdate();
        DebugGizmos.ManualUpdate();
    }

    public void Start()
    {
        SAINEditor.Init();
    }

    public void OnDestroy()
    {
        PresetSyncWebSocket.Instance?.Close();
    }

    public void LateUpdate()
    {
        SAINEditor.LateUpdate();
    }

    public void OnGUI()
    {
        SAINEditor.OnGUI();
    }
}
