using System;
using Game.GameEvent;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(GameEventPanel), "Display", new Type[] { typeof(LuaGameEventData) })]
internal static class P_EventDisplay
{
	private static void Postfix(LuaGameEventData eventData)
	{
		try
		{
			if (eventData != null && !string.IsNullOrEmpty(eventData.EventId))
			{
				CoopSession.I.LastEventId = eventData.EventId;
			}
		}
		catch
		{
		}
	}
}
