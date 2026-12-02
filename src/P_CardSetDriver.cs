using System;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(Card), "SetDriver")]
internal static class P_CardSetDriver
{
	private static void Postfix(Card __instance)
	{
		try
		{
			SharedEnemies.OnCardSpawned(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("card spawn hook: " + ex.Message);
		}
	}
}
