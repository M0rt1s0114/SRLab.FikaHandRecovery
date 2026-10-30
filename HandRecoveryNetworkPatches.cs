using System.Reflection;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets.FirearmController;
using SPT.Reflection.Patching;

namespace SRLab.HandRecovery;

internal sealed class FikaProceedRequestRecoveryPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return HarmonyLib.AccessTools.Method(
            typeof(FikaServer),
            "OnProceedRequestPacketReceived");
    }

    [PatchPrefix]
    private static bool Prefix(ProceedRequestPacket packet, NetPeer peer)
    {
        if (!HandRecoveryNetwork.IsRecoveryCallback(packet.CallbackId))
        {
            return true;
        }

        HandRecoveryNetwork.OnServerRequest(packet, peer);
        return false;
    }
}

internal sealed class FikaProceedResponseRecoveryPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return HarmonyLib.AccessTools.Method(
            typeof(FikaClient),
            "OnProceedResponsePacketReceived");
    }

    [PatchPrefix]
    private static bool Prefix(ProceedResponsePacket packet)
    {
        if (!HandRecoveryNetwork.IsRecoveryCallback(packet.CallbackId))
        {
            return true;
        }

        HandRecoveryNetwork.OnClientResponse(packet);
        return false;
    }
}

internal sealed class HostInventoryOperationTrackPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return HarmonyLib.AccessTools.Method(
            typeof(InventoryOperationHandler),
            nameof(InventoryOperationHandler.Set));
    }

    [PatchPostfix]
    private static void Postfix(InventoryOperationHandler __instance)
    {
        HandRecoveryNetwork.TrackHostOperation(__instance);
    }
}

internal sealed class HostInventoryOperationResultPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return HarmonyLib.AccessTools.Method(
            typeof(InventoryOperationHandler),
            nameof(InventoryOperationHandler.HandleResult));
    }

    [PatchPrefix]
    private static void Prefix(InventoryOperationHandler __instance)
    {
        HandRecoveryNetwork.UntrackHostOperation(__instance);
    }
}
