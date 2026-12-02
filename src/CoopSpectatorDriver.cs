using System;
using UnityEngine;

namespace PVZCard.Coop;

[DefaultExecutionOrder(10000)]
internal sealed class CoopSpectatorDriver : MonoBehaviour
{
    private void Awake() => CoopSpectator.InstallPresentation();

    private void LateUpdate()
    {
        try { CoopSpectator.LateTick(); }
        catch (Exception error)
        {
            Log.Error("spectator presentation: " + error);
            CoopSpectator.Close();
        }
    }

    private void OnDestroy() => CoopSpectator.RemovePresentation();
}
