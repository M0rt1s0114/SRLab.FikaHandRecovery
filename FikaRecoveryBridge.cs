using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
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
            string.Join(",", fikaPlayer.OperationCallbacks.Keys.OrderBy(id => id)),
            proceedCallbacks == null
                ? string.Empty
                : string.Join(",", proceedCallbacks.Keys.OrderBy(id => id)));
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

    internal static uint SendHostResyncRequest(LocalPlayer player)
    {
        if (player is not FikaPlayer || !FikaBackendUtils.IsClient)
        {
            return 0;
        }

        return HandRecoveryNetwork.SendRequest(player);
    }

    internal static bool TryConsumeHostResync(
        uint requestId,
        out HandRecoveryResult response)
    {
        response = null;
        return requestId != 0 && HandRecoveryNetwork.TryConsumeResponse(requestId, out response);
    }

    internal static void DiscardHostResync(uint requestId)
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

        try
        {
            fikaPlayer.CommonPacket.Type = ECommonSubPacketType.Proceed;
            fikaPlayer.CommonPacket.SubPacket = ProceedPacket.FromValue(
                default,
                default,
                0f,
                0,
                EProceedType.EmptyHands,
                scheduled: false);
            fikaPlayer.PacketSender.NetworkManager.SendNetReusable(
                ref fikaPlayer.CommonPacket,
                DeliveryMethod.ReliableOrdered,
                broadcast: true);
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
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
            if (!Singleton<IFikaNetworkManager>.Instantiated)
            {
                return;
            }

            var packet = new ResyncInventoryIdPacket(fikaPlayer.NetId)
            {
                MongoId = fikaPlayer.InventoryController.CurrentId
            };
            Singleton<IFikaNetworkManager>.Instance.SendData(
                ref packet,
                DeliveryMethod.ReliableOrdered,
                broadcast: true);
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Could not request Fika inventory resync: " + exception.Message);
        }
    }

    private static Dictionary<uint, Callback> GetProceedCallbacks(FikaPlayer player)
    {
        return Traverse.Create(player)
            .Field<Dictionary<uint, Callback>>(ProceedCallbacksFieldName)
            .Value;
    }

    private static bool SafeWaiting(FikaPlayer player)
    {
        try
        {
            return player.WaitingForCallback;
        }
        catch
        {
            return false;
        }
    }
}
