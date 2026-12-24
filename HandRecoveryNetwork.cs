using System;
using System.Collections.Generic;
using System.Threading;
using EFT;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;

namespace SRLab.HandRecovery;

internal static class HandRecoveryNetwork
{
    private const long HostRequestIntervalMs = 1000;

    private static readonly Lock Sync = new();
    private static readonly Dictionary<int, HandRecoveryResult> Responses = [];
    private static readonly HashSet<int> PendingRequests = [];
    private static readonly Dictionary<int, long> HostLastRequestAt = [];
    private static int _nextRequestId;

    internal static void BeginSession() => ResetSession();

    internal static void EndSession() => ResetSession();

    private static void ResetSession()
    {
        lock (Sync)
        {
            Responses.Clear();
            PendingRequests.Clear();
            HostLastRequestAt.Clear();
        }
    }

    internal static int SendRequest(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer || !FikaBackendUtils.IsClient)
        {
            return 0;
        }

        var manager = FikaGlobals.NetworkManager;
        if (manager == null)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not send host hand-recovery request: Fika network manager is unavailable.");
            return 0;
        }

        var requestId = Interlocked.Increment(ref _nextRequestId);
        lock (Sync)
        {
            PendingRequests.Add(requestId);
        }

        var packet = new HandRecoveryRequestPacket
        {
            RequestId = requestId,
            NetId = fikaPlayer.NetId
        };

        try
        {
            manager.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: false);
            HandRecoveryPlugin.PluginLog.LogInfo(
                $"[HandRecovery] Host resync requested id={requestId} netId={fikaPlayer.NetId}.");
            return requestId;
        }
        catch (Exception exception)
        {
            DiscardResponse(requestId);
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not send host hand-recovery request: " + exception.Message);
            return 0;
        }
    }

    internal static bool TryConsumeResponse(int requestId, out HandRecoveryResult response)
    {
        response = null;
        lock (Sync)
        {
            if (!Responses.TryGetValue(requestId, out response))
            {
                return false;
            }

            Responses.Remove(requestId);
            PendingRequests.Remove(requestId);
            return true;
        }
    }

    internal static void DiscardResponse(int requestId)
    {
        lock (Sync)
        {
            Responses.Remove(requestId);
            PendingRequests.Remove(requestId);
        }
    }

    internal static void OnClientResponse(HandRecoveryResponsePacket packet)
    {
        HandRecoveryResult result;
        lock (Sync)
        {
            if (!PendingRequests.Remove(packet.RequestId))
            {
                result = null;
            }
            else
            {
                result = new HandRecoveryResult
                {
                    Status = packet.Status,
                    Error = packet.Error ?? string.Empty
                };
                Responses[packet.RequestId] = result;
            }
        }

        if (result == null)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                $"[HandRecovery] Ignored unexpected or already completed response id={packet.RequestId}.");
        }
    }

    internal static void OnUnexpectedResponse(HandRecoveryResponsePacket packet)
    {
        HandRecoveryPlugin.PluginLog.LogWarning(
            $"[HandRecovery] Host ignored an unexpected recovery response id={packet.RequestId}.");
    }

    internal static void OnUnexpectedRequest(HandRecoveryRequestPacket packet)
    {
        HandRecoveryPlugin.PluginLog.LogWarning(
            $"[HandRecovery] Client ignored an unexpected recovery request id={packet.RequestId}.");
    }

    internal static void OnServerRequest(HandRecoveryRequestPacket packet, NetPeer peer)
    {
        var manager = FikaGlobals.NetworkManager;
        var response = new HandRecoveryResponsePacket
        {
            RequestId = packet.RequestId,
            Status = HandRecoveryStatus.Rejected
        };

        if (manager?.CoopHandler?.Players == null
            || !manager.CoopHandler.Players.TryGetValue(packet.NetId, out var player)
            || player is not FikaPlayer fikaPlayer
            || fikaPlayer.NetId != packet.NetId
            || peer?.Player == null
            || peer.Player.NetId != fikaPlayer.NetId)
        {
            response.Error = "Sender identity validation failed.";
            SendResponse(manager, ref response, peer);
            return;
        }

        if (!TryBeginHostRequest(packet.NetId))
        {
            response.Error = "Recovery requests are rate limited.";
            SendResponse(manager, ref response, peer);
            return;
        }

        var clearedEvents = InventoryCleanup.ClearAndStopProcesses(
            fikaPlayer.InventoryController,
            "Host recovery");
        response.Status = HandRecoveryStatus.Ok;
        response.Error = string.Empty;
        SendResponse(manager, ref response, peer);
        HandRecoveryPlugin.PluginLog.LogWarning(
            $"[HandRecovery] Host cleared {clearedEvents} active inventory event(s) "
            + $"for netId={packet.NetId}.");
    }

    private static bool TryBeginHostRequest(int netId)
    {
        var now = Environment.TickCount64;
        lock (Sync)
        {
            if (HostLastRequestAt.TryGetValue(netId, out var last)
                && now - last < HostRequestIntervalMs)
            {
                return false;
            }

            HostLastRequestAt[netId] = now;
            return true;
        }
    }

    private static void SendResponse(
        IFikaNetworkManager manager,
        ref HandRecoveryResponsePacket response,
        NetPeer peer)
    {
        if (manager == null || peer == null)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                $"[HandRecovery] Could not reply to recovery request id={response.RequestId}: network peer is unavailable.");
            return;
        }

        try
        {
            manager.SendDataToPeer(ref response, DeliveryMethod.ReliableOrdered, peer);
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not send host hand-recovery response: " + exception.Message);
        }
    }
}
