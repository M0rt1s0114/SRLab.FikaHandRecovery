using System;
using EFT.InventoryLogic;

namespace SRLab.HandRecovery;

/// <summary>
/// Shared local/host inventory cleanup. ActiveEvents is an IL2CPP list, so entries are removed
/// from the end and each removal is isolated to keep the rest of a recovery attempt running.
/// </summary>
internal static class InventoryCleanup
{
    internal static int ClearAndStopProcesses(InventoryController inventory, string context)
    {
        var cleared = RemoveActiveEvents(inventory, context);
        StopProcesses(inventory, context);
        return cleared;
    }

    private static int RemoveActiveEvents(InventoryController inventory, string context)
    {
        var activeEvents = inventory?.ActiveEvents;
        if (activeEvents == null || activeEvents.Count == 0)
        {
            return 0;
        }

        var cleared = 0;
        for (var i = activeEvents.Count - 1; i >= 0; i--)
        {
            try
            {
                inventory.RemoveActiveEvent(activeEvents[i]);
                cleared++;
            }
            catch (Exception exception)
            {
                HandRecoveryPlugin.PluginLog.LogWarning(
                    $"[{context}] Could not clear inventory event at index {i}: {exception.Message}");
            }
        }

        if (cleared > 0)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                $"[{context}] Cleared {cleared} active inventory event(s).");
        }

        return cleared;
    }

    private static void StopProcesses(InventoryController inventory, string context)
    {
        if (inventory == null)
        {
            return;
        }

        try
        {
            inventory.StopProcesses();
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                $"[{context}] StopProcesses failed: {exception.Message}");
        }
    }
}
