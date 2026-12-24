#if SPT5
using System;
using System.IO;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.Helpers;
using SPT.Reflection.Patching;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// zzap (2026-12-24): the blackout Labs (laboratory_dark) ship without any navmesh in SPT 5.0 - measured 2026-12-22, every bot stood
/// off the mesh for the whole raid. It is the same building as the normal Labs, so the Labs navmesh is loaded there, and only
/// there. Every other map keeps the navmesh of the game (or of whichever navmesh mod is installed).
/// Runs after the other mods' prefixes and only when nothing is loaded: a navmesh from the game or another mod always wins.
/// The bundle is the Labs one of DrakiaXYZ's Waypoints (MIT, see THIRD_PARTY_NOTICES.md).
/// </summary>
public class MissingNavMeshPatch : ModulePatch
{
    private const string MAP = "laboratory_dark";
    private const int LAST_HANDLE = 4096;

    private static NavMeshData _data;
    private static NavMeshDataInstance _instance;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(BotsController), nameof(BotsController.Init));
    }

    [PatchPrefix]
    [HarmonyPriority(Priority.Last)]
    public static void Prefix()
    {
        // An exception here would keep the game's own Init from running (IL2CPP), so nothing may leave this method.
        try
        {
            Release();
            string map = Singleton<EFT.GameWorld>.Instance?.LocationId;
            if (!string.Equals(map, MAP, StringComparison.OrdinalIgnoreCase) || AnyLoaded())
            {
                return;
            }
            Load();
        }
        catch (Exception ex)
        {
            Logger.LogError($"[SAIN navmesh] {MAP}: {ex}");
        }
    }

    /// <summary>Raid end: added navmesh data outlives the scene, so it would lie over the next map.</summary>
    public static void Release()
    {
        if (_data == null)
        {
            return;
        }
        if (NavMesh.IsValidNavMeshDataHandle(_instance.id))
        {
            NavMesh.RemoveNavMeshDataInternal(_instance.id);
        }
        _data.hideFlags &= ~HideFlags.DontUnloadUnusedAsset;
        _data = null;
        _instance = default;
    }

    private static bool AnyLoaded()
    {
        for (int handle = 1; handle <= LAST_HANDLE; handle++)
        {
            if (NavMesh.IsValidNavMeshDataHandle(handle))
            {
                return true;
            }
        }
        return false;
    }

    private static void Load()
    {
        string file = Path.Combine(Path.GetDirectoryName(typeof(MissingNavMeshPatch).Assembly.Location)!, "navmesh", "laboratory-navmesh.bundle");
        if (!File.Exists(file))
        {
            Logger.LogWarning($"[SAIN navmesh] {MAP} has no navmesh and {file} is missing: bots can not move on this map");
            return;
        }
        AssetBundle bundle = AssetBundle.LoadFromFile(file);
        if (bundle == null)
        {
            Logger.LogError($"[SAIN navmesh] could not open {file}");
            return;
        }
        var assets = bundle.LoadAllAssets(Il2CppInterop.Runtime.Il2CppType.Of<NavMeshData>());
        NavMeshData data = assets != null && assets.Length > 0 ? Il2.As<NavMeshData>(assets[0]) : null;
        bundle.Unload(false);
        if (data == null)
        {
            Logger.LogError($"[SAIN navmesh] no navmesh in {file}");
            return;
        }
        // Nothing in the scene refers to it: keep a memory clean in the middle of the raid from taking it.
        data.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        _data = data;
        _instance = NavMesh.AddNavMeshData(data, Vector3.zero, Quaternion.identity);
        Logger.LogInfo($"[SAIN navmesh] {MAP} has no navmesh of its own, loaded the Labs one (valid: {NavMesh.IsValidNavMeshDataHandle(_instance.id)})");
    }
}
#endif
