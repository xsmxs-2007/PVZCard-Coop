using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(Game.Scene.OverWorld.CameraController), "Update")]
internal static class P_MapCameraDrag
{
    private static bool Prefix(ref bool ___isDragging)
    {
        if (!CoopSession.I.RunActive) return true;
        if (!CoopPaint.PaintingBlock && !CoopUI.BlocksInput &&
            !(Input.GetMouseButtonDown(0) && CoopUI.BlocksPointer)) return true;

        // A brush stroke and a pan share the left button. Discard any pan already in progress.
        ___isDragging = false;
        return false;
    }
}
