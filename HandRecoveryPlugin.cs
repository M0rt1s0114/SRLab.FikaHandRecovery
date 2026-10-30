using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace SRLab.HandRecovery;

[BepInPlugin(Guid, "SRLab.HandRecovery", Version)]
[BepInDependency("com.fika.core")]
public sealed class HandRecoveryPlugin : BaseUnityPlugin
{
    public const string Guid = "com.srlab.handRecovery";
    public const string Version = "1.0.1";
    private const string HandsAreNotBusyGuid = "com.lacyway.hanb";

    internal static ManualLogSource Log;
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<KeyboardShortcut> RecoveryKey;
    internal static ConfigEntry<float> CallbackWaitSeconds;
    internal static ConfigEntry<bool> HostResyncEnabled;
    internal static ConfigEntry<float> HostResyncSeconds;
    internal static ConfigEntry<float> VerificationSeconds;
    internal static ConfigEntry<float> CooldownSeconds;
    internal static ConfigEntry<bool> LogDiagnostics;

    private void Awake()
    {
        Log = Logger;
        Enabled = Config.Bind(
            "Recovery",
            "Enabled",
            true,
            "Enable the in-raid hand recovery key.");
        RecoveryKey = Config.Bind(
            "Recovery",
            "Key",
            new KeyboardShortcut(KeyCode.End),
            "Key that performs one controlled hand recovery.");
        CallbackWaitSeconds = Config.Bind(
            "Recovery",
            "CallbackWaitSeconds",
            1.5f,
            "How long to wait for an in-flight Fika callback before clearing stale local state.");
        HostResyncEnabled = Config.Bind(
            "Recovery",
            "HostResyncEnabled",
            true,
            "Send the custom host resync request. Disable only when joining a host that does not have this plugin.");
        HostResyncSeconds = Config.Bind(
            "Recovery",
            "HostResyncSeconds",
            2.5f,
            "How long to wait for the Fika host to acknowledge and clear stale operations.");
        VerificationSeconds = Config.Bind(
            "Recovery",
            "VerificationSeconds",
            2f,
            "How long to wait for the restored hands controller to become active.");
        CooldownSeconds = Config.Bind(
            "Recovery",
            "CooldownSeconds",
            3f,
            "Minimum time between recovery attempts.");
        LogDiagnostics = Config.Bind(
            "Diagnostics",
            "LogState",
            true,
            "Log local hand, process, inventory-event, and Fika callback state.");

        new HandRecoveryPatch().Enable();
        new FikaProceedRequestRecoveryPatch().Enable();
        new FikaProceedResponseRecoveryPatch().Enable();
        new HostInventoryOperationTrackPatch().Enable();
        new HostInventoryOperationResultPatch().Enable();

        if (Chainloader.PluginInfos.ContainsKey(HandsAreNotBusyGuid))
        {
            Log.LogWarning(
                "HandsAreNotBusy is also loaded and listens on End. "
                + "Disable or remove HandsAreNotBusy to avoid conflicting recovery handlers.");
        }

        Log.LogInfo(
            $"Loaded. Fika present={Chainloader.PluginInfos.ContainsKey("com.fika.core")}; "
                + "host packet support is registered on both Fika clients and hosts.");
    }
}
