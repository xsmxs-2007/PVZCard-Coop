using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(AutoBattleConfigGenerator), "GetNext", new Type[] { typeof(int) })]
internal static class P_SummonSeed
{
	private static bool Prefix(int turnIndex, ref List<BattleConfig.CardSet> __result)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (MobilePirateWaves.Active(i) && MobilePirateWaves.TryUse(turnIndex, out var recipe))
			{
				__result = recipe;
				return false;
			}
			if (i.RunActive && i.InBattle)
			{
				UnityEngine.Random.InitState(CoopSeed.StreamSeed(i.CurrentBattleSeed, 7000 + turnIndex));
			}
		}
		catch (Exception ex)
		{
			Log.Error("summon seed: " + ex.Message);
		}
		return true;
	}
}
