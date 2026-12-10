using System;
using Game.Cards.Buff;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardBuff), "set_Layer")]
internal static class P_BuffLayer
{
	private static void Prefix(CardBuff __instance, out int __state)
	{
		__state = __instance?.Layer ?? (-1);
	}

	private static void Postfix(CardBuff __instance, int __state)
	{
		try
		{
			SharedEnemies.MarkDirty(__instance?.card);
			if (__instance is Buff_Power or Buff_TempPower)
				SharedEnemies.ReportPowerReduction(__instance, __state);
			if (__instance != null && __state > __instance.Layer && SharedEnemies.IsBufferBuff(__instance))
			{
				SharedEnemies.ReportBufferUsed(__instance.card, __instance.Layer);
			}
		}
		catch (Exception ex)
		{
			Log.Error("buff layer hook: " + ex.Message);
		}
	}
}
