using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(GameEventMgr), "TryDisplayRandomEventFromLua")]
internal static class P_TryDisplayEvent
{
	private static bool Prefix(GameEventMgr __instance, int layerId)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive || !i.IsClient)
		{
			return true;
		}
		string pendingEventId = i.PendingEventId;
		if (string.IsNullOrEmpty(pendingEventId))
		{
			return true;
		}
		i.PendingEventId = null;
		try
		{
			Log.Info("forced event " + pendingEventId + " ok=" + __instance.DebugDisplayEventById(pendingEventId, layerId));
			MarkShown(__instance, pendingEventId);
			return false;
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
