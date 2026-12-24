using System;
using Fika.Core.Main.Players;

namespace SRLab.HandRecovery;

/// <summary>
/// SPT 5.0 / Fika 3 uses IL2CPP, so patching the old Mono GameWorld.RegisterPlayer signature is
/// brittle. FikaPlayer keeps a public OnPlayerSpawned event; attach the input-driven recovery
/// component when the local human player (host or joined client) is announced there.
/// </summary>
internal static class HandRecoveryAttachHook
{
    internal static void OnPlayerSpawned(FikaPlayer player)
    {
        try
        {
            if (player == null || !player.IsYourPlayer)
            {
                return;
            }

            if (player.gameObject.GetComponent<HandRecoveryComponent>() != null)
            {
                return;
            }

            player.gameObject.AddComponent<HandRecoveryComponent>();
            HandRecoveryPlugin.PluginLog.LogInfo(
                $"Attached recovery component to local Fika player netId={player.NetId}.");
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogError(
                "Could not attach the recovery component: " + exception);
        }
    }
}
