using System;
using System.Collections;
using EFT;
using EFT.InventoryLogic;
using Fika.Core.Main.Utils;
using UnityEngine;
using static EFT.Player;

namespace SRLab.HandRecovery;

/// <summary>
/// Runs one recovery attempt as an ordered, best-effort sequence. The owning component only
/// handles input and locking; the finally block guarantees that lock is released even if Unity
/// stops the coroutine or an Fika/EFT call throws unexpectedly.
/// </summary>
internal static class HandRecoveryCoordinator
{
    private const float PostRecoverySettleSeconds = 0.2f;

    internal static IEnumerator Run(LocalPlayer player, Action release)
    {
        var completed = false;
        try
        {
            var inventory = player.InventoryController;
            if (inventory == null)
            {
                HandRecoveryPlugin.PluginLog.LogError("Recovery aborted: InventoryController is null.");
                completed = true;
                yield break;
            }

            var originalHands = player.HandsController;
            var lastItem = player.LastEquippedWeaponOrKnifeItem;
            var activeEvents = inventory.ActiveEvents?.Count ?? 0;
            var fikaBefore = FikaRecoveryBridge.Capture(player);

            if (HandRecoveryPlugin.LogDiagnostics.Value)
            {
                HandRecoveryPlugin.PluginLog.LogWarning(
                    "[HandRecovery] start "
                    + $"hands={originalHands?.GetType().Name ?? "null"} "
                    + $"item={lastItem?.TemplateId.ToString() ?? "null"} "
                    + $"process={player.ProcessStatus} activeEvents={activeEvents} {fikaBefore}");
            }

            if (fikaBefore.IsFikaClient && fikaBefore.Waiting)
            {
                var deadline = Time.unscaledTime + Mathf.Max(0f, HandRecoveryPlugin.CallbackWaitSeconds.Value);
                while (Time.unscaledTime < deadline && FikaRecoveryBridge.Capture(player).Waiting)
                {
                    yield return null;
                }
            }

            FikaRecoveryBridge.ClearClientQueues(player);
            InventoryCleanup.ClearAndStopProcesses(inventory, "Local recovery");

            player.FastForwardCurrentOperations();
            player.ProcessStatus = EProcessStatus.None;
            player.SetInventoryOpened(false);

            CleanupOldController(player, originalHands);
            yield return null;

            try
            {
                var emptyHands = EmptyHandsController.CreateController<EmptyHandsController>(player);
                player.SpawnController(emptyHands);
            }
            catch (Exception exception)
            {
                HandRecoveryPlugin.PluginLog.LogError(
                    "Failed to spawn the recovery empty-hands controller: " + exception);
            }

            FikaRecoveryBridge.SendEmptyHandsPacket(player);
            if (HandRecoveryPlugin.HostResyncEnabled.Value && FikaRecoveryBridge.IsClient(player))
            {
                var requestId = FikaRecoveryBridge.SendHostResyncRequest(player);
                if (requestId != 0)
                {
                    var hostDeadline = Time.unscaledTime
                        + Mathf.Max(0.5f, HandRecoveryPlugin.HostResyncSeconds.Value);
                    HandRecoveryResult hostResponse = null;
                    while (Time.unscaledTime < hostDeadline
                           && !FikaRecoveryBridge.TryConsumeHostResync(requestId, out hostResponse))
                    {
                        yield return null;
                    }

                    if (hostResponse == null)
                    {
                        HandRecoveryPlugin.PluginLog.LogWarning(
                            $"[HandRecovery] Host resync id={requestId} timed out; continuing with local recovery.");
                        FikaRecoveryBridge.DiscardHostResync(requestId);
                    }
                    else if (hostResponse.Status == HandRecoveryStatus.Ok)
                    {
                        HandRecoveryPlugin.PluginLog.LogWarning(
                            $"[HandRecovery] Host resync id={requestId} acknowledged.");
                    }
                    else
                    {
                        HandRecoveryPlugin.PluginLog.LogWarning(
                            $"[HandRecovery] Host rejected resync id={requestId}: {hostResponse.Error}");
                    }
                }
            }

            FikaRecoveryBridge.SendInventoryResync(player);
            yield return new WaitForSecondsRealtime(PostRecoverySettleSeconds);

            player.ProcessStatus = EProcessStatus.None;
            RestoreLastItem(player, lastItem);

            var verifyUntil = Time.unscaledTime
                + Mathf.Max(0.5f, HandRecoveryPlugin.VerificationSeconds.Value);
            while (Time.unscaledTime < verifyUntil
                   && (player.HandsController == null
                       || player.HandsController is EmptyHandsController))
            {
                yield return null;
            }

            var restoredHands = player.HandsController;
            var restoredItem = restoredHands?.Item;
            var success = restoredHands != null && restoredHands is not EmptyHandsController;

            if (success)
            {
                EnsureFirearmAnimationData(player);
                Notify("Hand recovery completed.");
                HandRecoveryPlugin.PluginLog.LogWarning(
                    "[HandRecovery] success "
                    + $"hands={restoredHands.GetType().Name} "
                    + $"item={restoredItem?.TemplateId.ToString() ?? "null"} "
                    + $"process={player.ProcessStatus} {FikaRecoveryBridge.Capture(player)}");
            }
            else
            {
                Notify("Hand recovery failed. Check the BepInEx log.");
                HandRecoveryPlugin.PluginLog.LogError(
                    "[HandRecovery] failed to restore a usable controller. "
                    + $"hands={restoredHands?.GetType().Name ?? "null"} "
                    + $"item={restoredItem?.TemplateId.ToString() ?? "null"} "
                    + $"process={player.ProcessStatus} {FikaRecoveryBridge.Capture(player)}");
            }

            completed = true;
        }
        finally
        {
            if (!completed)
            {
                HandRecoveryPlugin.PluginLog.LogWarning(
                    "[HandRecovery] attempt ended before completion; releasing the recovery lock.");
            }

            release?.Invoke();
        }
    }

