using System;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(EnemyGenerator), "GenerateEnemyByAccurateCardSet")]
internal static class P_InitialEnemies
{
	private static void Postfix()
	{
		try
		{
			SharedEnemies.TagInitial();
		}
		catch (Exception ex)
		{
			Log.Error("tag initial: " + ex.Message);
		}
	}
}
