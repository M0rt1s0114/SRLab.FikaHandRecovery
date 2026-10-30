using System;
using System.Collections;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using static EFT.Player;

namespace SRLab.HandRecovery;

internal sealed class HandRecoveryComponent : MonoBehaviour
{
    private LocalPlayer _player;
    private bool _recovering;
    private float _nextAllowedTime;

    private void Awake()
    {
        _player = Singleton<GameWorld>.Instance?.MainPlayer as LocalPlayer;
        if (_player == null)
        {
            HandRecoveryPlugin.Log.LogError("Recovery component could not find LocalPlayer.");
            Destroy(this);
        }
    }

    private void Update()
    {
        if (_player == null
            || _recovering
            || Time.unscaledTime < _nextAllowedTime
            || !HandRecoveryPlugin.Enabled.Value
            || !HandRecoveryPlugin.RecoveryKey.Value.IsDown())
        {
            return;
        }

        StartCoroutine(RecoverRoutine());
    }

    private IEnumerator RecoverRoutine()
    {
        _recovering = true;
        _nextAllowedTime = Time.unscaledTime + Mathf.Max(1f, HandRecoveryPlugin.CooldownSeconds.Value);

        var inventory = _player.InventoryController;
        if (inventory == null)
        {
            HandRecoveryPlugin.Log.LogError("Recovery aborted: InventoryController is null.");
            _recovering = false;
            yield break;
        }

        var originalHands = _player.HandsController;
        var lastItem = _player.LastEquippedWeaponOrKnifeItem;
        var activeEvents = inventory.ActiveEvents.Count;
        var fikaBefore = FikaRecoveryBridge.Capture(_player);

        if (HandRecoveryPlugin.LogDiagnostics.Value)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "[HandRecovery] start "
                + $"hands={originalHands?.GetType().Name ?? "null"} "
                + $"item={lastItem?.TemplateId.ToString() ?? "null"} "
                + $"process={_player.ProcessStatus} activeEvents={activeEvents} {fikaBefore}");
        }

        if (fikaBefore.IsFikaClient && fikaBefore.Waiting)
        {
            var deadline = Time.unscaledTime + Mathf.Max(0f, HandRecoveryPlugin.CallbackWaitSeconds.Value);
            while (Time.unscaledTime < deadline && FikaRecoveryBridge.Capture(_player).Waiting)
            {
                yield return null;
            }
        }

        FikaRecoveryBridge.ClearClientQueues(_player);
        ClearActiveInventoryEvents(inventory);

        try
        {
            inventory.StopProcesses();
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "StopProcesses failed during hand recovery: " + exception.Message);
        }

        _player.FastForwardCurrentOperations();
        _player.ProcessStatus = EProcessStatus.None;
        _player.SetInventoryOpened(false);

        CleanupOldController(_player, originalHands);
        yield return null;

        try
        {
            _player.SpawnController(_player.CG_Proceed());
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogError(
                "Failed to spawn the recovery empty-hands controller: " + exception);
        }

        FikaRecoveryBridge.SendEmptyHandsPacket(_player);
        if (HandRecoveryPlugin.HostResyncEnabled.Value
            && FikaRecoveryBridge.IsClient(_player))
        {
            var hostResyncRequest = FikaRecoveryBridge.SendHostResyncRequest(_player);
            if (hostResyncRequest != 0)
            {
                var hostDeadline = Time.unscaledTime
                    + Mathf.Max(0.5f, HandRecoveryPlugin.HostResyncSeconds.Value);
                HandRecoveryResult hostResponse = null;
                while (Time.unscaledTime < hostDeadline
                       && !FikaRecoveryBridge.TryConsumeHostResync(
                           hostResyncRequest,
                           out hostResponse))
                {
                    yield return null;
                }

                if (hostResponse == null)
                {
                    HandRecoveryPlugin.Log.LogWarning(
                        $"[HandRecovery] Host resync id={hostResyncRequest} timed out; "
                        + "continuing with local recovery.");
                    FikaRecoveryBridge.DiscardHostResync(hostResyncRequest);
                }
                else if (hostResponse.Status == HandRecoveryResult.StatusOk)
                {
                    HandRecoveryPlugin.Log.LogWarning(
                        $"[HandRecovery] Host resync id={hostResyncRequest} acknowledged; "
                        + $"detachedOperations={hostResponse.DetachedOperations}.");
                }
                else
                {
                    HandRecoveryPlugin.Log.LogWarning(
                        $"[HandRecovery] Host rejected resync id={hostResyncRequest}: "
                        + hostResponse.Error);
                }
            }
        }

        FikaRecoveryBridge.SendInventoryResync(_player);
        yield return new WaitForSecondsRealtime(0.2f);

        _player.ProcessStatus = EProcessStatus.None;
        RestoreLastItem(lastItem);

        var verifyUntil = Time.unscaledTime + Mathf.Max(0.5f, HandRecoveryPlugin.VerificationSeconds.Value);
        while (Time.unscaledTime < verifyUntil
               && (_player.HandsController == null
                   || _player.HandsController is EmptyHandsController))
        {
            yield return null;
        }

        var restoredHands = _player.HandsController;
        var restoredItem = restoredHands?.Item;
        var success = restoredHands != null && restoredHands is not EmptyHandsController;

        if (success)
        {
            EnsureFirearmAnimationData();
            Notify("Hand recovery completed.");
            HandRecoveryPlugin.Log.LogWarning(
                "[HandRecovery] success "
                + $"hands={restoredHands.GetType().Name} "
                + $"item={restoredItem?.TemplateId.ToString() ?? "null"} "
                + $"process={_player.ProcessStatus} {FikaRecoveryBridge.Capture(_player)}");
        }
        else
        {
            Notify("Hand recovery failed. Check the BepInEx log.");
            HandRecoveryPlugin.Log.LogError(
                "[HandRecovery] failed to restore a usable controller. "
                + $"hands={restoredHands?.GetType().Name ?? "null"} "
                + $"item={restoredItem?.TemplateId.ToString() ?? "null"} "
                + $"process={_player.ProcessStatus} {FikaRecoveryBridge.Capture(_player)}");
        }

        _recovering = false;
    }

    private void ClearActiveInventoryEvents(InventoryController inventory)
    {
        var count = inventory.ActiveEvents.Count;
        if (count == 0)
        {
            return;
        }

        var events = new ItemEventArgs[count];
        inventory.ActiveEvents.CopyTo(events, 0);
        foreach (var activeEvent in events)
        {
            inventory.RemoveActiveEvent(activeEvent);
        }

        HandRecoveryPlugin.Log.LogWarning(
            $"Cleared {count} active inventory event(s) during hand recovery.");
    }

    private static void CleanupOldController(
        LocalPlayer player,
        AbstractHandsController handsController)
    {
        if (handsController == null)
        {
            return;
        }

        try
        {
            if (handsController is FirearmController firearmController)
            {
                player.MovementContext.OnStateChanged -=
                    firearmController.StateChangedHandler;
                player.Physical.OnSprintStateChangedEvent -=
                    firearmController.SprintStateChangedEvent;
                firearmController.RemoveBallisticCalculator();
            }

            handsController.Destroy();
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Old hands-controller cleanup failed: " + exception.Message);
        }
        finally
        {
            Destroy(handsController);
        }
    }

    private void RestoreLastItem(Item lastItem)
    {
        try
        {
            if (lastItem != null && _player.IsItemCanBeEquipped(lastItem))
            {
                _player.TrySetLastEquippedWeapon(equipFirstAvaliableOnFail: true);
                return;
            }

            _player.SetFirstAvailableItem(_ => { });
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Could not restore the last equipped item: " + exception.Message);
        }
    }

    private void EnsureFirearmAnimationData()
    {
        try
        {
            if (_player.HandsController is FirearmController firearmController
                && firearmController.Weapon != null)
            {
                Traverse.Create(_player.ProceduralWeaponAnimation)
                    .Field("_firearmAnimationData")
                    .SetValue(firearmController);
            }
        }
        catch (Exception exception)
        {
            HandRecoveryPlugin.Log.LogWarning(
                "Could not refresh procedural firearm animation data: " + exception.Message);
        }
    }

    private static void Notify(string message)
    {
        try
        {
            NotificationManager.DisplayMessageNotification(message);
        }
        catch
        {
            // Notifications are optional; recovery must not fail because the UI is unavailable.
        }
    }
}
