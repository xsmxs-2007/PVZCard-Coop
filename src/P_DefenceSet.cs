using System;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardData), "set_Defence")]
internal static class P_DefenceSet
{
	private static void Prefix(CardData __instance, ref int __state)
	{
		__state = __instance.Defence;
	}

	private static void Postfix(CardData __instance, int __state)
	{
		try
		{
			SharedEnemies.OnDefenceChanged(__instance, __state, __instance.Defence);
		}
		catch (Exception ex)
		{
			Log.Error("defence sync: " + ex.Message);
		}
	}
}
