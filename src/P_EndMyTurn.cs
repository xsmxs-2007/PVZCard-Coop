using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "EndMyTurn")]
internal static class P_EndMyTurn
{
	private static bool Prefix()
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		if (i.InBattle && i.LocalDead) return false;
		if (!i.CfgSyncTurn)
		{
			return true;
		}
		if (!i.CanEndTurnLocal())
		{
			return false;
		}
		i.ToggleTurnReady();
		return false;
	}
}
