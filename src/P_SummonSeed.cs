using System;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(AutoBattleConfigGenerator), "GetNext", new Type[] { typeof(int) })]
internal static class P_SummonSeed
{
	private static void Prefix(int turnIndex)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (i.RunActive && i.InBattle)
			{
				UnityEngine.Random.InitState(CoopSeed.StreamSeed(i.CurrentBattleSeed, 7000 + turnIndex));
			}
		}
		catch (Exception ex)
		{
			Log.Error("summon seed: " + ex.Message);
		}
	}
}
