using System;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardDriver), "DestroySelf")]
internal static class P_DestroySelf
{
	private static void Prefix(CardDriver __instance)
	{
		try
		{
			if (!(__instance == null) && !__instance.IsDead)
			{
				Card card = __instance.Card;
				if (card != null && card.cardData != null && card.cardData.IsEnemy)
				{
					SharedEnemies.OnEscaped(card);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("escaped hook: " + ex.Message);
		}
	}
}
