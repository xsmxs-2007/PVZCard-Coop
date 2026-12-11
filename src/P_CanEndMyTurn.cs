using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "get_CanEndMyTurn")]
internal static class P_CanEndMyTurn
{
	private static void Postfix(ref bool __result)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle && __result && (i.LocalDead || (i.CfgSyncTurn && !i.CanEndTurnLocal())))
		{
			__result = false;
		}
	}
}
