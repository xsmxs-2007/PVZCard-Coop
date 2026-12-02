using System;
using Game.Cards;
using Game.Scene.Battle;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(EnemyGenerator), "ReplaceNextWaveCard")]
internal static class P_ReplaceNextWave
{
	private static void Prefix(ref int col, CardType type)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (!i.RunActive || !i.InBattle)
			{
				return;
			}
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			int num = ((instance != null) ? instance.Width : 0);
			if (num > 0)
			{
				int num2 = Mathf.Min(1, num - 1);
				int num3 = Mathf.Min(3, num);
				if (num3 > num2)
				{
					int num4 = CoopSeed.StreamSeed(i.CurrentBattleSeed, (int)(3000 + type)) & 0x7FFFFFFF;
					col = num2 + num4 % (num3 - num2);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("deterministic replace col: " + ex.Message);
		}
	}

	private static void Postfix(int col, CardType type, bool __result)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive || !__result)
		{
			return;
		}
		try
		{
			CoopBattlePatches.NoteLocalReplacement(col, type);
			if (i.IsHost)
			{
				i.Server?.Broadcast(Env.Make("nodeReplaced", new
				{
					col = col,
					type = (int)type
				}));
			}
			else
			{
				i.Link?.Send(Env.Make("nodeReplaced", new
				{
					col = col,
					type = (int)type
				}));
			}
		}
		catch (Exception ex)
		{
			Log.Error("broadcast node replace: " + ex);
		}
	}
}
