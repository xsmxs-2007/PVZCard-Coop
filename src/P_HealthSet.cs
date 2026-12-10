using System;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardData), "set_IsEnemy")]
internal static class P_EnemyCharm
{
	private static void Prefix(CardData __instance, bool __0)
	{
		if (!__0) SharedEnemies.OnCharm(__instance);
	}
}

[HarmonyPatch(typeof(CardData), "set_Health")]
internal static class P_HealthSet
{
	private static void Prefix(CardData __instance, ref int __state)
	{
		__state = __instance.Health;
	}

	private static void Postfix(CardData __instance, int __state)
	{
		try
		{
			SharedEnemies.OnHealthChanged(__instance, __state, __instance.Health);
		}
		catch (Exception ex)
		{
			Log.Error("health sync: " + ex.Message);
		}
	}
}
