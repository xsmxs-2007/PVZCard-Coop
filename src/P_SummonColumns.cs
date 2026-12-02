using System.Collections.Generic;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(AutoBattleConfigGenerator), "EvaluateColumnScores")]
internal static class P_SummonColumns
{
	private static bool Prefix(int width, ref List<float> __result)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (!i.RunActive || !i.InBattle)
			{
				return true;
			}
			List<float> list = new List<float>();
			for (int j = 0; j < width; j++)
			{
				list.Add(1f);
			}
			__result = list;
			return false;
		}
		catch
		{
			return true;
		}
	}
}
