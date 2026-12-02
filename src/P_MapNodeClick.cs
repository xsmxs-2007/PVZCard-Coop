using System;
using Game;
using Game.Scene.OverWorld;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(MapNodeEntity), "OnPointerClick")]
internal static class P_MapNodeClick
{
	private static bool Prefix(MapNodeEntity __instance)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		if (CoopUI.BlocksPointer || CoopPaint.PaintingBlock)
		{
			return false;
		}
		try
		{
			MapNode mapNode = __instance.GetMapNode();
			if (mapNode == null || !mapNode.IsSelectable || mapNode.IsVisited)
			{
				return false;
			}
			int num = BaseMonoManager<RogueManager>.Instance.mapManager.GetMap().GetLayerList().IndexOf(mapNode.Layer);
			if (num < 0)
			{
				return false;
			}
			i.RequestVote(num, mapNode.NodeIndex);
		}
		catch (Exception ex)
		{
			Log.Error("map node vote: " + ex);
		}
		return false;
	}
}
