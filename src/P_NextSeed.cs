using System;
using Game;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RunSeedManager), "NextSeed")]
internal static class P_NextSeed
{
	private static bool Prefix(string streamKey, ref int __result)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive || !i.InBattle)
		{
			return true;
		}
		if (streamKey != "battle_spawn")
		{
			return true;
		}
		__result = CoopSeed.StreamSeed(i.CurrentBattleSeed, i.BattleSpawnCounter++);
		return false;
	}

	private static void Postfix(string streamKey, ref int __result)
	{
		try
		{
			if (!CoopSession.I.RunActive)
			{
				return;
			}
			switch (streamKey)
			{
			case "card_reward":
			case "store":
			case "chest_reward":
			{
				uint num = 2166136261u;
				string text = CoopConfig.Current.id ?? "";
				foreach (char c in text)
				{
					num = (num ^ c) * 16777619;
				}
				__result = (int)((uint)__result ^ num) ^ -1640531527;
				break;
			}
			}
		}
		catch (Exception ex)
		{
			Log.Error("per-player seed: " + ex.Message);
		}
	}
}