    private static void CleanupOldController(LocalPlayer player, AbstractHandsController handsController)
    {
        if (handsController == null)
        {
            return;
        }

        try
        {
            if (handsController is FirearmController firearmController)
            {
                player.MovementContext.OnStateChanged -= firearmController.StateChangedHandler;
                player.Physical.OnSprintStateChangedEvent -= firearmController.SprintStateChangedEvent;
                firearmController.RemoveBallisticCalculator();
            }

            handsController.Destroy();
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Old hands-controller cleanup failed: " + exception.Message);
        }
        finally
        {
            Destroy(handsController);
        }
    }

    private static void RestoreLastItem(LocalPlayer player, Item lastItem)
    {
        try
        {
            if (lastItem != null && player.IsItemCanBeEquipped(lastItem))
            {
                player.TrySetLastEquippedWeapon(equipFirstAvaliableOnFail: true);
                return;
            }

            player.SetFirstAvailableItem(_ => { });
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not restore the last equipped item: " + exception.Message);
        }
    }

    private static void EnsureFirearmAnimationData(LocalPlayer player)
    {
        try
        {
            if (player.HandsController is FirearmController firearmController
                && firearmController.Weapon != null)
            {
                player.ProceduralWeaponAnimation._firearmAnimationData = firearmController;
            }
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.PluginLog.LogWarning(
                "Could not refresh procedural firearm animation data: " + exception.Message);
        }
    }

    private static void Notify(string message)
    {
        try
        {
            FikaGlobals.DisplayMessage(message);
        }
        catch (Exception exception)
        {
            if (HandRecoveryPlugin.LogDiagnostics.Value)
            {
                HandRecoveryPlugin.PluginLog.LogDebug(
                    "[HandRecovery] Could not display notification: " + exception.Message);
            }
        }
    }

    private static void Destroy(UnityEngine.Object value)
    {
        UnityEngine.Object.Destroy(value);
    }
}
