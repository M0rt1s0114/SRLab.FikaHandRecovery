using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace SRLab.HandRecovery;

[BepInPlugin(Guid, "SRLab.HandRecovery", Version)]
[BepInDependency("com.fika.core")]
public sealed class HandRecoveryPlugin : BasePlugin
{
    public const string Guid = "com.srlab.handRecovery";
    public const string Version = "2.0.0";
    private const string HandsAreNotBusyGuid = "com.lacyway.hanb";

    internal static ManualLogSource PluginLog;
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<KeyboardShortcut> RecoveryKey;
    internal static ConfigEntry<float> CallbackWaitSeconds;
    internal static ConfigEntry<bool> HostResyncEnabled;
    internal static ConfigEntry<float> HostResyncSeconds;
    internal static ConfigEntry<float> VerificationSeconds;
    internal static ConfigEntry<float> CooldownSeconds;
    internal static ConfigEntry<bool> LogDiagnostics;

    public override void Load()
    {
        PluginLog = Log;

        // IL2CPP must know about HandRecoveryComponent before AddComponent can instantiate it.
        Il2CppInjection.RegisterAll(typeof(HandRecoveryPlugin).Assembly, PluginLog);
        Enabled = Config.Bind("Recovery", "Enabled", true, "Enable the in-raid hand recovery key.");
        RecoveryKey = Config.Bind(
            "Recovery",
            "Key",
            new KeyboardShortcut(KeyCode.End),
            "Key that performs one controlled hand recovery.");
        CallbackWaitSeconds = BindSeconds(
            "CallbackWaitSeconds",
            1.5f,
            0f,
            30f,
            "Maximum wait for an in-flight Fika callback before clearing stale local state.");
        HostResyncEnabled = Config.Bind(
            "Recovery",
            "HostResyncEnabled",
            true,
            "Send a host resync request. Disable when the host does not run this plugin.");
        HostResyncSeconds = BindSeconds(
            "HostResyncSeconds",
            2.5f,
            0.5f,
            30f,
            "Maximum wait for the Fika host to acknowledge host-side cleanup.");
        VerificationSeconds = BindSeconds(
            "VerificationSeconds",
            2f,
            0.5f,
            30f,
            "Maximum wait for the restored hands controller to become active.");
        CooldownSeconds = BindSeconds(
            "CooldownSeconds",
            3f,
            1f,
            60f,
            "Minimum time between recovery attempts.");
        LogDiagnostics = Config.Bind(
            "Diagnostics",
            "LogState",
            true,
            "Log local controller, process, inventory-event, and Fika callback state.");

        HandRecoveryNetwork.BeginSession();
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetworkManagerCreated);
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnNetworkManagerDestroyed);
        FikaPlayer.OnPlayerSpawned += HandRecoveryAttachHook.OnPlayerSpawned;

        var plugins = IL2CPPChainloader.Instance.Plugins;
        if (plugins.ContainsKey(HandsAreNotBusyGuid))
        {
            PluginLog.LogWarning(
                "HandsAreNotBusy is also loaded and listens on End. "
                + "Disable or remove HandsAreNotBusy to avoid conflicting recovery handlers.");
        }

        PluginLog.LogInfo(
            $"Loaded. Fika present={plugins.ContainsKey("com.fika.core")}; "
                + "using Fika 3 custom recovery packets on both client and host.");
    }

    public override bool Unload()
    {
        FikaPlayer.OnPlayerSpawned -= HandRecoveryAttachHook.OnPlayerSpawned;
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetworkManagerCreated);
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnNetworkManagerDestroyed);
        HandRecoveryNetwork.EndSession();
        return true;
    }

    private ConfigEntry<float> BindSeconds(
        string key,
        float defaultValue,
        float min,
        float max,
        string description)
    {
        return Config.Bind(
            "Recovery",
            key,
            defaultValue,
            new ConfigDescription(description, new AcceptableValueRange<float>(min, max)));
    }

    private static void OnNetworkManagerDestroyed(FikaNetworkManagerDestroyedEvent e)
    {
        HandRecoveryNetwork.EndSession();
    }

    private static void OnNetworkManagerCreated(FikaNetworkManagerCreatedEvent e)
    {
        var manager = e.Manager;
        HandRecoveryNetwork.BeginSession();
        if (manager == null)
        {
            PluginLog.LogWarning("Fika network manager creation event carried no manager.");
            return;
        }

        try
        {
            if (FikaBackendUtils.IsServer)
            {
                manager.RegisterPacket<HandRecoveryRequestPacket, NetPeer>(HandRecoveryNetwork.OnServerRequest);
                manager.RegisterPacket<HandRecoveryResponsePacket>(HandRecoveryNetwork.OnUnexpectedResponse);
            }
            else
            {
                manager.RegisterPacket<HandRecoveryRequestPacket>(HandRecoveryNetwork.OnUnexpectedRequest);
                manager.RegisterPacket<HandRecoveryResponsePacket>(HandRecoveryNetwork.OnClientResponse);
            }

            PluginLog.LogInfo(
                $"Registered Fika 3 hand-recovery packets ({manager.GetType().Name}, "
                + $"{(FikaBackendUtils.IsServer ? "host" : "client")}).");
        }
        catch (Exception exception)
        {
            PluginLog.LogError("Could not register Fika 3 hand-recovery packets: " + exception);
        }
    }
}
