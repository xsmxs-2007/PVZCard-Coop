using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(GameEventMgr), "TryDisplayRandomEventFromLua")]
internal static class P_TryDisplayEvent
{
	private static bool Prefix(GameEventMgr __instance, int layerId, ref bool __result)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		string pendingEventId = i.PendingEventId;
		if (i.ApplyingMapTravel &&
			(i.SupportsLawnEvents || CoopLawnEventBridge.IsLawnEvent(pendingEventId)) &&
			CoopLawnEventBridge.TryOpen(__instance, pendingEventId, i.SupportsLawnEvents, i.CurrentBattleId, i.CurrentBattleSeed))
		{
			i.PendingEventId = null;
			__result = true;
			return false;
		}
		if (!i.IsClient || string.IsNullOrEmpty(pendingEventId))
		{
			return true;
		}
		i.PendingEventId = null;
		try
		{
			__result = __instance.DebugDisplayEventById(pendingEventId, layerId);
			Log.Info("forced event " + pendingEventId + " ok=" + __result);
			if (__result)
				MarkShown(__instance, pendingEventId);
			return !__result;
		}
		catch (Exception ex)
		{
			Log.Error("forced event: " + ex);
			return true;
		}
	}

	private static void MarkShown(GameEventMgr mgr, string id)
	{
		try
		{
			(typeof(GameEventMgr).GetField("_shownLuaEventIds", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(mgr) as HashSet<string>)?.Add(id);
		}
		catch
		{
		}
	}
}
