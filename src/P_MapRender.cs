using System.Collections.Generic;
using Game;
using Game.Scene.OverWorld;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(MapRenderer), nameof(MapRenderer.GenerateNodeEntitys))]
internal static class P_MapRender
{
    private static void Prefix(Transform ___GenerateOrigin, out Random.State? __state)
    {
        __state = null;
        if (!CoopSession.I.RunActive) return;
        CoopPaint.MapOrigin = ___GenerateOrigin;
        __state = Random.state;
        Random.InitState(BaseMonoManager<RogueManager>.Instance.Seed);
    }

    private static void Finalizer(Random.State? __state)
    {
        if (__state.HasValue) Random.state = __state.Value;
    }
}

[HarmonyPatch(typeof(MapRenderer), nameof(MapRenderer.RemoveAllNodes))]
internal static class P_RemoveMapNodes
{
    private static void Prefix(MapRenderer __instance, Dictionary<MapNode, MapNodeEntity> ___mapNodeDic)
    {
        if (!CoopSession.I.RunActive) return;
        // Pending entrance and connection animations still reference the nodes being destroyed.
        __instance.StopAllCoroutines();
        ___mapNodeDic.Clear();
    }
}
