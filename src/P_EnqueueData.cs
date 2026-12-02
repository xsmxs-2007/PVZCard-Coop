using System;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(EnemyGenerator), "EnqueueData")]
internal static class P_EnqueueData
{
	private static void Postfix(EnemyGenerator __instance)
	{
		try
		{
			SharedEnemies.TagBuffered(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("tag wave: " + ex.Message);
		}
	}
}
