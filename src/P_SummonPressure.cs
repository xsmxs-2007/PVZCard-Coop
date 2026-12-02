using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(AutoBattleConfigGenerator), "EvaluateGlobalPressureFactor")]
internal static class P_SummonPressure
{
	private static bool Prefix(ref float __result)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (!i.RunActive || !i.InBattle)
			{
				return true;
			}
			__result = 1f;
			return false;
		}
		catch
		{
			return true;
		}
	}
}
