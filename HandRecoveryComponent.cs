using System;
using Comfort.Common;
using EFT;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace SRLab.HandRecovery;

/// <summary>Owns only the local input, cooldown, and in-flight state for recovery attempts.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Style",
    "IDE0290:Use primary constructor",
    Justification = "IL2CPP injection requires an explicit public IntPtr constructor.")]
internal sealed class HandRecoveryComponent : MonoBehaviour
{
    private LocalPlayer _player;
    private bool _recovering;
    private float _nextAllowedTime;

    // IL2CPP requires a public IntPtr constructor on every MonoBehaviour subclass injected by a plugin.
    public HandRecoveryComponent(IntPtr pointer) : base(pointer)
    {
    }

    private void Awake()
    {
        _player = Singleton<GameWorld>.Instance?.MainPlayer as LocalPlayer;
        if (_player == null)
        {
            HandRecoveryPlugin.PluginLog.LogError("Recovery component could not find LocalPlayer.");
            Destroy(this);
        }
    }

    private void Update()
    {
        if (_player == null
            || _recovering
            || Time.unscaledTime < _nextAllowedTime
            || !HandRecoveryPlugin.Enabled.Value
            || !HandRecoveryPlugin.RecoveryKey.Value.IsDown())
        {
            return;
        }

        _recovering = true;
        _nextAllowedTime = Time.unscaledTime + Mathf.Max(1f, HandRecoveryPlugin.CooldownSeconds.Value);
        try
        {
            StartCoroutine(HandRecoveryCoordinator.Run(_player, ReleaseRecovery).ToIl2Cpp());
        }
        catch (Exception exception)
        {
            ReleaseRecovery();
            HandRecoveryPlugin.PluginLog.LogError("Could not start hand recovery: " + exception);
        }
    }

    private void ReleaseRecovery()
    {
        _recovering = false;
    }
}
