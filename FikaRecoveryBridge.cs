using System;
using System.Collections.Generic;
using EFT;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Player.Common;
using Fika.Core.Networking.Packets.Player.Common.SubPackets;
using HarmonyLib;

namespace SRLab.HandRecovery;

internal static class FikaRecoveryBridge
{
    private const string ProceedCallbacksFieldName = "_proceedCallbacks";
    private static bool _warnedMissingProceedCallbacks;
    private static bool _warnedWaitingStateUnavailable;

    internal sealed class QueueSnapshot(
        bool isFikaClient,
        bool waiting,
        int inventoryCallbacks,
        int proceedCallbacks,
        string inventoryIds,
        string proceedIds)
    {
        public bool IsFikaClient { get; } = isFikaClient;
        public bool Waiting { get; } = waiting;
        public int InventoryCallbacks { get; } = inventoryCallbacks;
        public int ProceedCallbacks { get; } = proceedCallbacks;
        public string InventoryIds { get; } = inventoryIds;
        public string ProceedIds { get; } = proceedIds;

        public override string ToString()
        {
            return $"client={IsFikaClient} waiting={Waiting} "
                + $"inventoryCallbacks={InventoryCallbacks}[{InventoryIds}] "
                + $"proceedCallbacks={ProceedCallbacks}[{ProceedIds}]";
        }
    }

    internal static QueueSnapshot Capture(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer || !FikaBackendUtils.IsClient)
        {
            return new QueueSnapshot(false, false, 0, 0, string.Empty, string.Empty);
        }

        var proceedCallbacks = GetProceedCallbacks(fikaPlayer);
        return new QueueSnapshot(
            true,
            SafeWaiting(fikaPlayer),
            fikaPlayer.OperationCallbacks.Count,
            proceedCallbacks?.Count ?? 0,
            JoinKeys(fikaPlayer.OperationCallbacks.Keys),
            proceedCallbacks == null ? string.Empty : JoinKeys(proceedCallbacks.Keys));
    }

    internal static void ClearClientQueues(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer || !FikaBackendUtils.IsClient)
        {
            return;
        }

        fikaPlayer.OperationCallbacks.Clear();
        GetProceedCallbacks(fikaPlayer)?.Clear();
        fikaPlayer.OperationStationaryCallbackId = 0;
    }

    internal static bool IsClient(LocalPlayer player)
    {
        return player is FikaPlayer && FikaBackendUtils.IsClient;
    }

    internal static int SendHostResyncRequest(LocalPlayer player)
    {
        if (player is not FikaPlayer || !FikaBackendUtils.IsClient)
        {
            return 0;
        }

        return HandRecoveryNetwork.SendRequest(player);
    }

    internal static bool TryConsumeHostResync(
        int requestId,
        out HandRecoveryResult response)
    {
        response = null;
        return requestId != 0 && HandRecoveryNetwork.TryConsumeResponse(requestId, out response);
    }

    internal static void DiscardHostResync(int requestId)
    {
        if (requestId != 0)
        {
            HandRecoveryNetwork.DiscardResponse(requestId);
        }
    }

    internal static void SendEmptyHandsPacket(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer || !FikaBackendUtils.IsClient)
        {
            return;
        }

        var manager = fikaPlayer.PacketSender?.NetworkManager ?? FikaGlobals.NetworkManager;
        if (manager == null)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not broadcast the empty-hands recovery state: Fika network manager is unavailable.");
            return;
        }

        try
        {
            // Built-in Fika 3 ProceedPacket. This is the same packet FikaPlayer's own EmptyHands
            // handler emits after an accepted proceed, so remote clients switch the observed player
            // to empty hands without a custom internal packet type.
#pragma warning disable SPT0103 // Empty-hand proceed packets intentionally leave unused fields at their defaults.
            var packet = new ProceedPacket(
                default,
                default,
                0f,
                0,
                EProceedType.EmptyHands,
                scheduled: false);
#pragma warning restore SPT0103
            manager.SendPlayerPacket(
                in packet,
                fikaPlayer.NetId,
                DeliveryMethod.ReliableOrdered,
                broadcast: true);
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not broadcast the empty-hands recovery state: " + exception.Message);
        }
    }

    internal static void SendInventoryResync(LocalPlayer player)
    {
        if (player is not FikaPlayer fikaPlayer || !FikaBackendUtils.IsClient)
        {
            return;
        }

        try
        {
            var manager = FikaGlobals.NetworkManager;
            if (manager == null)
            {
                return;
            }

            var packet = new ResyncInventoryIdPacket(fikaPlayer.NetId)
            {
                MongoId = fikaPlayer.InventoryController.CurrentId
            };
            manager.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: false);
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not request Fika inventory resync: " + exception.Message);
        }
    }

    private static System.Collections.IDictionary GetProceedCallbacks(FikaPlayer player)
    {
        try
        {
            var callbacks = Traverse.Create(player)
                .Field(ProceedCallbacksFieldName)
                .GetValue() as System.Collections.IDictionary;
            if (callbacks == null)
            {
                WarnMissingProceedCallbacks("field is unavailable or not a dictionary");
            }

            return callbacks;
        }
        catch (Exception exception)
        {
            WarnMissingProceedCallbacks(exception.Message);
            return null;
        }
    }

    private static void WarnMissingProceedCallbacks(string reason)
    {
        if (_warnedMissingProceedCallbacks)
        {
            return;
        }

        _warnedMissingProceedCallbacks = true;
        HandRecoveryPlugin.PluginLog.LogWarning(
            $"Fika {ProceedCallbacksFieldName} is unavailable ({reason}); "
            + "proceed-callback diagnostics and clearing are disabled. This plugin targets Fika 3.0.0.");
    }

    private static string JoinKeys(System.Collections.ICollection keys)
    {
        var ids = new List<uint>(keys.Count);
        foreach (var key in keys)
        {
            if (key is uint id)
            {
                ids.Add(id);
            }
        }

        ids.Sort();
        return string.Join(",", ids);
    }

    private static bool SafeWaiting(FikaPlayer player)
    {
        try
        {
            return player.WaitingForCallback;
        }
        catch (Exception exception)
        {
            if (!_warnedWaitingStateUnavailable)
            {
                _warnedWaitingStateUnavailable = true;
                HandRecoveryPlugin.PluginLog.LogWarning(
                    "Fika WaitingForCallback is unavailable: " + exception.Message);
            }

            return false;
        }
    }
}
