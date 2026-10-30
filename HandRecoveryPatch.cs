using System.Reflection;
using Comfort.Common;
using EFT;
using SPT.Reflection.Patching;

namespace SRLab.HandRecovery;

internal sealed class HandRecoveryPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.RegisterPlayer));
    }

    [PatchPostfix]
    private static void Postfix(IPlayer iPlayer)
    {
        if (iPlayer == null || !iPlayer.IsYourPlayer)
        {
            return;
        }

        var mainPlayer = Singleton<GameWorld>.Instance?.MainPlayer;
        if (mainPlayer == null)
        {
            HandRecoveryPlugin.Log.LogError("Could not attach recovery component: MainPlayer is null.");
            return;
        }

        if (mainPlayer.gameObject.GetComponent<HandRecoveryComponent>() != null)
        {
            return;
        }

        mainPlayer.gameObject.AddComponent<HandRecoveryComponent>();
        HandRecoveryPlugin.Log.LogInfo(
            $"Attached recovery component to {mainPlayer.Profile?.Nickname ?? mainPlayer.ProfileId}.");
    }
}
