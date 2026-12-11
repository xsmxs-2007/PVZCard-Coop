using System;
using System.Collections;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardDriver), "DestroySelf")]
internal static class P_DestroySelf
{
	private static bool Prefix(CardDriver __instance, ref IEnumerator __result)
	{
		try
		{
			if (!(__instance == null) && !__instance.IsDead)
			{
				Card card = __instance.Card;
				if (card?.cardData is { IsEnemy: true, Health: > 0 } data)
				{
					var session = CoopSession.I;
					if (data.CardType >= CardType.Boss1 && session.IsHost && SharedEnemies.Active &&
						SharedEnemies.TryGetIdOf(card, out _) && session.OthersFighting())
					{
						// Keep the authoritative boss card for the survivors' hits and phase transitions.
						session.OnBossLostLocal();
						__result = KeepBossCard();
						return false;
					}
					SharedEnemies.OnEscaped(card);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("escaped hook: " + ex.Message);
		}
		return true;
	}

	private static IEnumerator KeepBossCard() { yield break; }
}
