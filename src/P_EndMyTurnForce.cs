using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "EndMyTurnForce")]
internal static class P_EndMyTurnForce
{
	private static bool Prefix()
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		if (i.Executing)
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
		Log.Info("end turn force -> request (card)");
		i.RequestEndTurn();
		return false;
	}
}
