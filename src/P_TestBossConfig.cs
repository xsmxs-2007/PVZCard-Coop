using System;
using Game;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RogueManager), "GetNextBattleConfig")]
internal static class P_TestBossConfig
{
	private static void Postfix(BattleType type, ref BattleConfig __result)
	{
		try
		{
			string text = CoopConfig.Current.testBattleConfig;
			if (string.IsNullOrEmpty(text))
			{
				text = CoopConfig.Current.testBossConfig;
				if (string.IsNullOrEmpty(text) || type != BattleType.Boss)
				{
					return;
				}
			}
			BattleConfig[] array = Resources.FindObjectsOfTypeAll<BattleConfig>();
			foreach (BattleConfig battleConfig in array)
			{
				if (battleConfig != null && battleConfig.name == text)
				{
					__result = battleConfig;
					Log.Info("testboss: config -> " + text);
					return;
				}
			}
			Log.Error("testboss: config not found " + text + " loaded=" + array.Length);
		}
		catch (Exception ex)
		{
			Log.Error("testboss: " + ex.Message);
		}
	}
}
