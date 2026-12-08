using System;
using UnityEngine;

namespace SAIN;

/// <summary>
/// SPT 5.0 (IL2CPP): BasePlugin is not a MonoBehaviour, so Unity never calls the plugin's Update/Start/LateUpdate/OnGUI/OnDestroy.
/// This injected component (BasePlugin.AddComponent registers it) forwards them to the plugin, keeping 4.1's call order.
/// </summary>
public sealed class SAINPluginRunner : MonoBehaviour
{
    public SAINPluginRunner(IntPtr pointer)
        : base(pointer) { }

    private void Start() => SAINPlugin.Instance?.Start();

    private void Update() => SAINPlugin.Instance?.Update();

    private void LateUpdate() => SAINPlugin.Instance?.LateUpdate();

    private void OnGUI() => SAINPlugin.Instance?.OnGUI();

    private void OnDestroy() => SAINPlugin.Instance?.OnDestroy();
}
