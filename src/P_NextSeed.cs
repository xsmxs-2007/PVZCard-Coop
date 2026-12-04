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
			case "battle_deck":
			case "card_reward":
			case "store":
			case "chest_reward":
			{
				uint playerSalt = 2166136261u;
				string playerId = CoopConfig.Current.id ?? "";
				foreach (char c in playerId)
				{
					playerSalt = (playerSalt ^ c) * 16777619;
				}
				// DeckManager uses this RNG for the opening shuffle and every reshuffle in the battle.
				__result = streamKey == "battle_deck"
					? CoopSeed.StreamSeed(__result, unchecked((int)playerSalt))
					: unchecked((int)((uint)__result ^ playerSalt)) ^ -1640531527;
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
