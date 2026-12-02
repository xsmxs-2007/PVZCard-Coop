using System;
using Game.Cards.Buff;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardSkillManager), "Refresh")]
internal static class P_SkillRefresh
{
	private static void Postfix(CardSkillManager __instance)
	{
		try
		{
			SharedEnemies.MarkDirty(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("skill refresh hook: " + ex.Message);
		}
	}
}
