using Game;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RogueManager), "GetNextBattleConfig")]
internal static class P_GetNextBattleConfig
{
	private static bool Prefix(RogueManager __instance, BattleType type, ref BattleConfig __result)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		string pendingBattleConfig = i.PendingBattleConfig;
		if (!string.IsNullOrEmpty(pendingBattleConfig))
		{
			BattleConfig battleConfig = ConfigLoader.GetBattleConfig(pendingBattleConfig);
			if (battleConfig != null)
			{
				battleConfig.battleType = type;
				__result = battleConfig;
				__instance.FightCount++;
				try
				{
					__instance.SetLastBattleConfig(battleConfig);
				}
				catch
				{
				}
				i.LastBattleConfig = battleConfig.name;
				i.PendingBattleConfig = null;
				return false;
			}
		}
		return true;
	}

	private static void Postfix(BattleConfig __result)
	{
		if (CoopSession.I.RunActive && __result != null)
		{
			CoopSession.I.LastBattleConfig = __result.name;
		}
	}
}
