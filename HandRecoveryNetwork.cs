using System;
using System.Collections.Generic;
using System.Globalization;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Fika.Core.Main.Players;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets.FirearmController;
using Fika.Core.Networking.Packets.Player.Common;
using HarmonyLib;

namespace SRLab.HandRecovery;

internal static class HandRecoveryNetwork
{
    private const uint CallbackMarker = 0x80000000u;
    private const string AckTokenPrefix = "SRLAB_HR_ACK";
    private const string HostNetIdFieldName = "_netId";

    private static readonly object Sync = new();
    private static readonly Dictionary<uint, HandRecoveryResult> Responses = [];
    private static readonly Dictionary<int, HashSet<InventoryOperationHandler>> HostOperations = [];
    private static uint _nextRequestId = CallbackMarker;

    internal static uint SendRequest(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer)
        {
            return 0;
        }

        var requestId = ++_nextRequestId;
        var packet = new ProceedRequestPacket
        {
            NetId = fikaPlayer.NetId,
            CallbackId = requestId,
            ProceedType = EProceedType.EmptyHands
        };

        try
        {
            fikaPlayer.PacketSender.NetworkManager.SendData(
                ref packet,
                DeliveryMethod.ReliableOrdered,
                broadcast: true);
            HandRecoveryPlugin.Log.LogInfo(
                $"[HandRecovery] Host resync requested id={requestId} netId={fikaPlayer.NetId}.");
            return requestId;
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Could not send host hand-recovery request: " + exception.Message);
            return 0;
        }
    }

    internal static bool TryConsumeResponse(uint requestId, out HandRecoveryResult response)
    {
        response = null;
        lock (Sync)
        {
            if (!Responses.TryGetValue(requestId, out response))
            {
                return false;
            }

            Responses.Remove(requestId);
            return true;
        }
    }

    internal static void DiscardResponse(uint requestId)
    {
        lock (Sync)
        {
            Responses.Remove(requestId);
        }
    }

    internal static bool IsRecoveryCallback(uint callbackId)
    {
        return callbackId >= CallbackMarker;
    }

    internal static void OnClientResponse(ProceedResponsePacket packet)
    {
        var result = ParseResponse(packet);
        lock (Sync)
        {
            Responses[packet.CallbackId] = result;
        }
    }

    internal static void OnServerRequest(ProceedRequestPacket packet, NetPeer peer)
    {
        var server = Singleton<FikaServer>.Instance;
        var response = new ProceedResponsePacket
        {
            CallbackId = packet.CallbackId
        };

        if (server?.CoopHandler?.Players == null
            || !server.CoopHandler.Players.TryGetValue(packet.NetId, out var player)
            || player is not FikaPlayer fikaPlayer
            || fikaPlayer.NetId != packet.NetId)
        {
            response.Error = BuildAckToken(
                HandRecoveryResult.StatusRejected,
                0,
                "Player/NetId validation failed.");
            server?.SendDataToPeer(ref response, DeliveryMethod.ReliableOrdered, peer);
            return;
        }

        var detached = DetachHostOperations(packet.NetId);
        var clearedEvents = ClearHostInventoryEvents(fikaPlayer);
        response.Error = BuildAckToken(
            HandRecoveryResult.StatusOk,
            detached,
            string.Empty);
        server.SendDataToPeer(ref response, DeliveryMethod.ReliableOrdered, peer);
        HandRecoveryPlugin.Log.LogWarning(
            $"[HandRecovery] Host cleared {clearedEvents} active inventory event(s) "
            + $"and detached {detached} tracked operation(s) for netId={packet.NetId}.");
    }

    internal static void TrackHostOperation(InventoryOperationHandler handler)
    {
        var netId = Traverse.Create(handler).Field<int>(HostNetIdFieldName).Value;
        if (netId == 0)
        {
            return;
        }

        lock (Sync)
        {
            if (!HostOperations.TryGetValue(netId, out var handlers))
            {
                handlers = [];
                HostOperations[netId] = handlers;
            }

            handlers.Add(handler);
        }
    }

    internal static void UntrackHostOperation(InventoryOperationHandler handler)
    {
        var netId = Traverse.Create(handler).Field<int>(HostNetIdFieldName).Value;
        if (netId == 0)
        {
            return;
        }

        lock (Sync)
        {
            if (HostOperations.TryGetValue(netId, out var handlers))
            {
                handlers.Remove(handler);
                if (handlers.Count == 0)
                {
                    HostOperations.Remove(netId);
                }
            }
        }
    }

    private static HandRecoveryResult ParseResponse(ProceedResponsePacket packet)
    {
        if (string.IsNullOrWhiteSpace(packet.Error))
        {
            return new HandRecoveryResult
            {
                Status = HandRecoveryResult.StatusRejected,
                Error = "Host plugin was not detected in the response."
            };
        }

        var parts = packet.Error.Split(['|'], 4);
        if (parts.Length != 4
            || !string.Equals(parts[0], AckTokenPrefix, StringComparison.Ordinal)
            || !byte.TryParse(
                parts[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var status)
            || !int.TryParse(
                parts[2],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var detached))
        {
            return new HandRecoveryResult
            {
                Status = HandRecoveryResult.StatusRejected,
                Error = packet.Error
            };
        }

        return new HandRecoveryResult
        {
            Status = status,
            DetachedOperations = detached,
            Error = parts[3]
        };
    }

    private static string BuildAckToken(byte status, int detached, string error)
    {
        return $"{AckTokenPrefix}|{status}|{detached}|{error ?? string.Empty}";
    }

    private static int DetachHostOperations(int netId)
    {
        lock (Sync)
        {
            if (!HostOperations.TryGetValue(netId, out var set) || set.Count == 0)
            {
                return 0;
            }

            var count = set.Count;
            HostOperations.Remove(netId);
            return count;
        }
    }

    private static int ClearHostInventoryEvents(FikaPlayer player)
    {
        var inventory = player.InventoryController;
        if (inventory == null)
        {
            return 0;
        }

        var count = inventory.ActiveEvents.Count;
        if (count == 0)
        {
            return 0;
        }

        var events = new ItemEventArgs[count];
        inventory.ActiveEvents.CopyTo(events, 0);

        var cleared = 0;
        foreach (var activeEvent in events)
        {
            try
            {
                inventory.RemoveActiveEvent(activeEvent);
                cleared++;
            }
            catch (Exception exception)
            {
                HandRecoveryPlugin.Log.LogWarning(
                    "Could not clear a host inventory event during recovery: "
                    + exception.Message);
            }
        }

        try
        {
            inventory.StopProcesses();
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Host StopProcesses failed during recovery: " + exception.Message);
        }

        return cleared;
    }
}
